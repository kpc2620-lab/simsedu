namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class Student : User
{
    public string StudentCode { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string Major { get; set; } = string.Empty;
    public AcademicStatus AcademicStatus { get; set; } = AcademicStatus.Studying;
    public int CumulativeCredits { get; set; }
    public decimal Cpa { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public string Gender { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Cohort { get; set; } = string.Empty;
    public override string GetDashboardRoute() => "/Student";
}