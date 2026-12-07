using System.Globalization;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class ResultsController(StudentService students, GradeService grades, IAuditLogService audit) : Controller
{
    public async Task<IActionResult> Index(string? search, string? studentCode, CancellationToken token)
    {
        var matches = string.IsNullOrWhiteSpace(search) ? [] : (await students.GetAll(token))
            .Where(x => Normalize(x.StudentCode).Contains(Normalize(search)) ||
                Normalize(x.FullName).Contains(Normalize(search)))
            .OrderBy(x => x.StudentCode).Take(20).ToList();
        StudentResultsViewModel? result = null;
        if (!string.IsNullOrWhiteSpace(studentCode))
        {
            result = await grades.GetStudentResults(studentCode, token);
            if (result is null) return NotFound();
            await Record("Grade Lookup", studentCode, token);
        }
        ViewBag.Search = search ?? "";
        ViewBag.Matches = matches;
        return View(result);
    }

    public async Task<IActionResult> Export(string studentCode, CancellationToken token)
    {
        var result = await grades.GetStudentResults(studentCode, token);
        if (result is null) return NotFound();
        await Record("Export grade sheet", studentCode, token);
        return File(ResultsCsv.Create(result), "text/csv; charset=utf-8", $"bang-diem-{studentCode}.csv");
    }

    public async Task<IActionResult> Transcript(string? search, string? studentCode, CancellationToken token)
    {
        await PrepareSearch(search, token);
        if (string.IsNullOrWhiteSpace(studentCode)) return View();
        var result = await grades.GetLockedTranscript(studentCode, token);
        if (result is null) return NotFound();
        await Record("Full Transcript Lookup", studentCode, token);
        return View(result);
    }

    public async Task<IActionResult> ExportTranscript(string studentCode, CancellationToken token)
    {
        var result = await grades.GetLockedTranscript(studentCode, token);
        if (result is null) return NotFound();
        await Record("Export full transcript", studentCode, token);
        return File(ResultsCsv.Create(result), "text/csv; charset=utf-8", $"bang-diem-toan-khoa-{studentCode}.csv");
    }

    public async Task<IActionResult> Curriculum(string? search, string? studentCode, CancellationToken token)
    {
        await PrepareSearch(search, token);
        if (string.IsNullOrWhiteSpace(studentCode)) return View();
        var result = await grades.GetStudentResults(studentCode, token);
        if (result is null) return NotFound();
        ViewData["Curriculum"] = await grades.GetCurriculum(studentCode, token);
        await Record("Training Program Lookup", studentCode, token);
        return View(result);
    }

    private async Task PrepareSearch(string? search, CancellationToken token)
    {
        ViewBag.Search = search ?? "";
        ViewBag.Matches = string.IsNullOrWhiteSpace(search) ? new List<MANAGERMENT_STUDENT_SIMS.Models.Student>() : (await students.GetAll(token))
            .Where(x => Normalize(x.StudentCode).Contains(Normalize(search)) || Normalize(x.FullName).Contains(Normalize(search)))
            .OrderBy(x => x.StudentCode).Take(20).ToList();
    }

    private Task Record(string action, string code, CancellationToken token) => audit.AddAsync(new AuditLog
    {
        Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
        Username = User.Identity?.Name ?? "Admin", Role = "Admin", Action = action,
        EntityType = "Student", EntityId = code, Severity = "INFO",
        Details = $"{action}: {code}", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
    }, token);

    private static string Normalize(string value)
    {
        var decomposed = value.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .Normalize(NormalizationForm.FormC);
    }
}
