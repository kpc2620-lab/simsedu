using MANAGERMENT_STUDENT_SIMS.Data;

namespace MANAGERMENT_STUDENT_SIMS.Models;
public sealed class ClassSection
{
    public int Id { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public string CourseCode { get; set; } = string.Empty;
    public string FacultyCode { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;
    public string Room { get; set; } = string.Empty;
    public int DayOfWeek { get; set; }
    public int StartPeriod { get; set; }
    public int EndPeriod { get; set; }
    public int MaxCapacity { get; set; }
    public int MinCapacity { get; set; }
    public SectionStatus Status { get; set; } = SectionStatus.Open;
    // Null for older CSV rows that predate the teaching lifecycle.
    public DateTime? StartedAt { get; set; }
    // Teaching dates of the class's semester (semesters.csv). Filled when the section is read, never stored in
    // classsections.csv; null when the semester has no dates yet.
    [CsvIgnore] public DateOnly? SemesterStart { get; set; }
    [CsvIgnore] public DateOnly? SemesterEnd { get; set; }

    /// <summary>
    /// A launched class is taught for 3 months, but never past the last day of its semester:
    /// whichever comes first ends the class (timetables stop showing it, status becomes finished).
    /// </summary>
    public DateTime? TeachingEndsAt
    {
        get
        {
            if (StartedAt is not { } started) return null;
            var end = started.AddMonths(3);
            return SemesterEnd is { } last && last.AddDays(1).ToDateTime(TimeOnly.MinValue) is var afterLast && afterLast < end
                ? afterLast : end;
        }
    }

    /// <summary>
    /// Whether the class meets in the week starting <paramref name="weekStart"/> (Monday).
    /// Launched: from its start until it ends. Not launched yet: within its semester dates (planning view);
    /// with no dates at all it is shown in every week, as before.
    /// </summary>
    public bool RunsInWeek(DateTime weekStart)
    {
        var weekEnd = weekStart.Date.AddDays(7);
        DateTime? from = StartedAt?.Date ?? SemesterStart?.ToDateTime(TimeOnly.MinValue);
        DateTime? until = StartedAt is not null ? TeachingEndsAt : SemesterEnd?.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return (from is null || from < weekEnd) && (until is null || until > weekStart.Date);
    }
    public bool HasFinished => Status == SectionStatus.Completed ||
        (Status == SectionStatus.Closed && TeachingEndsAt is { } end && DateTime.Now >= end);
    public bool IsStudying => Status == SectionStatus.Closed && !HasFinished;
}
