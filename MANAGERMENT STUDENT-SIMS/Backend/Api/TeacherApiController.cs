using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Api;

public sealed record TeacherSectionListDto(string? Semester, IReadOnlyList<string> Semesters, IReadOnlyList<SectionDto> Items);
public sealed record TeacherSectionDetailDto(SectionDto Section, CourseDto? Course, bool GradesLocked, IReadOnlyList<RosterStudentDto> Students);
public sealed record OpenAttendanceSessionDto(int SessionNo, string Code, DateTime OpenedAt, DateTime LateAfter, DateTime ExpiresAt);
public sealed record AttendanceRowDto(string StudentCode, string FullName, IReadOnlyList<AttendanceEntryDto> Records);
public sealed record AttendanceSheetDto(string SectionCode, IReadOnlyList<int> LockedSessions, OpenAttendanceSessionDto? OpenSession,
    IReadOnlyList<AttendanceRowDto> Students);
public sealed record GradeRowDto(string StudentCode, string FullName, GradeDto? Grade);
public sealed record GradeSheetDto(string SectionCode, CourseDto? Course, bool IsLocked, IReadOnlyList<GradeRowDto> Students);
public sealed record TeacherAssignmentDto(AssignmentDto Assignment, int SubmittedCount, int GradedCount, int StudentCount);

