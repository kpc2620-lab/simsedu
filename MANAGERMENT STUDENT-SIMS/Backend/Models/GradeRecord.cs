namespace MANAGERMENT_STUDENT_SIMS.Models;
public sealed class GradeRecord
{
    public int Id { get; set; }
    public int EnrollmentId { get; set; }
    public decimal ScoreAttendance { get; set; }
    public decimal ScorePractical { get; set; }
    public decimal ScoreMidterm { get; set; }
    public decimal ScoreFinal { get; set; }
    public decimal ScoreTotal10 { get; set; }
    public string LetterGrade { get; set; } = string.Empty;
    public decimal ScoreGpa4 { get; set; }
    public string Note { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    // Components (CC,TH,GK,CK) that have no official value yet, e.g. an assignment-linked component with
    // ungraded work or a column the lecturer left blank. Old CSV rows have no column -> "" -> all values official.
    // While a component with weight > 0 is pending there is no TOTAL/letter/4-pt and the sheet cannot be locked.
    public string PendingComponents { get; set; } = string.Empty;

    public GradeRecord Clone() => (GradeRecord)MemberwiseClone();
}
