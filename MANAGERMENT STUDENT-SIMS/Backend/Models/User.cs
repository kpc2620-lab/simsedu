namespace MANAGERMENT_STUDENT_SIMS.Models;

public abstract class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public AccountStatus Status { get; set; } = AccountStatus.Active;
    public DateTime? LastLogin { get; set; }
    public string RelatedEntityId { get; set; } = string.Empty;
    public abstract string GetDashboardRoute();
}

public sealed class Admin : User { public override string GetDashboardRoute() => "/Admin"; }
public sealed class Faculty : User
{
    public string FacultyCode { get; set; } = string.Empty;
    public string AcademicDegree { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public override string GetDashboardRoute() => "/Teacher";
}
public sealed class Role { public string Name { get; set; } = string.Empty; public List<Permission> Permissions { get; set; } = []; }
public sealed class Permission { public string RoleName { get; set; } = string.Empty; public string Module { get; set; } = string.Empty; public string Action { get; set; } = string.Empty; }
public sealed class Department { public string Name { get; set; } = string.Empty; }
// Stored in semesters.csv. Teaching dates of the semester; registration windows stay in registrationperiods.csv.
public sealed class Semester
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
}