/// <summary>
/// Lecturer data. A lecturer only ever sees sections whose FacultyCode is their own (same rule as the Teacher pages);
/// any other section answers 404 so section codes of other lecturers are not confirmed.
/// </summary>
[Route("api/v1/teacher")]
[Authorize(Roles = "Teacher")]
public sealed class TeacherApiController(
    ClassSectionContextCsv sections, ICourseContext courses, FacultyContextCsv faculties, IEnrollmentContext enrollments,
    IStudentContext students, AttendanceContextCsv attendance, IAttendanceSessionContext attendanceSessions, GradeService grades,
    IAssignmentContext assignments, ISubmissionContext submissions, ICourseMaterialContext materials,
    SemesterService semesterService) : ApiControllerBase
{
    /// <summary>The lecturer's own sections. Without "semester" the current semester is used; "all" returns every semester.</summary>
    [HttpGet("sections")]
    [RequirePermission("Lớp học phần", "Xem")]
    public async Task<TeacherSectionListDto> Sections(string? semester, CancellationToken token)
    {
        var owned = await OwnedSections(token);
        var names = await semesterService.OrderNamesAsync(owned.Select(x => x.SemesterName), token);
        string? chosen = ApiMap.Same(semester, "all") ? null
            : string.IsNullOrWhiteSpace(semester) ? await semesterService.PickDefaultAsync(names, token) : semester.Trim();
        var (courseMap, facultyMap, allEnrollments) = await Lookups(token);
        var items = owned.Where(x => chosen is null || ApiMap.Same(x.SemesterName, chosen))
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod)
            .Select(x => ApiMap.Section(x, courseMap, facultyMap, allEnrollments)).ToList();
        return new TeacherSectionListDto(chosen, names, items);
    }

    /// <summary>One owned section with its course weights and the registered students.</summary>
    [HttpGet("sections/{sectionCode}")]
    [RequirePermission("Lớp học phần", "Xem")]
    [ProducesResponseType<TeacherSectionDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Section(string sectionCode, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        var (courseMap, facultyMap, allEnrollments) = await Lookups(token);
        var roster = await Roster(section, allEnrollments, token);
        return Ok(new TeacherSectionDetailDto(ApiMap.Section(section, courseMap, facultyMap, allEnrollments),
            courseMap.TryGetValue(section.CourseCode, out var course) ? ApiMap.Course(course) : null,
            await grades.IsLocked(section.SectionCode, token),
            roster.Select(x => ApiMap.Roster(x.Student)).ToList()));
    }

    /// <summary>Attendance sheet: every registered student's records per session, locked sessions and the open check-in session.</summary>
    [HttpGet("sections/{sectionCode}/attendance")]
    [RequirePermission("Điểm danh", "Xem")]
    [ProducesResponseType<AttendanceSheetDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Attendance(string sectionCode, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        var roster = await Roster(section, await enrollments.GetAll(token), token);
        var ids = roster.Select(x => x.Enrollment.Id).ToHashSet();
        var records = (await attendance.GetAllAsync(token)).Where(x => ids.Contains(x.EnrollmentId)).ToList();
        var open = (await attendanceSessions.GetAll(token))
            .Where(x => ApiMap.Same(x.SectionCode, section.SectionCode) && x.ClosedAt is null && x.ExpiresAt > DateTime.Now)
            .OrderByDescending(x => x.OpenedAt).FirstOrDefault();
        return Ok(new AttendanceSheetDto(section.SectionCode,
            records.Where(x => x.IsLocked).Select(x => x.SessionNo).Distinct().Order().ToList(),
            open is null ? null : new OpenAttendanceSessionDto(open.SessionNo, open.Code, open.OpenedAt, open.LateAfter, open.ExpiresAt),
            roster.Select(x => new AttendanceRowDto(x.Student.StudentCode, x.Student.FullName,
                records.Where(r => r.EnrollmentId == x.Enrollment.Id).OrderBy(r => r.SessionNo).Select(ApiMap.Attendance).ToList())).ToList()));
    }

    /// <summary>Grade sheet of an owned section (all component scores, including not-yet-locked ones).</summary>
    [HttpGet("sections/{sectionCode}/grades")]
    [RequirePermission("Nhập điểm", "Xem")]
    [ProducesResponseType<GradeSheetDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Grades(string sectionCode, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        var roster = await Roster(section, await enrollments.GetAll(token), token);
        var sheet = (await grades.GetBySection(section.SectionCode, token)).GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.First());
        var course = await courses.GetByCode(section.CourseCode, token);
        return Ok(new GradeSheetDto(section.SectionCode, course is null ? null : ApiMap.Course(course),
            await grades.IsLocked(section.SectionCode, token),
            roster.Select(x => new GradeRowDto(x.Student.StudentCode, x.Student.FullName, ApiMap.Grade(sheet.GetValueOrDefault(x.Enrollment.Id)))).ToList()));
    }

    /// <summary>Assignments of an owned section with submission counts.</summary>
    [HttpGet("sections/{sectionCode}/assignments")]
    [ProducesResponseType<IEnumerable<TeacherAssignmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Assignments(string sectionCode, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        var studentCount = (await Roster(section, await enrollments.GetAll(token), token)).Count;
        var allSubmissions = await submissions.GetAll(token);
        return Ok((await assignments.GetAll(token)).Where(x => ApiMap.Same(x.SectionCode, section.SectionCode))
            .OrderBy(x => x.GradeComponent == GradeComponent.None ? 5 : (int)x.GradeComponent).ThenBy(x => x.DueAt).ThenBy(x => x.Id)
            .Select(x =>
            {
                var mine = allSubmissions.Where(s => s.AssignmentId == x.Id).ToList();
                return new TeacherAssignmentDto(ApiMap.Assignment(x), mine.Count, mine.Count(s => s.Score.HasValue), studentCount);
            }).ToList());
    }

    /// <summary>Submissions for one assignment of an owned section.</summary>
    [HttpGet("assignments/{assignmentId:int}/submissions")]
    [ProducesResponseType<IEnumerable<SubmissionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Submissions(int assignmentId, CancellationToken token)
    {
        var assignment = await assignments.GetById(assignmentId, token);
        if (assignment is null || await OwnedSection(assignment.SectionCode, token) is null) return NotFound();
        var names = (await students.GetAll(token)).GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().FullName, StringComparer.OrdinalIgnoreCase);
        return Ok((await submissions.GetAll(token)).Where(x => x.AssignmentId == assignmentId).OrderBy(x => x.StudentCode)
            .Select(x => ApiMap.Submission(x, names.GetValueOrDefault(x.StudentCode) ?? string.Empty)).ToList());
    }

    /// <summary>Course materials posted to an owned section, by week.</summary>
    [HttpGet("sections/{sectionCode}/materials")]
    [ProducesResponseType<IEnumerable<MaterialDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Materials(string sectionCode, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        return Ok((await materials.GetAll(token)).Where(x => ApiMap.Same(x.SectionCode, section.SectionCode))
            .OrderBy(x => x.WeekNo).ThenByDescending(x => x.UploadedAt).Select(ApiMap.Material).ToList());
    }

    private async Task<List<ClassSection>> OwnedSections(CancellationToken token)
    {
        var code = RelatedCode;
        if (string.IsNullOrWhiteSpace(code)) return [];
        return (await sections.GetAllAsync(token)).Where(x => ApiMap.Same(x.FacultyCode, code)).ToList();
    }

    private async Task<ClassSection?> OwnedSection(string sectionCode, CancellationToken token) =>
        (await OwnedSections(token)).FirstOrDefault(x => ApiMap.Same(x.SectionCode, sectionCode));

    private async Task<List<(Enrollment Enrollment, Student Student)>> Roster(ClassSection section, IReadOnlyList<Enrollment> allEnrollments,
        CancellationToken token)
    {
        var studentMap = (await students.GetAll(token)).GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        return allEnrollments.Where(x => x.Status == EnrollmentStatus.Registered && ApiMap.Same(x.SectionCode, section.SectionCode))
            .Select(x => (Enrollment: x, Student: studentMap.GetValueOrDefault(x.StudentCode)))
            .Where(x => x.Student is not null).Select(x => (x.Enrollment, x.Student!))
            .OrderBy(x => x.Item2.StudentCode).ToList();
    }

    private async Task<(IReadOnlyDictionary<string, Course>, IReadOnlyDictionary<string, Faculty>, IReadOnlyList<Enrollment>)> Lookups(
        CancellationToken token) =>
        ((await courses.GetAll(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         (await faculties.GetAllAsync(token)).GroupBy(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         await enrollments.GetAll(token));
}
