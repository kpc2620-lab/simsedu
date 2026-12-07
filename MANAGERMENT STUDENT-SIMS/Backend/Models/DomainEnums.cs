namespace MANAGERMENT_STUDENT_SIMS.Models;
public enum AccountStatus { Active, Inactive, Locked }
public enum AcademicStatus { Studying, AcademicWarning, Reserved, Graduated, Suspended }
public enum SectionStatus { Draft, Open, Closed, Completed, Cancelled }
public enum EnrollmentStatus { Registered, Cancelled, Completed, PendingApproval }
public enum AttendanceStatus { Present, Absent, Late, Excused }
public sealed record RuleResult(bool IsSuccess, string Message)
{
    public static RuleResult Success(string message = "Valid") => new(true, message);
    public static RuleResult Failure(string message) => new(false, message);
}
