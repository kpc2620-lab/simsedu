using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class ProfileViewModel
{
    public string FullName { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string DepartmentName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public bool HasPhone { get; init; }
    public string RelatedCode { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public string Major { get; init; } = string.Empty;
    public string Cohort { get; init; } = string.Empty;
    public DateOnly? DateOfBirth { get; init; }
    public string Gender { get; init; } = string.Empty;
    public AcademicStatus? AcademicStatus { get; init; }
    public int? CumulativeCredits { get; init; }
    public decimal? Cpa { get; init; }
    public string AcademicDegree { get; init; } = string.Empty;
    public AccountStatus AccountStatus { get; init; } = AccountStatus.Active;
    public DateTime? LastLogin { get; init; }
    /// <summary>Teacher: assigned sections. Student: registered sections.</summary>
    public int SectionCount { get; init; }
    /// <summary>Teacher: registered students across their sections.</summary>
    public int StudentCount { get; init; }
    /// <summary>Student: credits of currently registered sections.</summary>
    public int RegisteredCredits { get; init; }
    public bool HasAvatar { get; init; }
}

public sealed class ProfileContactInput
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    [StringLength(150)]
    public string Email { get; set; } = string.Empty;

    [Phone(ErrorMessage = "Invalid phone number format.")]
    [StringLength(30)]
    public string? Phone { get; set; }
}

public sealed class ChangePasswordInput
{
    [Required(ErrorMessage = "Enter your old password.")]
    public string OldPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password.")]
    [MinLength(8, ErrorMessage = "The new password must be at least 8 characters.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Re-enter the new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The two new passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
