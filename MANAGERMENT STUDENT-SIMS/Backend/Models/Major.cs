namespace MANAGERMENT_STUDENT_SIMS.Models;

/// <summary>
/// A major (majors), stored in majors.csv. Students are linked by <see cref="Name"/>,
/// which must equal <c>Student.Major</c>.
/// </summary>
public sealed class Major
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// One course in a major's curriculum, stored in curriculum.csv. <see cref="PrerequisiteCodes"/>
/// (separated by ';') only names courses of the same major and applies to that major's students.
/// </summary>
public sealed class CurriculumCourse
{
    public int Id { get; set; }
    public string MajorCode { get; set; } = string.Empty;
    public string CourseCode { get; set; } = string.Empty;
    public string PrerequisiteCodes { get; set; } = string.Empty;
}
