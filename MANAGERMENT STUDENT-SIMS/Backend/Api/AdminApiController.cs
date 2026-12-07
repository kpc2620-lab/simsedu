using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Api;

/// <summary>
/// Admin (academic office) data. Same role and the same Permission Matrix entries as the Admin pages,
/// so turning a permission off in the matrix closes the page and the endpoint together.
/// </summary>
[Route("api/v1/admin")]
[Authorize(Roles = "Admin")]
public sealed class AdminApiController(
    StudentService students, FacultyService faculties, CourseService courses, UserService users,
    ClassSectionContextCsv sections, IEnrollmentContext enrollments, IAuditLogRepository auditLogs,
    TuitionService tuition, GradeService grades) : ApiControllerBase
{
    /// <summary>Students, filtered by code/name/email, major or class.</summary>
    [HttpGet("students")]
    [RequirePermission("Sinh viên", "Xem")]
    public async Task<PagedDto<StudentDto>> Students(string? search, string? major, string? className, int page = 1, int pageSize = 50,
        CancellationToken token = default)
    {
        IEnumerable<Student> rows = await students.GetAll(token);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            rows = rows.Where(x => x.StudentCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) || x.Email.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(major)) rows = rows.Where(x => ApiMap.Same(x.Major, major));
        if (!string.IsNullOrWhiteSpace(className)) rows = rows.Where(x => ApiMap.Same(x.ClassName, className));
        return ApiMap.Page(rows.OrderBy(x => x.StudentCode).Select(ApiMap.Student), page, pageSize);
    }

    [HttpGet("students/{studentCode}")]
    [RequirePermission("Sinh viên", "Xem")]
    [ProducesResponseType<StudentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Student(string studentCode, CancellationToken token) =>
        await students.GetByCode(studentCode, token) is { } student ? Ok(ApiMap.Student(student)) : NotFound();

    /// <summary>Lecturers (faculty members).</summary>
    [HttpGet("lecturers")]
    public async Task<IEnumerable<LecturerDto>> Lecturers(CancellationToken token) =>
        (await faculties.GetAll(token)).OrderBy(x => x.FacultyCode).Select(ApiMap.Lecturer);

    [HttpGet("courses")]
    [RequirePermission("Môn học", "Xem")]
    public async Task<IEnumerable<CourseDto>> Courses(string? search, CancellationToken token)
    {
        IEnumerable<Course> rows = await courses.GetCourses(token);
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(x => x.CourseCode.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                || x.NameVi.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        return rows.OrderBy(x => x.CourseCode).Select(ApiMap.Course);
    }

    /// <summary>Class sections with lecturer and registered count; filter by semester, lecturer, course or status.</summary>
    [HttpGet("sections")]
    [RequirePermission("Phân bổ & Gán học phần", "Xem")]
    public async Task<IEnumerable<SectionDto>> Sections(string? semester, string? facultyCode, string? courseCode, string? status,
        CancellationToken token)
    {
        IEnumerable<ClassSection> rows = await sections.GetAllAsync(token);
        if (!string.IsNullOrWhiteSpace(semester)) rows = rows.Where(x => ApiMap.Same(x.SemesterName, semester));
        if (!string.IsNullOrWhiteSpace(facultyCode)) rows = rows.Where(x => ApiMap.Same(x.FacultyCode, facultyCode));
        if (!string.IsNullOrWhiteSpace(courseCode)) rows = rows.Where(x => ApiMap.Same(x.CourseCode, courseCode));
        if (!string.IsNullOrWhiteSpace(status)) rows = rows.Where(x => ApiMap.Same(x.Status.ToString(), status));
        var lookups = await Lookups(token);
        return rows.OrderBy(x => x.SectionCode)
            .Select(x => ApiMap.Section(x, lookups.Courses, lookups.Faculties, lookups.Enrollments)).ToList();
    }

    /// <summary>Students registered in one section.</summary>
    [HttpGet("sections/{sectionCode}/students")]
    [RequirePermission("Phân bổ & Gán học phần", "Xem")]
    [ProducesResponseType<IEnumerable<RosterStudentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SectionStudents(string sectionCode, CancellationToken token)
    {
        if (await sections.GetByCode(sectionCode, token) is null) return NotFound();
        var codes = (await enrollments.GetAll(token))
            .Where(x => x.Status == EnrollmentStatus.Registered && ApiMap.Same(x.SectionCode, sectionCode))
            .Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Ok((await students.GetAll(token)).Where(x => codes.Contains(x.StudentCode)).OrderBy(x => x.StudentCode).Select(ApiMap.Roster));
    }

    /// <summary>Sign-in accounts (never includes password hashes).</summary>
    [HttpGet("users")]
    [RequirePermission("Người dùng", "Xem")]
    public async Task<PagedDto<UserAccountDto>> Users(string? search, string? role, int page = 1, int pageSize = 50,
        CancellationToken token = default)
    {
        IEnumerable<User> rows = await users.GetUsers(token);
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(x => x.Username.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                || x.FullName.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                || x.Email.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(role)) rows = rows.Where(x => ApiMap.Same(x.Role, role));
        return ApiMap.Page(rows.OrderBy(x => x.Id).Select(ApiMap.Account), page, pageSize);
    }

    /// <summary>Audit log, newest first. Filter by user, action, severity or date range.</summary>
    [HttpGet("audit-logs")]
    public async Task<PagedDto<AuditLogDto>> AuditLogs(string? username, string? action, string? severity, DateTime? from, DateTime? to,
        int page = 1, int pageSize = 50, CancellationToken token = default)
    {
        IEnumerable<AuditLog> rows = await auditLogs.GetAllAsync(token);
        if (!string.IsNullOrWhiteSpace(username)) rows = rows.Where(x => x.Username.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(action)) rows = rows.Where(x => x.Action.Contains(action.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(severity)) rows = rows.Where(x => ApiMap.Same(x.Severity, severity));
        if (from is { } start) rows = rows.Where(x => x.Timestamp >= start);
        if (to is { } end) rows = rows.Where(x => x.Timestamp <= end);
        return ApiMap.Page(rows.OrderByDescending(x => x.Timestamp).Select(ApiMap.Audit), page, pageSize);
    }

    /// <summary>Students who still owe tuition, largest balance first.</summary>
    [HttpGet("tuition/debtors")]
    public async Task<IEnumerable<TuitionDto>> Debtors(CancellationToken token) =>
        (await tuition.GetDebtors(token)).OrderByDescending(x => x.TotalBalance).Select(ApiMap.Tuition);

    [HttpGet("tuition/{studentCode}")]
    [ProducesResponseType<TuitionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Tuition(string studentCode, CancellationToken token) =>
        await tuition.GetStudent(studentCode, token) is { } summary ? Ok(ApiMap.Tuition(summary)) : NotFound();

    /// <summary>A student's published (locked) results and CPA, as the Admin Results page shows them.</summary>
    [HttpGet("results/{studentCode}")]
    [ProducesResponseType<ResultsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Results(string studentCode, CancellationToken token) =>
        await grades.GetStudentResults(studentCode, token) is { } results ? Ok(ApiMap.Results(results)) : NotFound();

    private async Task<(IReadOnlyDictionary<string, Course> Courses, IReadOnlyDictionary<string, Faculty> Faculties,
        IReadOnlyList<Enrollment> Enrollments)> Lookups(CancellationToken token) =>
        ((await courses.GetCourses(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         (await faculties.GetAll(token)).GroupBy(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase),
         await enrollments.GetAll(token));
}
