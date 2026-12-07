namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class SectionAssignmentViewModel
{
    public IReadOnlyList<ClassSection> Sections { get; init; } = [];
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public IReadOnlyList<Faculty> Faculties { get; init; } = [];
    public ClassSection? SelectedSection { get; init; }
    public Course? SelectedCourse { get; init; }
    public Faculty? SelectedFaculty { get; init; }
    public IReadOnlyList<StudentEligibilityViewModel> Candidates { get; init; } = [];
    public IReadOnlyList<AssignedStudentViewModel> AssignedStudents { get; init; } = [];
    public IReadOnlyList<AuditLog> RecentLogs { get; init; } = [];
    public IReadOnlyList<AuditLog> BatchLogs { get; init; } = [];
    public IReadOnlyList<string> Majors { get; init; } = [];
    public IReadOnlyList<string> Cohorts { get; init; } = [];
    public string Search { get; init; } = string.Empty;
    public string Major { get; init; } = string.Empty;
    public string Cohort { get; init; } = string.Empty;
    public int CurrentEnrollment { get; init; }
}

public sealed class StudentEligibilityViewModel
{
    public required Student Student { get; init; }
    public bool IsEligible { get; init; }
    public bool IsEligibleWithOverflow { get; init; }
    public IReadOnlyList<string> Reasons { get; init; } = [];
}

public sealed class AssignedStudentViewModel
{
    public required Student Student { get; init; }
    public required Enrollment Enrollment { get; init; }
}
