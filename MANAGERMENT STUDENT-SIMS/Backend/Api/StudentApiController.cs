using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Api;

public sealed record ScheduleDto(string? Semester, IReadOnlyList<string> Semesters, IReadOnlyList<SectionDto> Items);
public sealed record RegistrationPeriodDto(string SemesterName, DateTime StartAt, DateTime EndAt, string Status);
public sealed record RegistrationOptionDto(SectionDto Section, bool IsRegistered, bool IsEligible, IReadOnlyList<string> FailureReasons);
public sealed record RegistrationBoardDto(string Semester, RegistrationPeriodDto? Period, int RegisteredCredits, int CreditLimit,
    IReadOnlyList<RegistrationOptionDto> Sections);
public sealed record StudentAttendanceDto(string SectionCode, string CourseName, int Present, int Late, int Excused, int Absent,
    decimal AbsenceRate, bool CheckInOpen, int? OpenSessionNo, IReadOnlyList<AttendanceEntryDto> Records);
public sealed record StudentAssignmentDto(AssignmentDto Assignment, SubmissionDto? MySubmission);

/// <summary>
/// The signed-in student's own data only. The student code always comes from the sign-in (related_entity_id),
/// never from the request, so one student can never read another student's records.
/// </summary>
[Route("api/v1/student")]
[Authorize(Roles = "Student")]
public sealed class StudentApiController(
    IStudentContext students, ClassSectionContextCsv sections, ICourseContext courses, FacultyContextCsv faculties,
    IEnrollmentContext enrollments, AttendanceContextCsv attendance, IAttendanceSessionContext attendanceSessions,
    IAssignmentContext assignments, ISubmissionContext submissions, ICourseMaterialContext materials,
    IRegistrationPeriodContext registrationPeriods, EnrollmentService enrollmentService, GradeService grades,
    TuitionService tuition, SemesterService semesterService) : ApiControllerBase
{
    private const int CreditLimit = 24; // same limit as the registration page

    [HttpGet("profile")]
    [ProducesResponseType<StudentDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Profile(CancellationToken token) =>
        await Me(token) is { } student ? Ok(ApiMap.Student(student)) : NoStudent();

    /// <summary>
    /// Registration board for the current semester: open sections plus the ones already registered,
    /// each with the eligibility check the web runs (prerequisites, schedule clash, capacity, credit limit…).
    /// </summary>
    [HttpGet("registration")]
    [RequirePermission("Đăng ký học phần", "Xem")]
    [ProducesResponseType<RegistrationBoardDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Registration(CancellationToken token)
    {
        var student = await Me(token);
        if (student is null) return NoStudent();
        var allSections = await sections.GetAllAsync(token);
        var (courseMap, facultyMap, allEnrollments) = await Lookups(token);
        var mine = MyCodes(allEnrollments, student.StudentCode);
        // Same semester choice as the registration page: current semester if it has sections, else one with open sections,
        // else the latest semester the student has registrations in.
        var current = (await semesterService.GetCurrentAsync(token))?.Name;
        var semester = allSections.Any(x => ApiMap.Same(x.SemesterName, current)) ? current!
            : allSections.Where(x => x.Status == SectionStatus.Open).Select(x => x.SemesterName).FirstOrDefault()
              ?? allSections.Where(x => mine.Contains(x.SectionCode)).Select(x => x.SemesterName)
                  .OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
              ?? string.Empty;
        var period = (await registrationPeriods.GetAll(token)).FirstOrDefault(x => ApiMap.Same(x.SemesterName, semester));
        var options = new List<RegistrationOptionDto>();
        foreach (var section in allSections.Where(x => ApiMap.Same(x.SemesterName, semester)
                     && (x.Status == SectionStatus.Open || mine.Contains(x.SectionCode))).OrderBy(x => x.CourseCode).ThenBy(x => x.SectionCode))
        {
            var registered = mine.Contains(section.SectionCode);
            var checks = registered ? new List<RuleResult>() : (await enrollmentService.CheckEligibility(student.StudentCode, section.SectionCode, false, token)).ToList();
            options.Add(new RegistrationOptionDto(ApiMap.Section(section, courseMap, facultyMap, allEnrollments), registered,
                registered || checks.All(x => x.IsSuccess), checks.Where(x => !x.IsSuccess).Select(x => x.Message).ToList()));
        }
        return Ok(new RegistrationBoardDto(semester,
            period is null ? null : new RegistrationPeriodDto(period.SemesterName, period.StartAt, period.EndAt, period.Status.ToString()),
            options.Where(x => x.IsRegistered).Sum(x => x.Section.Credits), CreditLimit, options));
    }

    /// <summary>Timetable: registered sections of one semester (default: the current one; "all" = every semester).</summary>
    [HttpGet("schedule")]
    [RequirePermission("Thời khóa biểu", "Xem")]
    [ProducesResponseType<ScheduleDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Schedule(string? semester, CancellationToken token)
    {
        var student = await Me(token);
        if (student is null) return NoStudent();
        var (courseMap, facultyMap, allEnrollments) = await Lookups(token);
        var mine = MyCodes(allEnrollments, student.StudentCode);
        var registered = (await sections.GetAllAsync(token)).Where(x => mine.Contains(x.SectionCode)).ToList();
        var names = await semesterService.OrderNamesAsync(registered.Select(x => x.SemesterName), token);
        string? chosen = ApiMap.Same(semester, "all") ? null
            : string.IsNullOrWhiteSpace(semester) ? await semesterService.PickDefaultAsync(names, token) : semester.Trim();
        return Ok(new ScheduleDto(chosen, names, registered.Where(x => chosen is null || ApiMap.Same(x.SemesterName, chosen))
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod)
            .Select(x => ApiMap.Section(x, courseMap, facultyMap, allEnrollments)).ToList()));
    }

    /// <summary>Published (locked) results per semester, GPA and CPA — exactly what the Results page shows.</summary>
    [HttpGet("results")]
    [RequirePermission("Kết quả học tập & GPA", "Xem")]
    [ProducesResponseType<ResultsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Results(CancellationToken token) =>
        RelatedCode is { Length: > 0 } code && await grades.GetStudentResults(code, token) is { } results
            ? Ok(ApiMap.Results(results)) : NoStudent();

    /// <summary>Attendance per registered class, with full history and whether a check-in session is open now.</summary>
    [HttpGet("attendance")]
    [ProducesResponseType<IEnumerable<StudentAttendanceDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Attendance(CancellationToken token)
    {
        var code = RelatedCode;
        if (string.IsNullOrWhiteSpace(code)) return NoStudent();
        var mine = (await enrollments.GetByStudent(code, token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var sectionMap = (await sections.GetAllAsync(token)).GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var courseMap = (await courses.GetAll(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var records = await attendance.GetAllAsync(token);
        var open = (await attendanceSessions.GetAll(token)).Where(x => x.ClosedAt is null && x.ExpiresAt > DateTime.Now).ToList();
        var rows = new List<StudentAttendanceDto>();
        foreach (var enrollment in mine)
        {
            if (!sectionMap.TryGetValue(enrollment.SectionCode, out var section)) continue;
            var history = records.Where(x => x.EnrollmentId == enrollment.Id).OrderByDescending(x => x.SessionNo).ToList();
            var session = open.Where(x => ApiMap.Same(x.SectionCode, section.SectionCode)).OrderByDescending(x => x.OpenedAt).FirstOrDefault();
            rows.Add(new StudentAttendanceDto(section.SectionCode, courseMap.GetValueOrDefault(section.CourseCode)?.NameVi ?? section.CourseCode,
                history.Count(x => x.Status == AttendanceStatus.Present), history.Count(x => x.Status == AttendanceStatus.Late),
                history.Count(x => x.Status == AttendanceStatus.Excused), history.Count(x => x.Status == AttendanceStatus.Absent),
                history.Count == 0 ? 0 : Math.Round(history.Count(x => x.Status is AttendanceStatus.Absent or AttendanceStatus.Excused) * 100m / history.Count, 1),
                session is not null, session?.SessionNo, history.Select(ApiMap.Attendance).ToList()));
        }
        return Ok(rows.OrderBy(x => x.SectionCode).ToList());
    }

    /// <summary>Assignments of the student's registered classes, each with the student's own submission (if any).</summary>
    [HttpGet("assignments")]
    [ProducesResponseType<IEnumerable<StudentAssignmentDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Assignments(string? sectionCode, CancellationToken token)
    {
        var student = await Me(token);
        if (student is null) return NoStudent();
        var mine = MyCodes(await enrollments.GetAll(token), student.StudentCode);
        var own = (await submissions.GetAll(token)).Where(x => ApiMap.Same(x.StudentCode, student.StudentCode))
            .GroupBy(x => x.AssignmentId).ToDictionary(x => x.Key, x => x.OrderByDescending(s => s.SubmittedAt).First());
        return Ok((await assignments.GetAll(token))
            .Where(x => mine.Contains(x.SectionCode) && (string.IsNullOrWhiteSpace(sectionCode) || ApiMap.Same(x.SectionCode, sectionCode)))
            .OrderBy(x => x.DueAt)
            .Select(x => new StudentAssignmentDto(ApiMap.Assignment(x),
                own.TryGetValue(x.Id, out var s) ? ApiMap.Submission(s, student.FullName) : null)).ToList());
    }

    /// <summary>Course materials of the student's registered classes.</summary>
    [HttpGet("materials")]
    [ProducesResponseType<IEnumerable<MaterialDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Materials(string? sectionCode, CancellationToken token)
    {
        var code = RelatedCode;
        if (string.IsNullOrWhiteSpace(code)) return NoStudent();
        var mine = MyCodes(await enrollments.GetAll(token), code);
        return Ok((await materials.GetAll(token))
            .Where(x => mine.Contains(x.SectionCode) && (string.IsNullOrWhiteSpace(sectionCode) || ApiMap.Same(x.SectionCode, sectionCode)))
            .OrderBy(x => x.SectionCode).ThenBy(x => x.WeekNo).ThenByDescending(x => x.UploadedAt).Select(ApiMap.Material).ToList());
    }

    /// <summary>Tuition per semester: credits, fees, extra charges, payments and balance.</summary>
    [HttpGet("tuition")]
    [ProducesResponseType<TuitionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Tuition(CancellationToken token) =>
        RelatedCode is { Length: > 0 } code && await tuition.GetStudent(code, token) is { } summary
            ? Ok(ApiMap.Tuition(summary)) : NoStudent();

    private async Task<Student?> Me(CancellationToken token) =>
        RelatedCode is { Length: > 0 } code ? await students.GetByCode(code, token) : null;

    private IActionResult NoStudent() => Problem(statusCode: StatusCodes.Status403Forbidden, title: "No student record",
        detail: "This account is not linked to a student record.");

    private static HashSet<string> MyCodes(IReadOnlyList<Enrollment> all, string studentCode) =>
        all.Where(x => x.Status == EnrollmentStatus.Registered && ApiMap.Same(x.StudentCode, studentCode))
            .Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private async Task<(IReadOnlyDictionary<string, Course>, IReadOnlyDictionary<string, Faculty>, IReadOnlyList<Enrollment>)> Lookups(
        CancellationToken token) =>
        ((await courses.GetAll(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         (await faculties.GetAllAsync(token)).GroupBy(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         await enrollments.GetAll(token));
}
