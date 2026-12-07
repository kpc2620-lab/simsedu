namespace MANAGERMENT_STUDENT_SIMS.Models;
public sealed class Enrollment
{
    public int Id { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public int SectionId { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public DateTime RegisteredAt { get; set; }
    public EnrollmentStatus Status { get; set; } = EnrollmentStatus.Registered;
}
