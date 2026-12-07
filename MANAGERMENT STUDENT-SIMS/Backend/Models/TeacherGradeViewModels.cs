namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class TeacherGradeRowViewModel
{
    public int EnrollmentId { get; init; }
    public string StudentCode { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public decimal? ScoreAttendance { get; init; }
    public decimal? ScorePractical { get; init; }
    public decimal? ScoreMidterm { get; init; }
    public decimal? ScoreFinal { get; init; }
    public decimal? ScoreTotal10 { get; init; }
    public string LetterGrade { get; init; } = string.Empty;
    public decimal? ScoreGpa4 { get; init; }
    public string Note { get; init; } = string.Empty;
    public bool IsEntered { get; init; }
    // Components fed by assignments (read-only in Grade Entry) with graded/total progress.
    public IReadOnlyDictionary<GradeComponent, MANAGERMENT_STUDENT_SIMS.Services.ComponentProgress> Linked { get; init; }
        = new Dictionary<GradeComponent, MANAGERMENT_STUDENT_SIMS.Services.ComponentProgress>();
}

public sealed class TeacherGradesViewModel
{
    public IReadOnlyList<ClassSection> Classes { get; init; } = [];
    public ClassSection SelectedClass { get; init; } = new();
    public Course Course { get; init; } = new();
    public string FacultyName { get; init; } = string.Empty;
    public IReadOnlyList<TeacherGradeRowViewModel> Rows { get; init; } = [];
    public IReadOnlyDictionary<string, int> Distribution { get; init; } = new Dictionary<string, int>();
    public int EnteredCount { get; init; }
    public int MissingCount { get; init; }
    public decimal ProgressPercent { get; init; }
    public bool IsLocked { get; init; }
    // Number of linked assignments per component in this class (for the "from assignments" header hint).
    public IReadOnlyDictionary<GradeComponent, int> LinkedAssignmentCounts { get; init; } = new Dictionary<GradeComponent, int>();
}

public sealed class GradeEntryInput
{
    public int EnrollmentId { get; set; }
    public decimal? ScoreAttendance { get; set; }
    public decimal? ScorePractical { get; set; }
    public decimal? ScoreMidterm { get; set; }
    public decimal? ScoreFinal { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class GradeSaveViewModel
{
    public string SectionCode { get; set; } = string.Empty;
    public List<GradeEntryInput> Entries { get; set; } = [];
}

public sealed record GradeImportResult(int ImportedCount, IReadOnlyList<string> Errors)
{
    public bool IsSuccess => Errors.Count == 0;
}
