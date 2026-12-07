using System.ComponentModel.DataAnnotations;

namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed class CourseListViewModel
{
    public IReadOnlyList<Course> Courses { get; init; } = [];
    public IReadOnlyList<Course> AllCourses { get; init; } = [];
    public IReadOnlyList<int> CreditOptions { get; init; } = [];
    public string Search { get; init; } = string.Empty;
    public int? Credits { get; init; }
    public string Prerequisite { get; init; } = string.Empty;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalItems { get; init; }
    public int TotalPages { get; init; } = 1;
    public int TotalCourses { get; init; }
    public int TotalCredits { get; init; }
    public int WithPrerequisite { get; init; }
    /// <summary>Course code → prerequisites set for it in each major's curriculum.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<MANAGERMENT_STUDENT_SIMS.Services.MajorPrerequisite>> MajorPrerequisites { get; init; }
        = new Dictionary<string, IReadOnlyList<MANAGERMENT_STUDENT_SIMS.Services.MajorPrerequisite>>();
    public IReadOnlyList<Major> Majors { get; init; } = [];
    /// <summary>Course code → codes of the majors it belongs to (prefills the form on edit).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> CourseMajors { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
}

public sealed class CourseFormViewModel
{
    public string? OriginalCode { get; set; }

    [Required(ErrorMessage = "Course code is required.")]
    [StringLength(20, MinimumLength = 2)]
    [RegularExpression("^[A-Za-z0-9-]+$", ErrorMessage = "Course code may only contain letters, digits and hyphens.")]
    public string CourseCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vietnamese name is required.")]
    [StringLength(150)]
    public string NameVi { get; set; } = string.Empty;

    [Required(ErrorMessage = "English name is required.")]
    [StringLength(150)]
    public string NameEn { get; set; } = string.Empty;

    [Range(1, 10, ErrorMessage = "Credits must be from 1 to 10.")]
    public int TotalCredits { get; set; } = 3;

    // Optional: the form no longer edits catalog prerequisites (they are set per major), and an empty value must not
    // trigger the implicit [Required] that a non-nullable string gets.
    public string? PrerequisiteCodes { get; set; }

    /// <summary>Majors whose curriculum should contain this course.</summary>
    public List<string> MajorCodes { get; set; } = [];

    [Range(0, 100)] public decimal WeightAttendance { get; set; } = 10;
    [Range(0, 100)] public decimal WeightPractical { get; set; } = 20;
    [Range(0, 100)] public decimal WeightMidterm { get; set; } = 20;
    [Range(0, 100)] public decimal WeightFinal { get; set; } = 50;

}
