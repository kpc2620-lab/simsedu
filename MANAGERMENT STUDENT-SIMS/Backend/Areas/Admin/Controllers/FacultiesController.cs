using System.Globalization;
using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class FacultiesController(FacultyService faculties, ClassSectionContextCsv sections,
    MajorService majors, IAuditLogService auditLogs, UserService users) : Controller
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPassword(string facultyCode, string? newPassword, string? confirmPassword, CancellationToken token)
    {
        if (newPassword != confirmPassword) { TempData["Error"] = "The confirmation password does not match."; return RedirectToAction(nameof(Index)); }
        var (result, user) = await users.SetPasswordForProfile("Teacher", facultyCode, newPassword, token);
        // The password itself is never written to the audit log.
        if (result.IsSuccess) await Audit("Set lecturer password", facultyCode, $"Admin set a new password for account {user!.Username}", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private const int PageSize = 10;
    private static readonly string[] StandardDegrees = ["Bachelor", "Engineer", "Master", "PhD", "Associate Professor", "Professor"];

    // Departments come from Major Management, plus any department already on a faculty record.
    private async Task<IReadOnlyList<string>> DepartmentOptions(IReadOnlyList<Faculty> all, CancellationToken token) =>
        (await majors.GetMajorsAsync(token)).Select(x => x.Name.Trim())
            .Concat(all.Select(x => x.DepartmentName.Trim()))
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();

    // A fixed list of academic degrees, plus any degree already on a faculty record.
    private static IReadOnlyList<string> DegreeOptions(IReadOnlyList<Faculty> all) =>
        StandardDegrees.Concat(all.Select(x => x.AcademicDegree.Trim()).Where(x => x.Length > 0))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? department, string? degree, int page = 1,
        CancellationToken token = default)
    {
        var all = await faculties.GetAll(token);
        var classes = await sections.GetAllAsync(token);
        var filtered = Filter(all, search, department, degree).OrderBy(x => x.FacultyCode).ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return View(new FacultyListViewModel
        {
            Faculties = filtered.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
            Departments = await DepartmentOptions(all, token),
            Degrees = DegreeOptions(all),
            ClassesByFaculty = all.ToDictionary(x => x.FacultyCode,
                x => (IReadOnlyList<ClassSection>)classes.Where(c => c.Status == SectionStatus.Open &&
                    c.FacultyCode.Equals(x.FacultyCode, StringComparison.OrdinalIgnoreCase)).ToList(), StringComparer.OrdinalIgnoreCase),
            NextCode = await faculties.NextCode(token), Search = search ?? "", Department = department ?? "", Degree = degree ?? "",
            Page = page, TotalPages = totalPages, TotalItems = filtered.Count
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FacultyFormViewModel model, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(model.Username)) model.Username = model.FacultyCode;
        await ValidateOptions(model, token);
        if ((model.InitialPassword ?? "").Length < 8) ModelState.AddModelError(nameof(model.InitialPassword), "The password must be at least 8 characters.");
        if (!ModelState.IsValid) return FormError();
        var faculty = ToFaculty(model);
        try { await faculties.Create(faculty, model.Username!, model.InitialPassword!, token); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }
        await Audit("Add lecturer", faculty.FacultyCode, $"Create profile {faculty.FullName} and account {model.Username}", token);
        TempData["Success"] = "Lecturer and account added.";
        TempData["CreatedUsername"] = model.Username;
        TempData["CreatedPassword"] = model.InitialPassword;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FacultyFormViewModel model, CancellationToken token)
    {
        if (await faculties.GetByCode(model.FacultyCode, token) is null) return NotFound();
        await ValidateOptions(model, token);
        if (!ModelState.IsValid) return FormError();
        try { await faculties.Update(ToFaculty(model), token); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }
        await Audit("Edit lecturer", model.FacultyCode, $"Update profile {model.FullName}", token);
        TempData["Success"] = "Lecturer updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable(string facultyCode, CancellationToken token)
    {
        var result = await faculties.Disable(facultyCode, token);
        if (result.IsSuccess)
        {
            await Audit("Disable lecturer", facultyCode, "Disable the profile and linked account", token);
            TempData["Success"] = result.Message;
        }
        else TempData["Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { selected = facultyCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string facultyCode, CancellationToken token)
    {
        var faculty = await faculties.GetByCode(facultyCode, token);
        var result = await faculties.Delete(facultyCode, token);
        if (result.IsSuccess)
        {
            await Audit("Delete lecturer", facultyCode, $"Delete profile {faculty?.FullName} and the linked account", token);
            TempData["Success"] = result.Message;
        }
        else TempData["Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Export(string? search, string? department, string? degree, CancellationToken token)
    {
        var rows = Filter(await faculties.GetAll(token), search, department, degree).OrderBy(x => x.FacultyCode);
        var classSections = await sections.GetAllAsync(token);
        var csv = new StringBuilder("Lecturer ID,Full Name,Degree,Department,Email,Phone,Classes,Status\r\n");
        foreach (var row in rows) csv.AppendLine(string.Join(',', new[] { row.FacultyCode, row.FullName, row.AcademicDegree,
            row.DepartmentName, row.Email, row.Phone,
            classSections.Count(x => x.FacultyCode.Equals(row.FacultyCode, StringComparison.OrdinalIgnoreCase) && x.Status == SectionStatus.Open).ToString(),
            row.Status == AccountStatus.Active ? "Active" : "Disable" }.Select(Escape)));
        await Audit("Export lecturers", "", "Export the filtered lecturer list to CSV", token);
        return File(CsvExport.Utf8WithBom(csv.ToString()),
            "text/csv; charset=utf-8", "danh-sach-giang-vien.csv");
    }

    private async Task ValidateOptions(FacultyFormViewModel model, CancellationToken token)
    {
        var all = await faculties.GetAll(token);
        var departments = await DepartmentOptions(all, token);
        if (departments.Count == 0)
            ModelState.AddModelError(nameof(model.DepartmentName), "No majors yet. Create one in Major Management first.");
        else if (!departments.Contains(model.DepartmentName?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(model.DepartmentName), "The department is not in the major list.");
        if (!DegreeOptions(all).Contains(model.AcademicDegree?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(model.AcademicDegree), "The academic degree is not in the list.");
    }
    private IActionResult FormError()
    {
        TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
        return RedirectToAction(nameof(Index));
    }
    private static Faculty ToFaculty(FacultyFormViewModel model) => new()
    {
        FacultyCode = model.FacultyCode.Trim().ToUpperInvariant(), FullName = model.FullName.Trim(),
        AcademicDegree = model.AcademicDegree.Trim(), DepartmentName = model.DepartmentName.Trim(),
        Email = model.Email.Trim().ToLowerInvariant(), Phone = model.Phone?.Trim() ?? ""
    };
    private static IEnumerable<Faculty> Filter(IEnumerable<Faculty> source, string? search, string? department, string? degree)
    {
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Normalize(search);
            source = source.Where(x => Normalize(x.FacultyCode).Contains(term) || Normalize(x.FullName).Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(department)) source = source.Where(x => x.DepartmentName.Equals(department, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(degree)) source = source.Where(x => x.AcademicDegree.Equals(degree, StringComparison.OrdinalIgnoreCase));
        return source;
    }
    private static string Normalize(string value) => new string(value.Normalize(NormalizationForm.FormD)
        .Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).ToArray())
        .Replace('đ', 'd').Replace('Đ', 'D').ToUpperInvariant();
    private static string Escape(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
    private Task Audit(string action, string code, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin",
        Action = action, EntityType = "Faculty", EntityId = code, Details = details, Severity = "INFO",
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);
}
