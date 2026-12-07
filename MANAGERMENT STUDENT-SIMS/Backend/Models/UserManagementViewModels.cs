using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class UserListViewModel
{
    public IReadOnlyList<User> Users { get; init; } = [];
    public IReadOnlyList<string> Roles { get; init; } = [];
    public IReadOnlyList<string> Departments { get; init; } = [];
    public string Search { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalItems { get; init; }
    public int TotalPages { get; init; } = 1;
    public int TotalUsers { get; init; }
    public int ActiveUsers { get; init; }
    public int LockedUsers { get; init; }
    public int AdminUsers { get; init; }
    public int TeacherUsers { get; init; }
    public int StudentUsers { get; init; }
    public int CurrentUserId { get; init; }
}

public sealed class CreateUserViewModel
{
    [Required, StringLength(50, MinimumLength = 3)] public string Username { get; set; } = string.Empty;
    [Required, StringLength(100)] public string FullName { get; set; } = string.Empty;
    [Required, EmailAddress] public string Email { get; set; } = string.Empty;
    [Required, StringLength(100, MinimumLength = 8)] public string Password { get; set; } = string.Empty;
    [Required] public string Role { get; set; } = "Admin";
    [Required] public string DepartmentName { get; set; } = string.Empty;
    public string RelatedEntityId { get; set; } = string.Empty;
}
