using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MANAGERMENT_STUDENT_SIMS.Infrastructure;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher,Admin")]
public sealed class SectionsController(
    ClassSectionContextCsv sections,
    ICourseContext courses,
    IEnrollmentContext enrollments,
    AttendanceContextCsv attendance,
    IStudentContext students,
    FacultyContextCsv faculties, IGradeContext grades, IAuditLogService auditLogs,
    INotificationContext notifications,
    IConfiguration configuration,
    SemesterService semesterService) : Controller
{
    [RequirePermission("Lớp học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Index(string? semester, string? search, string? courseGroup, CancellationToken token)
    {
        var facultyCode = FacultyCode();
        if (!IsAdmin() && facultyCode is null) return Forbid();

        var ownedSections = (await sections.GetAllAsync(token))
            .Where(x => IsAdmin() || x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var allCourses = await courses.GetAll(token);
        var allEnrollments = await enrollments.GetAll(token);
        var allAttendance = await attendance.GetAllAsync(token);
        var allGrades = await grades.GetAll(token);
        var facultyMap = (await faculties.GetAllAsync(token)).ToDictionary(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase);
        // Newest first by real dates / academic year (not string order), and open today's semester by default.
        var semesters = await semesterService.OrderNamesAsync(ownedSections.Select(x => x.SemesterName), token);
        semester = string.IsNullOrWhiteSpace(semester)
            ? await semesterService.PickDefaultAsync(semesters, token) ?? string.Empty
            : semester.Trim();

        var cards = ownedSections.Select(section => BuildCard(section, allCourses, allEnrollments, allAttendance, allGrades,
            facultyMap.GetValueOrDefault(section.FacultyCode)?.DepartmentName ?? string.Empty)).ToList();
        var courseGroups = cards.Select(x => CourseGroup(x.Course.CourseCode)).Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var filtered = cards.Where(x => string.IsNullOrWhiteSpace(semester) || x.Section.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(courseGroup)) filtered = filtered.Where(x => CourseGroup(x.Course.CourseCode).Equals(courseGroup.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(x => x.Section.SectionCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Course.CourseCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Course.NameVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Section.Room.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var visible = filtered.OrderBy(x => x.Section.DayOfWeek).ThenBy(x => x.Section.StartPeriod).ToList();
        var visibleCodes = visible.Select(x => x.Section.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var standardHours = configuration.GetValue<decimal?>("TeacherSections:StandardTeachingHours");
        var hoursPerPeriod = configuration.GetValue<decimal>("TeacherSections:HoursPerPeriod");
        var userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId) ? parsedUserId : 0;
        var departmentNotice = userId > 0
            ? (await notifications.GetByUser(userId, token)).FirstOrDefault(x => x.Title.Contains("Phòng Đào tạo", StringComparison.OrdinalIgnoreCase))?.Message
            : null;
        return View(new TeacherSectionsViewModel
        {
            Classes = visible,
            UpcomingClasses = visible.Where(x => x.NextClassAt.HasValue).OrderBy(x => x.NextClassAt).Take(4).ToList(),
            Semesters = semesters,
            Semester = semester,
            Search = search?.Trim() ?? string.Empty,
            CourseGroup = courseGroup?.Trim() ?? string.Empty,
            CourseGroups = courseGroups,
            TotalClasses = visible.Count,
            TotalStudents = allEnrollments.Where(x => x.Status == EnrollmentStatus.Registered && visibleCodes.Contains(x.SectionCode))
                .Select(x => x.StudentCode).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            IsAdminReadOnly = IsAdmin(),
            StandardTeachingHours = standardHours is > 0 ? standardHours : null,
            CompletedTeachingHours = visible.Sum(x => x.CompletedSessions * Math.Max(0, x.Section.EndPeriod - x.Section.StartPeriod + 1) * hoursPerPeriod),
            DepartmentNotice = departmentNotice ?? configuration["TeacherSections:DepartmentNotice"],
            GradeDeadline = configuration["TeacherSections:GradeDeadline"]
        });
    }

    [RequirePermission("Lớp học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Details(string sectionCode, CancellationToken token)
    {
        var section = await GetOwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        var allCourses = await courses.GetAll(token);
        var allEnrollments = await enrollments.GetAll(token);
        var allAttendance = await attendance.GetAllAsync(token);
        var allGrades = await grades.GetAll(token);
        var facultyMap = (await faculties.GetAllAsync(token)).ToDictionary(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase);
        var codes = allEnrollments.Where(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return View(new TeacherClassRosterViewModel
        {
            Class = BuildCard(section, allCourses, allEnrollments, allAttendance, allGrades,
                facultyMap.GetValueOrDefault(section.FacultyCode)?.DepartmentName ?? string.Empty),
            Students = (await students.GetAll(token)).Where(x => codes.Contains(x.StudentCode)).OrderBy(x => x.StudentCode).ToList()
        });
    }

    [RequirePermission("Lớp học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> ExportSchedule(string? semester, string? search, string? courseGroup, CancellationToken token)
    {
        var rows = await FilterForExport(semester, search, courseGroup, token);
        var csv = new StringBuilder("\uFEFFClass code,Course code,Course name,Semester,Day,Start period,End period,Room\r\n");
        foreach (var row in rows)
            csv.AppendLine(string.Join(',', new[] { row.Section.SectionCode, row.Course.CourseCode, row.Course.NameVi,
                row.Section.SemesterName, row.Section.DayOfWeek.ToString(), row.Section.StartPeriod.ToString(),
                row.Section.EndPeriod.ToString(), row.Section.Room }.Select(EscapeCsv)));
        await AuditExport("ExportTeachingSchedule", rows.Count, token);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", "lich-giang-day.csv");
    }

    [RequirePermission("Lớp học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> ExportStudents(string? semester, string? search, string? courseGroup, CancellationToken token)
    {
        var rows = await FilterForExport(semester, search, courseGroup, token);
        var codes = rows.Select(x => x.Section.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registered = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered && codes.Contains(x.SectionCode)).ToList();
        var studentMap = (await students.GetAll(token)).ToDictionary(x => x.StudentCode, StringComparer.OrdinalIgnoreCase);
        var csv = new StringBuilder("\uFEFFClass code,Student ID,Full name,Cohort,Major,Email\r\n");
        foreach (var registration in registered.OrderBy(x => x.SectionCode).ThenBy(x => x.StudentCode))
        {
            studentMap.TryGetValue(registration.StudentCode, out var student);
            csv.AppendLine(string.Join(',', new[] { registration.SectionCode, registration.StudentCode, student?.FullName ?? string.Empty,
                student?.Cohort ?? string.Empty, student?.Major ?? string.Empty, student?.Email ?? string.Empty }.Select(EscapeCsv)));
        }
        await AuditExport("ExportTeachingStudents", registered.Count, token);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", "danh-sach-sinh-vien-lop.csv");
    }

    private async Task<List<TeacherSectionCardViewModel>> FilterForExport(string? semester, string? search, string? courseGroup, CancellationToken token)
    {
        var facultyCode = FacultyCode();
        if (!IsAdmin() && string.IsNullOrWhiteSpace(facultyCode)) return [];
        var rows = (await sections.GetAllAsync(token)).Where(x => IsAdmin() || x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(semester)) rows = rows.Where(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase));
        var courseMap = (await courses.GetAll(token)).ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
        var result = rows.Select(x => new TeacherSectionCardViewModel { Section = x,
            Course = courseMap.GetValueOrDefault(x.CourseCode) ?? new Course { CourseCode = x.CourseCode, NameVi = x.CourseCode } });
        if (!string.IsNullOrWhiteSpace(courseGroup)) result = result.Where(x => CourseGroup(x.Course.CourseCode).Equals(courseGroup.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search)) result = result.Where(x => x.Section.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase)
            || x.Course.CourseCode.Contains(search, StringComparison.OrdinalIgnoreCase)
            || x.Course.NameVi.Contains(search, StringComparison.OrdinalIgnoreCase)
            || x.Section.Room.Contains(search, StringComparison.OrdinalIgnoreCase));
        return result.OrderBy(x => x.Section.SectionCode).ToList();
    }

    private Task AuditExport(string action, int count, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? string.Empty,
        Role = IsAdmin() ? "Admin" : "Teacher", Action = action, EntityType = "ClassSection",
        Details = $"Export {count} row on the Teaching Sections screen", Severity = "INFO",
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);

    private static string EscapeCsv(string value) => value.ContainsAny([',', '"', '\r', '\n'])
        ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private static string CourseGroup(string courseCode) => new(courseCode.TakeWhile(char.IsLetter).ToArray());

    [RequirePermission("Lớp học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Schedule(DateTime? week, string? semester, CancellationToken token)
    {
        var facultyCode = FacultyCode();
        if (string.IsNullOrWhiteSpace(facultyCode)) return Forbid();
        var owned = (await sections.GetAllAsync(token))
            .Where(x => x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var semesters = await semesterService.OrderNamesAsync(owned.Select(x => x.SemesterName), token);
        var selectedSemester = !string.IsNullOrWhiteSpace(semester) && semesters.Contains(semester, StringComparer.OrdinalIgnoreCase)
            ? semester : await semesterService.PickDefaultAsync(semesters, token) ?? string.Empty;
        var date = (week ?? DateTime.Today).Date;
        var weekStart = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        // Only classes that actually meet this week (ended or cancelled classes no longer repeat forever).
        var visible = owned.Where(x => x.SemesterName.Equals(selectedSemester, StringComparison.OrdinalIgnoreCase)
                && x.Status != SectionStatus.Cancelled && x.RunsInWeek(weekStart))
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod).ToList();
        var registered = await enrollments.GetAll(token);
        ViewBag.Semesters = semesters;
        ViewBag.Semester = selectedSemester;
        ViewBag.WeekStart = weekStart;
        ViewBag.Courses = (await courses.GetAll(token)).ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
        ViewBag.FacultyName = (await faculties.GetAllAsync(token)).FirstOrDefault(x => x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? facultyCode;
        ViewBag.RegisteredCounts = visible.ToDictionary(x => x.SectionCode,
            x => registered.Count(e => e.Status == EnrollmentStatus.Registered && e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);
        return View(visible);
    }

    internal async Task<ClassSection?> GetOwnedSection(string sectionCode, CancellationToken token)
    {
        var facultyCode = FacultyCode();
        if (!IsAdmin() && facultyCode is null) return null;
        return (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)
            && (IsAdmin() || x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)));
    }

    private string? FacultyCode() => User.FindFirstValue("related_entity_id");
    private bool IsAdmin() => User.IsInRole("Admin");

    private static TeacherSectionCardViewModel BuildCard(ClassSection section, IReadOnlyList<Course> courses,
        IReadOnlyList<Enrollment> enrollments, IReadOnlyList<AttendanceRecord> attendance, IReadOnlyList<GradeRecord> grades,
        string departmentName)
    {
        var registrations = enrollments.Where(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var ids = registrations.Select(x => x.Id).ToHashSet();
        var sectionGrades = grades.Where(x => ids.Contains(x.EnrollmentId)).ToList();
        DateTime? nextClass = null;
        var classTime = ClassPeriods.Range(section.StartPeriod, section.EndPeriod);
        if (section.IsStudying && section.DayOfWeek is >= 2 and <= 8 && ClassPeriods.StartOf(section.StartPeriod) is { } start)
        {
            var targetDay = section.DayOfWeek == 8 ? 0 : section.DayOfWeek - 1;
            var today = DateTime.Today;
            var daysUntil = (targetDay - (int)today.DayOfWeek + 7) % 7;
            var occurrence = today.AddDays(daysUntil).Add(start.ToTimeSpan());
            if (occurrence < DateTime.Now) occurrence = occurrence.AddDays(7);
            if (section.TeachingEndsAt is null || occurrence < section.TeachingEndsAt) nextClass = occurrence;
        }
        return new()
        {
            Section = section,
            Course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)) ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode },
            StudentCount = registrations.Count,
            PlannedSessions = 15, // same 15-session plan used by the attendance page
            CompletedSessions = attendance.Where(x => ids.Contains(x.EnrollmentId) && x.IsLocked).Select(x => x.SessionNo).Distinct().Count(),
            GradeCount = sectionGrades.Count,
            GradesLocked = sectionGrades.Count > 0 && sectionGrades.All(x => x.IsLocked),
            NextClassAt = nextClass,
            DepartmentName = departmentName,
            ClassTime = classTime
        };
    }
}
