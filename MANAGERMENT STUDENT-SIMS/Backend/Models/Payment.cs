namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class Payment
{
    public int Id { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime PaidAt { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
}
