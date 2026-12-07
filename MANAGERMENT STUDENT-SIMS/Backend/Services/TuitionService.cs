using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class TuitionService(
    IPaymentContext payments, IStudentContext students, IEnrollmentContext enrollments,
    ClassSectionContextCsv sections, ICourseContext courses, IConfiguration configuration,
    IFeeChargeContext charges, ISemesterContext semesters)
{
    public Task<IReadOnlyList<FeeCharge>> GetCharges(CancellationToken token = default) => charges.GetAll(token);

    /// <summary>Creates a fee for every student or for the students registered in one class section.</summary>
    public async Task<FeeCharge> CreateCharge(string name, decimal amount, DateOnly dueDate, string semesterName,
        string targetType, string? sectionCode, string createdBy, CancellationToken token = default)
    {
        name = (name ?? string.Empty).Trim();
        semesterName = (semesterName ?? string.Empty).Trim();
        if (name.Length is 0 or > 200) throw new InvalidOperationException("The fee name must be 1 to 200 characters.");
        if (amount <= 0) throw new InvalidOperationException("The amount must be greater than 0.");
        if (amount > 1_000_000_000) throw new InvalidOperationException("The amount exceeds the limit (1,000,000,000 ₫).");
        if (decimal.Round(amount, 0) != amount) throw new InvalidOperationException("The amount must be a whole number of dong.");
        if (dueDate < DateOnly.FromDateTime(DateTime.Today)) throw new InvalidOperationException("The due date cannot be in the past.");
        var allSections = await sections.GetAllAsync(token);
        var knownSemester = (await semesters.GetAll(token)).Any(x => x.Name.Trim().Equals(semesterName, StringComparison.OrdinalIgnoreCase))
            || allSections.Any(x => x.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase));
        if (!knownSemester) throw new InvalidOperationException("Choose a semester from Semester Management.");
        var charge = new FeeCharge { Name = name, Amount = amount, DueDate = dueDate, SemesterName = semesterName, CreatedBy = createdBy, CreatedAt = DateTime.Now };
        if (targetType == FeeCharge.TargetSection)
        {
            var section = allSections.FirstOrDefault(x => x.SectionCode.Equals(sectionCode?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Class section not found.");
            if (!section.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Class {section.SectionCode} belongs to {section.SemesterName}, is not in the selected semester.");
            charge.TargetType = FeeCharge.TargetSection;
            charge.TargetSectionCode = section.SectionCode;
        }
        else if (targetType != FeeCharge.TargetAll) throw new InvalidOperationException("Invalid fee target.");
        await charges.Add(charge, token);
        return charge;
    }

    private readonly SemaphoreSlim gate = new(1, 1);
    public decimal PricePerCredit => configuration.GetValue<decimal>("Tuition:PricePerCredit");
    public Task<Payment?> GetPayment(int id, CancellationToken token = default) => payments.GetById(id, token);

    public async Task<StudentTuitionViewModel?> GetStudent(string studentCode, CancellationToken token = default)
    {
        var student = await students.GetByCode(studentCode, token);
        if (student is null) return null;
        if (PricePerCredit <= 0) throw new InvalidOperationException("No valid price per credit is configured.");
        var sectionLookup = (await sections.GetAllAsync(token))
            .GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var courseLookup = (await courses.GetAll(token))
            .GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var mine = (await enrollments.GetByStudent(studentCode, token))
            .Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var paid = (await payments.GetAll(token)).Where(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var creditsBySemester = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var enrollment in mine)
        {
            if (!sectionLookup.TryGetValue(enrollment.SectionCode, out var section)
                || !courseLookup.TryGetValue(section.CourseCode, out var course)) continue;
            creditsBySemester[section.SemesterName] = creditsBySemester.GetValueOrDefault(section.SemesterName) + course.TotalCredits;
        }
        // Fees for everyone, plus fees for the class sections this student is registered in.
        var mySections = mine.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var myCharges = (await charges.GetAll(token)).Where(x => x.TargetType == FeeCharge.TargetAll
            || (x.TargetType == FeeCharge.TargetSection && mySections.Contains(x.TargetSectionCode))).ToList();
        var names = creditsBySemester.Keys.Concat(paid.Select(x => x.SemesterName)).Concat(myCharges.Select(x => x.SemesterName))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x).ToList();
        var summaries = names.Select(name =>
        {
            var semesterPayments = paid.Where(x => x.SemesterName.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.PaidAt).ToList();
            var semesterCharges = myCharges.Where(x => x.SemesterName.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.DueDate).ToList();
            var credits = creditsBySemester.GetValueOrDefault(name);
            var due = credits * PricePerCredit + semesterCharges.Sum(x => x.Amount);
            var amountPaid = semesterPayments.Sum(x => x.Amount);
            return new TuitionSemesterSummary(name, credits, PricePerCredit, due, amountPaid,
                Math.Max(0, due - amountPaid), semesterPayments, semesterCharges);
        }).ToList();
        return new StudentTuitionViewModel(student, summaries);
    }

    public async Task<IReadOnlyList<StudentTuitionViewModel>> GetDebtors(CancellationToken token = default)
    {
        var result = new List<StudentTuitionViewModel>();
        foreach (var student in await students.GetAll(token))
        {
            var summary = await GetStudent(student.StudentCode, token);
            if (summary is not null && summary.TotalBalance > 0) result.Add(summary);
        }
        return result.OrderByDescending(x => x.TotalBalance).ToList();
    }

    public async Task<Payment> Record(string studentCode, string semesterName, decimal amount,
        DateTime paidAt, string method, string? note, string recordedBy, CancellationToken token = default)
    {
        ValidatePayment(amount, method);
        await gate.WaitAsync(token);
        try
        {
            var summary = await GetStudent(studentCode, token) ?? throw new InvalidOperationException("Student not found.");
            var semester = summary.Semesters.FirstOrDefault(x => x.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("The semester has no tuition due.");
            if (amount > semester.Balance) throw new InvalidOperationException($"The amount exceeds the balance ({semester.Balance:N0} ₫).");
            var all = await payments.GetAll(token);
            var item = new Payment
            {
                Id = all.Select(x => x.Id).DefaultIfEmpty().Max() + 1,
                StudentCode = studentCode, SemesterName = semester.SemesterName,
                Amount = amount, PaidAt = paidAt, Method = method.Trim(), Note = note?.Trim() ?? "", RecordedBy = recordedBy
            };
            await payments.Add(item, token);
            if (await payments.GetById(item.Id, token) is null) throw new IOException("Could not record the payment.");
            return item;
        }
        finally { gate.Release(); }
    }

    public async Task<(Payment Before, Payment After)> Edit(int id, decimal amount, DateTime paidAt,
        string method, string? note, string reason, CancellationToken token = default)
    {
        ValidatePayment(amount, method);
        if (string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("A reason for editing the record is required.");
        await gate.WaitAsync(token);
        try
        {
            var old = await payments.GetById(id, token) ?? throw new InvalidOperationException("Payment not found.");
            var summary = await GetStudent(old.StudentCode, token) ?? throw new InvalidOperationException("Student not found.");
            var semester = summary.Semesters.First(x => x.SemesterName.Equals(old.SemesterName, StringComparison.OrdinalIgnoreCase));
            if (amount > semester.Balance + old.Amount)
                throw new InvalidOperationException($"The amount exceeds the remaining balance after previous payments ({semester.Balance + old.Amount:N0} ₫).");
            var updated = new Payment
            {
                Id = old.Id, StudentCode = old.StudentCode, SemesterName = old.SemesterName,
                Amount = amount, PaidAt = paidAt, Method = method.Trim(), Note = note?.Trim() ?? "", RecordedBy = old.RecordedBy
            };
            await payments.Update(updated, token);
            var saved = await payments.GetById(id, token);
            if (saved is null || saved.Amount != updated.Amount || saved.PaidAt != updated.PaidAt || saved.Method != updated.Method)
                throw new IOException("Could not edit the payment.");
            return (old, updated);
        }
        finally { gate.Release(); }
    }

    public async Task<Payment> Cancel(int id, string reason, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("A reason for cancelling the record is required.");
        await gate.WaitAsync(token);
        try
        {
            var old = await payments.GetById(id, token) ?? throw new InvalidOperationException("Payment not found.");
            await payments.Delete(id, token);
            if (await payments.GetById(id, token) is not null) throw new IOException("Could not cancel the payment.");
            return old;
        }
        finally { gate.Release(); }
    }

    private static void ValidatePayment(decimal amount, string method)
    {
        if (amount <= 0) throw new InvalidOperationException("The amount must be greater than 0.");
        if (string.IsNullOrWhiteSpace(method) || method.Trim().Length > 100)
            throw new InvalidOperationException("Invalid payment method.");
    }
}
