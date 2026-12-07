using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class FacultyListViewModel
{
    public IReadOnlyList<Faculty> Faculties { get; init; } = [];
    public IReadOnlyList<string> Departments { get; init; } = [];
    public IReadOnlyList<string> Degrees { get; init; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<ClassSection>> ClassesByFaculty { get; init; }
        = new Dictionary<string, IReadOnlyList<ClassSection>>();
    public string NextCode { get; init; } = "";
    public string Search { get; init; } = "";
    public string Department { get; init; } = "";
    public string Degree { get; init; } = "";
    public int Page { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public int TotalItems { get; init; }
}

public sealed class FacultyFormViewModel
{
    [Required] public string FacultyCode { get; set; } = "";
    [Required, StringLength(100)] public string FullName { get; set; } = "";
    [Required] public string AcademicDegree { get; set; } = "";
    [Required] public string DepartmentName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    // Nullable: these are optional (or absent on the edit form), and a non-nullable string would get an implicit [Required].
    [RegularExpression("^[0-9+ .()-]{8,20}$", ErrorMessage = "Invalid phone number.")]
    public string? Phone { get; set; }
    public string? Username { get; set; }
    public string? InitialPassword { get; set; }
}
