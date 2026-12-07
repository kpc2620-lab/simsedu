namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed record ClassAttendanceReportRow(Student Student, int Present, int Late, int Excused, int Absent,
    int RecordedSessions, decimal AbsenceRate);

public sealed record ClassGradeReportRow(Student Student, decimal? ScoreTotal10, string LetterGrade, string Status);

public sealed record ClassAssignmentReportRow(Assignment Assignment, int SubmittedCount, int LateCount,
    decimal SubmissionRate, decimal? AverageScore);

public sealed record ClassAttentionReportRow(Student Student, IReadOnlyList<string> Reasons);

public sealed record ClassGradeDistributionRow(string Label, int Count, decimal TopPercent, decimal HeightPercent);

public sealed class ClassReportViewModel
{
    public ClassSection Section { get; init; } = new();
    public string CourseName { get; init; } = string.Empty;
    public IReadOnlyList<ClassAttendanceReportRow> AttendanceRows { get; init; } = [];
    public IReadOnlyList<ClassGradeReportRow> GradeRows { get; init; } = [];
    public IReadOnlyList<ClassAssignmentReportRow> AssignmentRows { get; init; } = [];
    public IReadOnlyList<ClassAttentionReportRow> AttentionRows { get; init; } = [];
    public int EnteredGradeCount { get; init; }
    public decimal? AverageGrade { get; init; }
    public decimal? HighestGrade { get; init; }
    public decimal? LowestGrade { get; init; }
    public decimal? PassRate { get; init; }
    public IReadOnlyList<ClassGradeDistributionRow> GradeDistribution { get; init; } = [];
}
