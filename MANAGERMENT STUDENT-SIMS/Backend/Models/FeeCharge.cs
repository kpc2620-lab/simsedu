namespace MANAGERMENT_STUDENT_SIMS.Models;

/// <summary>
/// An extra amount students must pay (khoản thu), stored in SQL Server (dbo.FeeCharges). It is added to what a student owes for
/// <see cref="SemesterName"/>. Payments the student makes are still recorded in dbo.Payments.
/// </summary>
public sealed class FeeCharge
{
    public const string TargetAll = "All";
    public const string TargetSection = "Section";

    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateOnly DueDate { get; set; }
    public string SemesterName { get; set; } = string.Empty;
    /// <summary><see cref="TargetAll"/> = every student; <see cref="TargetSection"/> = students registered in <see cref="TargetSectionCode"/>.</summary>
    public string TargetType { get; set; } = TargetAll;
    public string TargetSectionCode { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public string TargetText => TargetType == TargetSection ? $"Class {TargetSectionCode}" : "All students";
}
