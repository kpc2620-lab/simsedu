namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class StudentAttendanceViewModel
{
    public IReadOnlyList<StudentAttendanceClass> Classes { get; init; } = [];
    public string ActiveTab { get; init; } = "code";
}

public sealed class StudentAttendanceClass
{
    public string SectionCode { get; init; } = string.Empty;
    public string CourseName { get; init; } = string.Empty;
    public int Present { get; init; }
    public int Late { get; init; }
    public int Excused { get; init; }
    public int Absent { get; init; }
    public decimal AbsenceRate { get; init; }
    public IReadOnlyList<AttendanceRecord> Records { get; init; } = [];
    public AttendanceSession? OpenSession { get; init; }
}
