using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student")]
[Authorize(Roles = "Student")]
public sealed class ScheduleController(
    IEnrollmentContext enrollmentContext,
    IStudentContext studentContext,
    ICourseContext courseContext,
    ClassSectionContextCsv sectionContext,
    FacultyContextCsv facultyContext,
    SemesterService semesterService) : Controller
{
    [RequirePermission("Thời khóa biểu", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Index(DateTime? week, string? semester, CancellationToken token)
    {
        var student = await ResolveStudent(token);
        if (student is null) return Forbid();
        var requestedDate = (week ?? DateTime.Today).Date;
        var daysFromMonday = ((int)requestedDate.DayOfWeek + 6) % 7;
        var weekStart = requestedDate.AddDays(-daysFromMonday);

        var enrollments = (await enrollmentContext.GetByStudent(student.StudentCode, token))
            .Where(x => x.Status == EnrollmentStatus.Registered)
            .ToList();
        var sectionCodes = enrollments.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registeredSections = (await sectionContext.GetAllAsync(token))
            .Where(x => sectionCodes.Contains(x.SectionCode)).ToList();
        var semesters = await semesterService.OrderNamesAsync(registeredSections.Select(x => x.SemesterName), token);
        var sections = registeredSections
            .Where(x => sectionCodes.Contains(x.SectionCode)
                && x.Status is SectionStatus.Closed or SectionStatus.Completed
                && x.RunsInWeek(weekStart))
            .ToList();
        var currentSemester = !string.IsNullOrWhiteSpace(semester) && semesters.Contains(semester, StringComparer.OrdinalIgnoreCase)
            ? semester
            // Today's semester among the student's registered classes (was a hard-coded "Học kỳ 1 - 2024-2025").
            : await semesterService.PickDefaultAsync(semesters, token) ?? string.Empty;
        sections = sections.Where(x => x.SemesterName.Equals(currentSemester, StringComparison.OrdinalIgnoreCase)).ToList();

        var courses = await courseContext.GetAll(token);
        var faculties = await facultyContext.GetAllAsync(token);

        var allEnrollments = await enrollmentContext.GetAll(token);
        var items = sections.Select(section =>
        {
            var course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase))
                ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode };
            var faculty = faculties.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase));
            return new ScheduleItem
            {
                Section = section,
                Course = course,
                FacultyName = faculty?.FullName ?? section.FacultyCode,
                RegisteredCount = allEnrollments.Count(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase))
            };
        }).OrderBy(x => x.Section.DayOfWeek).ThenBy(x => x.Section.StartPeriod).ToList();

        foreach (var item in items)
            item.IsConflict = items.Any(other => !ReferenceEquals(item, other) && other.Section.DayOfWeek == item.Section.DayOfWeek
                && other.Section.StartPeriod <= item.Section.EndPeriod && item.Section.StartPeriod <= other.Section.EndPeriod);

        return View(new WeeklyScheduleViewModel
        {
            Student = student,
            Semester = currentSemester,
            Semesters = semesters,
            WeekStart = weekStart,
            Items = items,
            TotalCredits = items.Select(x => x.Course.CourseCode).Distinct(StringComparer.OrdinalIgnoreCase)
                .Sum(code => items.First(x => x.Course.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase)).Course.TotalCredits),
            TotalPeriods = items.Sum(x => Math.Max(0, x.Section.EndPeriod - x.Section.StartPeriod + 1))
        });
    }

    private async Task<MANAGERMENT_STUDENT_SIMS.Models.Student?> ResolveStudent(CancellationToken token)
    {
        var ownCode = User.FindFirstValue("related_entity_id");
        return string.IsNullOrWhiteSpace(ownCode) ? null : await studentContext.GetByCode(ownCode, token);
    }

    public sealed class WeeklyScheduleViewModel
    {
        public MANAGERMENT_STUDENT_SIMS.Models.Student Student { get; init; } = new();
        public string Semester { get; init; } = string.Empty;
        public IReadOnlyList<string> Semesters { get; init; } = [];
        public DateTime WeekStart { get; init; }
        public IReadOnlyList<ScheduleItem> Items { get; init; } = [];
        public int TotalCredits { get; init; }
        public int TotalPeriods { get; init; }
    }

    public sealed class ScheduleItem
    {
        public ClassSection Section { get; init; } = new();
        public Course Course { get; init; } = new();
        public string FacultyName { get; init; } = string.Empty;
        public int RegisteredCount { get; init; }
        public bool IsConflict { get; set; }
    }
}
