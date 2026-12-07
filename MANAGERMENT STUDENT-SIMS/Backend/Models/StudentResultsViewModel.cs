namespace MANAGERMENT_STUDENT_SIMS.Models;

// View data only; no persistence schema is added.
public sealed record StudentResultsViewModel(Student Student, IReadOnlyList<StudentResultsViewModel.Semester> Semesters,
    decimal CalculatedCpa, int CalculatedCredits, int PassedCredits, bool CpaMismatch)
{
    public const int ProgramCredits = 135;
    public string Classification => CalculatedCredits == 0 ? "Not ranked" : CalculatedCpa switch
    {
        >= 3.6m => "Excellent", >= 3.2m => "Good", >= 2.5m => "Fair",
        >= 2m => "Average", >= 1m => "Weak", _ => "Poor"
    };

    public sealed record Semester(string Name, IReadOnlyList<CourseResult> Courses, decimal Gpa4, int PassedCredits);
    public sealed record CourseResult(string SectionCode, string CourseCode, string CourseName, int Credits,
        GradeRecord? LockedGrade);
}
