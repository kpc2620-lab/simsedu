using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public interface IRegistrationRule { RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections); }

public sealed class PrerequisiteRule(ICourseContext courses, IEnrollmentContext enrollments, IGradeContext grades, ClassSectionContextCsv sections,
    IStudentContext students, IMajorContext majors, ICurriculumContext curriculum) : IRegistrationRule
{
    public RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections)
    {
        var (allowed, required, message) = RequiredFor(student, target.CourseCode);
        if (!allowed) return RuleResult.Failure(message);
        if (required.Length == 0) return RuleResult.Success();
        var studentEnrollments = enrollments.GetByStudent(student.StudentCode).GetAwaiter().GetResult();
        var allSections = sections.GetAllAsync().GetAwaiter().GetResult();
        var allGrades = grades.GetAll().GetAwaiter().GetResult();
        var completed = studentEnrollments.Where(e => allGrades.Any(g => g.EnrollmentId == e.Id && g.IsLocked && g.ScoreTotal10 >= 4))
            .Select(e => allSections.FirstOrDefault(s => s.SectionCode.Equals(e.SectionCode, StringComparison.OrdinalIgnoreCase))?.CourseCode)
            .Where(x => x is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = required.Where(code => !completed.Contains(code)).ToList();
        return missing.Count == 0 ? RuleResult.Success() : RuleResult.Failure($"Prerequisites not completed: {string.Join(", ", missing)}.");
    }

    /// <summary>
    /// The major is the first prerequisite: a course placed in one or more majors can only be taken by students of
    /// those majors, and then the prerequisite courses set in the student's major apply. A course in no major keeps
    /// the catalog prerequisites in courses.csv.
    /// </summary>
    private (bool Allowed, string[] Required, string Message) RequiredFor(Student student, string courseCode)
    {
        var majorName = (string.IsNullOrWhiteSpace(student.Major)
            ? students.GetByCode(student.StudentCode).GetAwaiter().GetResult()?.Major ?? string.Empty
            : student.Major).Trim();
        var allMajors = majors.GetAll().GetAwaiter().GetResult();
        var entries = curriculum.GetAll().GetAwaiter().GetResult()
            .Where(x => x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var owners = entries.Select(e => allMajors.FirstOrDefault(m => m.Code.Equals(e.MajorCode, StringComparison.OrdinalIgnoreCase)))
            .Where(m => m is not null).Cast<Major>().ToList();
        if (owners.Count == 0)
            return (true, CourseService.SplitPrerequisites(courses.GetByCode(courseCode).GetAwaiter().GetResult()?.PrerequisiteCodes ?? string.Empty).ToArray(), "");

        var own = owners.FirstOrDefault(m => m.Name.Trim().Equals(majorName, StringComparison.OrdinalIgnoreCase));
        if (own is null)
            return (false, [], $"Course {courseCode} is only for majors {string.Join(", ", owners.Select(m => m.Name))}; your major ({(majorName.Length == 0 ? "none yet" : majorName)}) cannot be registered.");
        var entry = entries.First(e => e.MajorCode.Equals(own.Code, StringComparison.OrdinalIgnoreCase));
        // Prerequisites set on the course itself (Course Catalog) plus any added for this major.
        var catalog = CourseService.SplitPrerequisites(courses.GetByCode(courseCode).GetAwaiter().GetResult()?.PrerequisiteCodes ?? string.Empty);
        return (true, catalog.Concat(CourseService.SplitPrerequisites(entry.PrerequisiteCodes))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), "");
    }
}
public sealed class CreditLimitRule(ICourseContext courses) : IRegistrationRule
{
    private const int MaxCredits = 24;
    public RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections)
    {
        var allCourses = courses.GetAll().GetAwaiter().GetResult();
        var currentCredits = registeredSections.Sum(section => allCourses.FirstOrDefault(course => course.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase))?.TotalCredits ?? 0);
        var targetCredits = allCourses.FirstOrDefault(course => course.CourseCode.Equals(target.CourseCode, StringComparison.OrdinalIgnoreCase))?.TotalCredits ?? 0;
        return currentCredits + targetCredits > MaxCredits
            ? RuleResult.Failure($"Over the limit {MaxCredits} credits (current {currentCredits}, new courses {targetCredits}).")
            : RuleResult.Success();
    }
}
public sealed class ScheduleConflictRule : IRegistrationRule
{
    public RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections)
    {
        var conflict = registeredSections.FirstOrDefault(x => x.DayOfWeek == target.DayOfWeek && x.StartPeriod <= target.EndPeriod && target.StartPeriod <= x.EndPeriod);
        return conflict is null ? RuleResult.Success() : RuleResult.Failure($"Schedule clash with class {conflict.SectionCode} (Day {conflict.DayOfWeek}, periods {conflict.StartPeriod}–{conflict.EndPeriod}).");
    }
}
public sealed class CapacityRule(IEnrollmentContext enrollments) : IRegistrationRule
{
    public RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections)
    {
        var current = enrollments.GetAll().GetAwaiter().GetResult().Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(target.SectionCode, StringComparison.OrdinalIgnoreCase));
        return target.MaxCapacity <= 0 || current >= target.MaxCapacity
            ? RuleResult.Failure($"The class is full ({current}/{target.MaxCapacity}).")
            : RuleResult.Success();
    }
}

public sealed class RegistrationPeriodRule(IRegistrationPeriodContext periods) : IRegistrationRule
{
    public RuleResult Check(Student student, ClassSection target, IReadOnlyList<ClassSection> registeredSections)
    {
        var now = DateTime.Now;
        var period = periods.GetAll().GetAwaiter().GetResult().FirstOrDefault(x => x.SemesterName.Equals(target.SemesterName, StringComparison.OrdinalIgnoreCase));
        if (period is null) return RuleResult.Failure("No registration period is set up for this semester.");
        if (period.Status != RegistrationPeriodStatus.Open) return RuleResult.Failure(period.Status == RegistrationPeriodStatus.Paused ? "The registration period is paused." : "The registration period is closed.");
        return now < period.StartAt || now > period.EndAt ? RuleResult.Failure("Outside the registration period.") : RuleResult.Success();
    }
}
