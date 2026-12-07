namespace MANAGERMENT_STUDENT_SIMS.Models;
public sealed class AttendanceRecord
{
    public int Id { get; set; }
    public int EnrollmentId { get; set; }
    public int SessionNo { get; set; }
    public AttendanceStatus Status { get; set; }
    public string Note { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public string Source { get; set; } = "Teacher";
}
