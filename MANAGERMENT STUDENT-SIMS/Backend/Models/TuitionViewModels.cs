namespace MANAGERMENT_STUDENT_SIMS.Models;

/// <summary><paramref name="Due"/> = credits × price per credit + <paramref name="Charges"/>.</summary>
public sealed record TuitionSemesterSummary(
    string SemesterName, int Credits, decimal PricePerCredit, decimal Due,
    decimal Paid, decimal Balance, IReadOnlyList<Payment> Payments, IReadOnlyList<FeeCharge> Charges)
{
    public decimal CreditFee => Credits * PricePerCredit;
    public string Status => Due == 0 || Paid == 0 ? "Unpaid" : Balance == 0 ? "Paid in full" : "Partially paid";
}

public sealed record StudentTuitionViewModel(Student Student, IReadOnlyList<TuitionSemesterSummary> Semesters)
{
    public decimal TotalBalance => Semesters.Sum(x => x.Balance);
}
