namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class AdminTeachingViewModel
{
    public IReadOnlyList<ClassSection> Classes { get; init; } = [];
    public ClassSection? Selected { get; init; }
    public IReadOnlyList<string> Semesters { get; init; } = [];
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public IReadOnlyList<Faculty> Faculties { get; init; } = [];
    public IReadOnlyList<AdminTeachingClassRow> ClassRows { get; init; } = [];
    public IReadOnlyList<AdminTeachingStudentRow> Students { get; init; } = [];
    public IReadOnlyList<AdminTeachingSessionRow> Sessions { get; init; } = [];
    public IReadOnlyList<AdminTeachingAttendanceEdit> AttendanceEdits { get; init; } = [];
    public string Search { get; init; } = "";
    public string FacultyCode { get; init; } = "";
    public string Semester { get; init; } = "";
    public string CourseCode { get; init; } = "";
    public string Status { get; init; } = "";
    public string GradeStatus { get; init; } = "";
    public int EnteredCount { get; init; }
    public IReadOnlyList<AdminTeachingClassRow> PendingGrades { get; init; } = [];
}

public sealed record AdminTeachingClassRow(ClassSection Section, string CourseName, string FacultyName,
    int StudentCount, int ClosedSessions, int TotalSessions, string GradeStatus, int EnteredCount);
public sealed record AdminTeachingStudentRow(Student Student, int Present, int Late, int Excused, int Absent,
    decimal AbsenceRate, GradeRecord? Grade);
public sealed record AdminTeachingSessionRow(int SessionNo, int RecordedCount, bool IsLocked);
public sealed record AdminTeachingAttendanceEdit(int SessionNo, string StudentCode, string FullName,
    AttendanceStatus Status, bool IsLocked, string Source);
