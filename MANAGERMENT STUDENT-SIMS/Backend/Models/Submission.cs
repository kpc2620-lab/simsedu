namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class Submission
{
    public int Id { get; set; }
    public int AssignmentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }
    public bool IsLate { get; set; }
    public decimal? Score { get; set; }
    public string Feedback { get; set; } = string.Empty;
    public DateTime? GradedAt { get; set; }

    public Submission Clone() => (Submission)MemberwiseClone();
}
