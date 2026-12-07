using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class TeacherAttendanceStudentViewModel
{
    public int EnrollmentId { get; init; }
    public string StudentCode { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public AttendanceStatus Status { get; init; }
    public bool HasRecord { get; init; }
    public string Source { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public decimal AbsenceRate { get; init; }
    public bool IsWarning => AbsenceRate > 20;
}

public sealed class TeacherAttendanceViewModel
{
    public IReadOnlyList<ClassSection> Classes { get; init; } = [];
    public ClassSection? SelectedClass { get; init; }
    public Course? Course { get; init; }
    public IReadOnlyList<TeacherAttendanceStudentViewModel> Students { get; init; } = [];
    public int SessionNo { get; init; } = 1;
    public int PlannedSessions { get; init; } = 15;
    public bool IsLocked { get; init; }
    public AttendanceSession? ActiveSession { get; init; }
    public int PresentCount { get; init; }
    public int LateCount { get; init; }
    public int AbsentCount { get; init; }
    public decimal AttendanceRate { get; init; }
}

public sealed class AttendanceEntryInput
{
    public int EnrollmentId { get; set; }
    public AttendanceStatus? Status { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class AttendanceSaveViewModel
{
    [Required] public string SectionCode { get; set; } = string.Empty;
    [Range(1, 30)] public int SessionNo { get; set; }
    public List<AttendanceEntryInput> Entries { get; set; } = [];
}
