namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class Assignment
{
    public int Id { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime DueAt { get; set; }
    public decimal MaxScore { get; set; }
    public string AttachmentPath { get; set; } = string.Empty;
    public string AttachmentName { get; set; } = string.Empty;
    // Old CSV files without this column retain the previous supported formats.
    public string AllowedSubmissionExtensions { get; set; } = ".pdf,.docx,.pptx,.xlsx,.zip,.txt,.png,.jpg";
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    // Grade component this assignment counts toward. Old CSV rows have no such column and read as None,
    // so existing assignments never start feeding Grade Entry without the lecturer choosing so.
    public GradeComponent GradeComponent { get; set; } = GradeComponent.None;

    public Assignment Clone() => (Assignment)MemberwiseClone();
}

public enum GradeComponent
{
    None = 0,
    Attendance = 1,
    Practical = 2,
    Midterm = 3,
    Final = 4
}
