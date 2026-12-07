namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class AttendanceSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SectionCode { get; set; } = string.Empty;
    public int SessionNo { get; set; }
    public string Code { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime LateAfter { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string OpenedBy { get; set; } = string.Empty;
}
