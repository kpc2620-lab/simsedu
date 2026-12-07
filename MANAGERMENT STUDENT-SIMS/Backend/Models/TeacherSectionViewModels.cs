namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class TeacherSectionCardViewModel
{
    public ClassSection Section { get; init; } = new();
    public Course Course { get; init; } = new();
    public int StudentCount { get; init; }
    public int CompletedSessions { get; init; }
    public int? PlannedSessions { get; init; }
    public int GradeCount { get; init; }
    public bool GradesLocked { get; init; }
    public DateTime? NextClassAt { get; init; }
    public string DepartmentName { get; init; } = string.Empty;
    public string ClassTime { get; init; } = string.Empty;
}

public sealed class TeacherSectionsViewModel
{
    public IReadOnlyList<TeacherSectionCardViewModel> Classes { get; init; } = [];
    public IReadOnlyList<TeacherSectionCardViewModel> UpcomingClasses { get; init; } = [];
    public IReadOnlyList<string> Semesters { get; init; } = [];
    public string Semester { get; init; } = string.Empty;
    public string Search { get; init; } = string.Empty;
    public string CourseGroup { get; init; } = string.Empty;
    public IReadOnlyList<string> CourseGroups { get; init; } = [];
    public int TotalClasses { get; init; }
    public int TotalStudents { get; init; }
    public bool IsAdminReadOnly { get; init; }
    public decimal? StandardTeachingHours { get; init; }
    public decimal CompletedTeachingHours { get; init; }
    public string? DepartmentNotice { get; init; }
    public string? GradeDeadline { get; init; }
}

public sealed class TeacherClassRosterViewModel
{
    public TeacherSectionCardViewModel Class { get; init; } = new();
    public IReadOnlyList<Student> Students { get; init; } = [];
}
