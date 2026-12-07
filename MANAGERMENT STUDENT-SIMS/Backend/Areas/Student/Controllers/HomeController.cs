using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student")]
[Authorize(Roles = "Student")]
public sealed class HomeController(
    EnrollmentService enrollmentService,
    IEnrollmentContext enrollmentContext,
    IStudentContext studentContext,
    ICourseContext courseContext,
    ClassSectionContextCsv sectionContext,
    FacultyContextCsv facultyContext,
    IRegistrationPeriodContext registrationPeriods,
    IAssignmentContext assignments,
    ISubmissionContext submissions,
    TuitionService tuition,
    MajorService majors,
    IAuditLogService auditLogs,
    SemesterService semesterService) : Controller
{
    private const int CreditLimit = 24;

    [RequirePermission("Đăng ký học phần", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? day, int? credits, CancellationToken token)
    {
        var student = await ResolveStudent(token);
        if (student is null) return Forbid();

        var sections = await sectionContext.GetAllAsync(token);
        var courses = await courseContext.GetAll(token);
        var faculties = await facultyContext.GetAllAsync(token);
        var allEnrollments = await enrollmentContext.GetAll(token);
        // Semester của phiếu đăng ký. Previous đây chỉ lấy học kỳ của lớp đầu tiên đang "Open": khi mọi lớp đã
        // ngừng nhận đăng ký (Closed) thì học kỳ thành rỗng and phiếu hiện 0 lớp, dù Timetable/Hồ sơ/Tuition
        // vẫn thấy lớp registered. Nay dùng cùng học kỳ hiện hành như header (SemesterService), rồi mới lùi về
        // học kỳ có lớp đang mở, sau cùng là học kỳ gần nhất mà students có lớp registered.
        var myCodes = allEnrollments.Where(x => x.StudentCode.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase)
            && x.Status == EnrollmentStatus.Registered).Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool HasSections(string? name) => !string.IsNullOrWhiteSpace(name)
            && sections.Any(x => x.SemesterName.Equals(name, StringComparison.OrdinalIgnoreCase));
        var currentName = (await semesterService.GetCurrentAsync(token))?.Name;
        var semester = HasSections(currentName) ? currentName!
            : sections.Where(x => x.Status == SectionStatus.Open).Select(x => x.SemesterName).FirstOrDefault()
              ?? sections.Where(x => myCodes.Contains(x.SectionCode)).Select(x => x.SemesterName)
                  .OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
              ?? string.Empty;
        var period = (await registrationPeriods.GetAll(token)).FirstOrDefault(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase));
        var mine = allEnrollments.Where(x => x.StudentCode.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase)
            && x.Status == EnrollmentStatus.Registered).ToList();
        var registeredCodes = mine.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var submittedIds = (await submissions.GetAll(token)).Where(x => x.StudentCode.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.AssignmentId).ToHashSet();
        var upcomingAssignments = (await assignments.GetAll(token)).Where(x => registeredCodes.Contains(x.SectionCode)
            && !submittedIds.Contains(x.Id) && x.DueAt >= DateTime.Now && x.DueAt <= DateTime.Now.AddDays(7))
            .OrderBy(x => x.DueAt).Take(5).ToList();
        var tuitionSummary = await tuition.GetStudent(student.StudentCode, token);

        var byMajor = await majors.GetPrerequisitesByCourseAsync(token);
        // What this student must have to take the course: the owning major(s), then that major's prerequisite courses.
        string PrerequisiteText(Course course)
        {
            if (!byMajor.TryGetValue(course.CourseCode, out var owners) || owners.Count == 0)
                return string.IsNullOrWhiteSpace(course.PrerequisiteCodes) ? "Not required" : course.PrerequisiteCodes;
            var own = owners.FirstOrDefault(x => x.MajorName.Trim().Equals(student.Major.Trim(), StringComparison.OrdinalIgnoreCase));
            if (own is null) return "Major only " + string.Join(", ", owners.Select(x => x.MajorName));
            var codes = CourseService.SplitPrerequisites(course.PrerequisiteCodes).Concat(own.Prerequisites)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return codes.Count == 0 ? $"Major {own.MajorName}" : $"Major {own.MajorName} · {string.Join(", ", codes)}";
        }
        var rows = new List<RegistrationSectionRow>();
        foreach (var section in sections.Where(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)
            && (x.Status == SectionStatus.Open || registeredCodes.Contains(x.SectionCode))))
        {
            var course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)) ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode };
            var registered = registeredCodes.Contains(section.SectionCode);
            if (!registered && !string.IsNullOrWhiteSpace(search) && !section.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !course.CourseCode.Contains(search, StringComparison.OrdinalIgnoreCase) && !course.NameVi.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            if (!registered && day.HasValue && section.DayOfWeek != day.Value) continue;
            if (!registered && credits.HasValue && course.TotalCredits != credits.Value) continue;
            var results = registered ? Array.Empty<RuleResult>() : (await enrollmentService.CheckEligibility(student.StudentCode, section.SectionCode, false, token)).ToArray();
            rows.Add(new RegistrationSectionRow
            {
                Section = section,
                Course = course,
                FacultyName = faculties.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? section.FacultyCode,
                RegisteredCount = allEnrollments.Count(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)),
                IsRegistered = registered,
                IsEligible = registered || results.All(x => x.IsSuccess),
                PrerequisiteText = PrerequisiteText(course),
                FailureReasons = results.Where(x => !x.IsSuccess).Select(x => x.Message).ToList()
            });
        }

        var selected = rows.Where(x => x.IsRegistered).ToList();
        return View(new StudentRegistrationViewModel
        {
            Student = student,
            Semester = semester,
            Search = search?.Trim() ?? string.Empty,
            Day = day,
            Credits = credits,
            Sections = rows.OrderBy(x => x.Course.CourseCode).ThenBy(x => x.Section.SectionCode).ToList(),
            Registered = selected,
            TotalCredits = selected.Sum(x => x.Course.TotalCredits),
            CreditLimit = CreditLimit,
            Period = period,
            UpcomingAssignments = upcomingAssignments,
            TuitionBalance = tuitionSummary?.TotalBalance ?? 0
        });
    }

    [RequirePermission("Đăng ký học phần", "Thêm mới")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(string sectionCode, CancellationToken token)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return Forbid();
        var result = await enrollmentService.Register(studentCode, sectionCode, false, token);
        await AuditAsync(result.IsSuccess ? "RegisterCourse" : "RegisterCourseRejected", sectionCode, result.Message, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [RequirePermission("Đăng ký học phần", "Xóa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string sectionCode, CancellationToken token)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return Forbid();
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x =>
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is not null && section.Status != SectionStatus.Open)
        {
            TempData["Error"] = "The class has launched or ended; cannot cancel registration in the student portal.";
            return RedirectToAction(nameof(Index));
        }
        var result = await enrollmentService.Cancel(studentCode, sectionCode, token);
        await AuditAsync(result.IsSuccess ? "CancelCourseRegistration" : "CancelCourseRejected", sectionCode, result.Message, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<MANAGERMENT_STUDENT_SIMS.Models.Student?> ResolveStudent(CancellationToken token)
    {
        var ownCode = User.FindFirstValue("related_entity_id");
        return string.IsNullOrWhiteSpace(ownCode) ? null : await studentContext.GetByCode(ownCode, token);
    }

    private Task AuditAsync(string action, string sectionCode, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
        Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "student",
        Role = "Student",
        Action = action,
        EntityType = "Enrollment",
        EntityId = sectionCode,
        Details = details,
        Severity = action.EndsWith("Rejected", StringComparison.Ordinal) ? "WARNING" : "INFO",
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);

    public sealed class StudentRegistrationViewModel
    {
        public MANAGERMENT_STUDENT_SIMS.Models.Student Student { get; init; } = new();
        public string Semester { get; init; } = string.Empty;
        public string Search { get; init; } = string.Empty;
        public int? Day { get; init; }
        public int? Credits { get; init; }
        public IReadOnlyList<RegistrationSectionRow> Sections { get; init; } = [];
        public IReadOnlyList<RegistrationSectionRow> Registered { get; init; } = [];
        public int TotalCredits { get; init; }
        public int CreditLimit { get; init; } = 24;
        public RegistrationPeriod? Period { get; init; }
        public IReadOnlyList<Assignment> UpcomingAssignments { get; init; } = [];
        public decimal TuitionBalance { get; init; }
    }

    public sealed class RegistrationSectionRow
    {
        public ClassSection Section { get; init; } = new();
        public Course Course { get; init; } = new();
        public string FacultyName { get; init; } = string.Empty;
        public int RegisteredCount { get; init; }
        public bool IsRegistered { get; init; }
        public bool IsEligible { get; init; }
        public string PrerequisiteText { get; init; } = "Not required";
        public IReadOnlyList<string> FailureReasons { get; init; } = [];
    }
}
