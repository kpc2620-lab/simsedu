namespace MANAGERMENT_STUDENT_SIMS.Models;
public sealed class Course
{
    public int Id { get; set; }
    public string CourseCode { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public int TotalCredits { get; set; }
    public decimal WeightAttendance { get; set; }
    public decimal WeightPractical { get; set; }
    public decimal WeightMidterm { get; set; }
    public decimal WeightFinal { get; set; }
    public string PrerequisiteCodes { get; set; } = string.Empty;
}
