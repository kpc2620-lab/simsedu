using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;

namespace MANAGERMENT_STUDENT_SIMS.Api;

// Response shapes shared by the Admin, Teacher and Student APIs. Models are never returned directly:
// Student/Faculty inherit PasswordHash, and Assignment/Submission carry server file paths.

public sealed record PagedDto<T>(int Total, int Page, int PageSize, IReadOnlyList<T> Items);

public sealed record StudentDto(string StudentCode, string FullName, string Email, string ClassName, string Major, string Cohort,
    string AcademicStatus, int CumulativeCredits, decimal Cpa, DateOnly DateOfBirth, string Gender, string Phone, string AccountStatus);

public sealed record RosterStudentDto(string StudentCode, string FullName, string Email, string ClassName, string Major, string Cohort);

public sealed record LecturerDto(string FacultyCode, string FullName, string Email, string Department, string AcademicDegree,
    string Phone, string AccountStatus);

public sealed record CourseDto(string CourseCode, string Name, string NameEn, int Credits, decimal WeightAttendance,
    decimal WeightPractical, decimal WeightMidterm, decimal WeightFinal, string PrerequisiteCodes);

public sealed record SectionDto(string SectionCode, string CourseCode, string CourseName, int Credits, string FacultyCode,
    string FacultyName, string SemesterName, string Room, int DayOfWeek, int StartPeriod, int EndPeriod, string ClassTime,
    int MinCapacity, int MaxCapacity, int RegisteredCount, string Status, DateTime? StartedAt);

public sealed record UserAccountDto(int Id, string Username, string FullName, string Email, string Role, string Department,
    string Status, DateTime? LastLogin, string RelatedCode);

public sealed record AuditLogDto(string Id, DateTime Timestamp, string Username, string Role, string Action, string EntityType,
    string EntityId, string Details, string Severity, string IpAddress);

public sealed record GradeDto(decimal Attendance, decimal Practical, decimal Midterm, decimal Final, decimal Total10,
    string Letter, decimal Gpa4, bool IsLocked, string PendingComponents, string Note);

public sealed record ResultCourseDto(string SectionCode, string CourseCode, string CourseName, int Credits, GradeDto? Grade);
public sealed record ResultSemesterDto(string Name, decimal Gpa4, int PassedCredits, IReadOnlyList<ResultCourseDto> Courses);
public sealed record ResultsDto(string StudentCode, string FullName, decimal Cpa, int CalculatedCredits, int PassedCredits,
    int ProgramCredits, string Classification, IReadOnlyList<ResultSemesterDto> Semesters);

public sealed record PaymentDto(int Id, decimal Amount, DateTime PaidAt, string Method, string Note);
public sealed record ChargeDto(int Id, string Name, decimal Amount, DateOnly DueDate, string Target);
public sealed record TuitionSemesterDto(string SemesterName, int Credits, decimal PricePerCredit, decimal CreditFee, decimal Due,
    decimal Paid, decimal Balance, string Status, IReadOnlyList<PaymentDto> Payments, IReadOnlyList<ChargeDto> Charges);
public sealed record TuitionDto(string StudentCode, string FullName, decimal TotalBalance, IReadOnlyList<TuitionSemesterDto> Semesters);

public sealed record AttendanceEntryDto(int SessionNo, string Status, string Note, bool IsLocked, string Source);

public sealed record AssignmentDto(int Id, string SectionCode, string Title, string Description, DateTime DueAt, decimal MaxScore,
    string GradeComponent, string AttachmentName, string AllowedExtensions, DateTime CreatedAt);

public sealed record SubmissionDto(int Id, int AssignmentId, string StudentCode, string StudentName, string FileName, string Note,
    DateTime SubmittedAt, bool IsLate, decimal? Score, string Feedback, DateTime? GradedAt);

public sealed record MaterialDto(int Id, string SectionCode, int WeekNo, string Title, string Description, string Type,
    string Url, string FileName, DateTime UploadedAt);

/// <summary>Model → DTO mappers, so every endpoint shapes the same data the same way.</summary>
public static class ApiMap
{
    public static MaterialDto Material(CourseMaterial x) => new(x.Id, x.SectionCode, x.WeekNo, x.Title, x.Description, x.Type,
        x.Url, x.OriginalFileName, x.UploadedAt);

    public static PagedDto<T> Page<T>(IEnumerable<T> source, int page, int pageSize)
    {
        var list = source as IReadOnlyList<T> ?? source.ToList();
        pageSize = Math.Clamp(pageSize, 1, 200);
        page = Math.Max(1, page);
        return new(list.Count, page, pageSize, list.Skip((page - 1) * pageSize).Take(pageSize).ToList());
    }

