using System.Globalization;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class TuitionController(StudentService students, TuitionService tuition, IAuditLogService audit,
    SemesterService semesters, MANAGERMENT_STUDENT_SIMS.Contexts.ClassSectionContextCsv sections) : Controller
{
    public async Task<IActionResult> Index(string? search, string? studentCode, CancellationToken token)
    {
        ViewBag.Search = search ?? "";
        ViewBag.Charges = (await tuition.GetCharges(token)).OrderByDescending(x => x.CreatedAt).ToList();
        ViewBag.Semesters = await semesters.GetSelectableNamesAsync(token);
        ViewBag.CurrentSemester = (await semesters.GetCurrentAsync(token))?.Name ?? "";
        ViewBag.Sections = (await sections.GetAllAsync(token)).Where(x => x.Status != SectionStatus.Cancelled)
            .OrderBy(x => x.SemesterName).ThenBy(x => x.SectionCode).ToList();
        ViewBag.Matches = string.IsNullOrWhiteSpace(search) ? new List<MANAGERMENT_STUDENT_SIMS.Models.Student>()
            : (await students.GetAll(token)).Where(x => Normalize(x.StudentCode).Contains(Normalize(search))
                || Normalize(x.FullName).Contains(Normalize(search))).OrderBy(x => x.StudentCode).Take(20).ToList();
        ViewBag.Debtors = await tuition.GetDebtors(token);
        if (string.IsNullOrWhiteSpace(studentCode)) return View();
        var summary = await tuition.GetStudent(studentCode, token);
        return summary is null ? NotFound() : View(summary);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCharge(string name, decimal amount, DateOnly dueDate, string semesterName,
        string targetType, string? sectionCode, CancellationToken token)
    {
        try
        {
            if (dueDate == default) throw new InvalidOperationException("Enter a due date.");
            var charge = await tuition.CreateCharge(name, amount, dueDate, semesterName, targetType, sectionCode,
                User.Identity?.Name ?? "Admin", token);
            await audit.AddAsync(new AuditLog
            {
                Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
                Username = User.Identity?.Name ?? "Admin", Role = "Admin", Action = "Add fee",
                EntityType = "FeeCharge", EntityId = charge.Id.ToString(),
                Details = $"{charge.Name}: {charge.Amount:N0} ₫, due {charge.DueDate:dd/MM/yyyy}, {charge.SemesterName}, {charge.TargetText}",
                Severity = "INFO", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
            }, token);
            TempData["Success"] = $"Fee \"{charge.Name}\" added for {(charge.TargetType == FeeCharge.TargetSection ? $"class {charge.TargetSectionCode.ToUpperInvariant()}" : "all students")}.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Record(string studentCode, string semesterName, decimal amount,
        DateTime paidAt, string method, string? note, CancellationToken token)
    {
        try
        {
            var payment = await tuition.Record(studentCode, semesterName, amount, paidAt, method, note,
                User.Identity?.Name ?? "Admin", token);
            await Log("Record tuition", payment.Id, $"{studentCode}, {semesterName}: +{amount:N0} ₫ ({method})", "INFO", token);
            TempData["Success"] = "Tuition payment recorded.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not record the payment."; }
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, decimal amount, DateTime paidAt, string method,
        string? note, string reason, CancellationToken token)
    {
        var studentCode = (await tuition.GetPayment(id, token))?.StudentCode;
        if (studentCode is null) return NotFound();
        try
        {
            var (before, after) = await tuition.Edit(id, amount, paidAt, method, note, reason, token);
            await Log("Edit tuition payment", id,
                $"{before.StudentCode}, {before.SemesterName}: {before.Amount:N0} ₫ / {before.PaidAt:dd/MM/yyyy HH:mm} / {before.Method} -> {after.Amount:N0} ₫ / {after.PaidAt:dd/MM/yyyy HH:mm} / {after.Method}; reason: {reason.Trim()}", "HIGH", token);
            TempData["Success"] = "Payment edited.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not edit the payment."; }
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string reason, CancellationToken token)
    {
        var studentCode = (await tuition.GetPayment(id, token))?.StudentCode;
        if (studentCode is null) return NotFound();
        try
        {
            var old = await tuition.Cancel(id, reason, token);
            await Log("Cancel tuition payment", id,
                $"{old.StudentCode}, {old.SemesterName}: {old.Amount:N0} ₫ / {old.PaidAt:dd/MM/yyyy HH:mm} / {old.Method}; reason: {reason.Trim()}", "HIGH", token);
            TempData["Success"] = "Payment record cancelled.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not cancel the record."; }
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    public async Task<IActionResult> ExportDebtors(CancellationToken token)
    {
        static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
        var csv = new StringBuilder("Student ID,Full Name,Semester,Credits,Amount Due,Paid,Outstanding\r\n");
        foreach (var student in await tuition.GetDebtors(token))
        foreach (var semester in student.Semesters.Where(x => x.Balance > 0))
            csv.AppendLine(string.Join(',', Csv(student.Student.StudentCode), Csv(student.Student.FullName),
                Csv(semester.SemesterName), semester.Credits,
                semester.Due.ToString(CultureInfo.InvariantCulture), semester.Paid.ToString(CultureInfo.InvariantCulture),
                semester.Balance.ToString(CultureInfo.InvariantCulture)));
        await Log("Export the outstanding tuition list", 0, "Export students with balances to CSV", "INFO", token);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", "sinh-vien-con-no-hoc-phi.csv");
    }

    private Task Log(string action, int id, string details, string severity, CancellationToken token) => audit.AddAsync(new AuditLog
    {
        Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
        Username = User.Identity?.Name ?? "Admin", Role = "Admin", Action = action,
        EntityType = "Payment", EntityId = id.ToString(), Details = details, Severity = severity,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
    }, token);

    private static string Normalize(string value)
    {
        var decomposed = value.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .Normalize(NormalizationForm.FormC);
    }
}
