using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class StudentListViewModel
{
    public IReadOnlyList<Student> Students { get; init; } = [];
    public IReadOnlyList<string> StudentCodes { get; init; } = [];
    public IReadOnlyList<string> Majors { get; init; } = [];
    public IReadOnlyList<string> Cohorts { get; init; } = [];
    public IReadOnlyList<string> Statuses { get; init; } = [];
    /// <summary>Majors offered in the add/edit form: Major Management plus majors already on student records.</summary>
    public IReadOnlyList<string> FormMajors { get; init; } = [];
    /// <summary>Suggested cohorts for the form (recent years plus existing ones); other values can still be typed.</summary>
    public IReadOnlyList<string> FormCohorts { get; init; } = [];
    public string Search { get; init; } = string.Empty;
    public string Major { get; init; } = string.Empty;
    public string Cohort { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalItems { get; init; }
    public int TotalPages { get; init; } = 1;
    public int ActiveCount { get; init; }
    public int WarningCount { get; init; }
    public int PausedCount { get; init; }
    public int TotalCount { get; init; }
    public decimal AverageCpa { get; init; }
}

public sealed class StudentFormViewModel
{
    public string? Id { get; set; }

    [Required(ErrorMessage = "Student ID is required.")]
    [StringLength(20, MinimumLength = 3, ErrorMessage = "Student ID must be 3 to 20 characters.")]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "Student ID may only contain letters, digits and hyphens.")]
    [Display(Name = "Student ID")]
    public string StudentCode { get; set; } = string.Empty;

    [Display(Name = "Username")]
    public string Username { get; set; } = string.Empty;

    [DataType(DataType.Password)]
    [Display(Name = "Initial password")]
    public string InitialPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Date of birth is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Date of birth")]
    public DateOnly DateOfBirth { get; set; } = new(2005, 1, 1);

    [Required(ErrorMessage = "Gender is required.")]
    public string Gender { get; set; } = "Nam";

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email.")]
    public string Email { get; set; } = string.Empty;

    // Optional field: nullable so an empty value does not trigger the implicit [Required] of a non-nullable string.
    [RegularExpression("^[0-9+ .()-]{8,20}$", ErrorMessage = "Invalid phone number.")]
    [Display(Name = "Phone number")]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "Major is required.")]
    [Display(Name = "Major")]
    public string Major { get; set; } = string.Empty;

    [Required(ErrorMessage = "Cohort is required.")]
    [RegularExpression("^[Kk][0-9]{2}$", ErrorMessage = "Cohort format is K + 2 digits, e.g. K24.")]
    [Display(Name = "Cohort")]
    public string Cohort { get; set; } = string.Empty;

    [Required(ErrorMessage = "Status is required.")]
    public string Status { get; set; } = "Studying";
}