    public static StudentDto Student(Student x) => new(x.StudentCode, x.FullName, x.Email, x.ClassName, x.Major, x.Cohort,
        x.AcademicStatus.ToString(), x.CumulativeCredits, x.Cpa, x.DateOfBirth, x.Gender, x.Phone, x.Status.ToString());

    public static RosterStudentDto Roster(Student x) => new(x.StudentCode, x.FullName, x.Email, x.ClassName, x.Major, x.Cohort);

    public static LecturerDto Lecturer(Faculty x) => new(x.FacultyCode, x.FullName, x.Email, x.DepartmentName, x.AcademicDegree,
        x.Phone, x.Status.ToString());

    public static CourseDto Course(Course x) => new(x.CourseCode, x.NameVi, x.NameEn, x.TotalCredits, x.WeightAttendance,
        x.WeightPractical, x.WeightMidterm, x.WeightFinal, x.PrerequisiteCodes);

    public static UserAccountDto Account(User x) => new(x.Id, x.Username, x.FullName, x.Email, x.Role, x.DepartmentName,
        x.Status.ToString(), x.LastLogin, x.RelatedEntityId);

    public static AuditLogDto Audit(AuditLog x) => new(x.Id, x.Timestamp, x.Username, x.Role, x.Action, x.EntityType,
        x.EntityId, x.Details, x.Severity, x.IpAddress);

    public static GradeDto? Grade(GradeRecord? x) => x is null ? null : new(x.ScoreAttendance, x.ScorePractical, x.ScoreMidterm,
        x.ScoreFinal, x.ScoreTotal10, x.LetterGrade, x.ScoreGpa4, x.IsLocked, x.PendingComponents, x.Note);

    public static ResultsDto Results(StudentResultsViewModel x) => new(x.Student.StudentCode, x.Student.FullName, x.CalculatedCpa,
        x.CalculatedCredits, x.PassedCredits, StudentResultsViewModel.ProgramCredits, x.Classification,
        x.Semesters.Select(s => new ResultSemesterDto(s.Name, s.Gpa4, s.PassedCredits,
            s.Courses.Select(c => new ResultCourseDto(c.SectionCode, c.CourseCode, c.CourseName, c.Credits, Grade(c.LockedGrade))).ToList())).ToList());

    public static TuitionDto Tuition(StudentTuitionViewModel x) => new(x.Student.StudentCode, x.Student.FullName, x.TotalBalance,
        x.Semesters.Select(s => new TuitionSemesterDto(s.SemesterName, s.Credits, s.PricePerCredit, s.CreditFee, s.Due, s.Paid,
            s.Balance, s.Status,
            s.Payments.Select(p => new PaymentDto(p.Id, p.Amount, p.PaidAt, p.Method, p.Note)).ToList(),
            s.Charges.Select(c => new ChargeDto(c.Id, c.Name, c.Amount, c.DueDate, c.TargetText)).ToList())).ToList());

    public static AttendanceEntryDto Attendance(AttendanceRecord x) => new(x.SessionNo, x.Status.ToString(), x.Note, x.IsLocked, x.Source);

    public static AssignmentDto Assignment(Assignment x) => new(x.Id, x.SectionCode, x.Title, x.Description, x.DueAt, x.MaxScore,
        x.GradeComponent.ToString(), x.AttachmentName, x.AllowedSubmissionExtensions, x.CreatedAt);

    public static SubmissionDto Submission(Submission x, string studentName) => new(x.Id, x.AssignmentId, x.StudentCode, studentName,
        x.OriginalFileName, x.Note, x.SubmittedAt, x.IsLate, x.Score, x.Feedback, x.GradedAt);

    /// <summary>One class section with its course, lecturer and current registered count.</summary>
    public static SectionDto Section(ClassSection x, IReadOnlyDictionary<string, Course> courses,
        IReadOnlyDictionary<string, Faculty> faculties, IReadOnlyList<Enrollment> enrollments)
    {
        courses.TryGetValue(x.CourseCode, out var course);
        faculties.TryGetValue(x.FacultyCode, out var faculty);
        return new(x.SectionCode, x.CourseCode, course?.NameVi ?? x.CourseCode, course?.TotalCredits ?? 0, x.FacultyCode,
            faculty?.FullName ?? x.FacultyCode, x.SemesterName, x.Room, x.DayOfWeek, x.StartPeriod, x.EndPeriod,
            ClassPeriods.Range(x.StartPeriod, x.EndPeriod), x.MinCapacity, x.MaxCapacity,
            enrollments.Count(e => e.Status == EnrollmentStatus.Registered && e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)),
            x.Status.ToString(), x.StartedAt);
    }

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
