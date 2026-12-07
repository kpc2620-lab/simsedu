using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class MajorsController(MajorService majors, IAuditLogService auditLogs) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? major, CancellationToken token)
    {
        var overview = await majors.GetOverviewAsync(token);
        var selectedCode = major ?? overview.FirstOrDefault(x => x.Major is not null)?.Major!.Code;
        var detail = string.IsNullOrWhiteSpace(selectedCode) ? null : await majors.GetDetailAsync(selectedCode, token);
        return View(new MajorPageViewModel(overview, detail));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string code, string name, CancellationToken token)
    {
        var result = await majors.CreateMajorAsync(code, name, token);
        if (result.IsSuccess) await Audit("Add major", code?.Trim().ToUpperInvariant() ?? "", result.Message, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { major = result.IsSuccess ? code?.Trim().ToUpperInvariant() : null });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string originalCode, string code, string name, CancellationToken token)
    {
        var (result, details) = await majors.UpdateMajorAsync(originalCode, code, name, token);
        if (result.IsSuccess && details.Length > 0) await Audit("Edit major", code?.Trim().ToUpperInvariant() ?? "", details, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { major = result.IsSuccess ? code?.Trim().ToUpperInvariant() : originalCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string code, CancellationToken token)
    {
        var (result, details) = await majors.DeleteMajorAsync(code, token);
        if (result.IsSuccess) await Audit("Delete major", code, details, token, "HIGH");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveCourse(string majorCode, string courseCode, CancellationToken token)
    {
        var result = await majors.RemoveCourseAsync(majorCode, courseCode, token);
        if (result.IsSuccess) await Audit("Remove course from major", $"{majorCode}:{courseCode}", result.Message, token, "WARNING");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { major = majorCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddCourses(string majorCode, string[]? courseCodes, CancellationToken token)
    {
        var (result, _) = await majors.AddCoursesAsync(majorCode, courseCodes, token);
        if (result.IsSuccess) await Audit("Add courses to the major", majorCode, result.Message, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { major = majorCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPrerequisites(string majorCode, string courseCode, string[]? prerequisites, CancellationToken token)
    {
        var (result, before, after) = await majors.SetPrerequisitesAsync(majorCode, courseCode, prerequisites, token);
        if (result.IsSuccess && before != after)
            await Audit("Edit prerequisites by major", $"{majorCode}:{courseCode}",
                $"{courseCode}: {(before.Length == 0 ? "none" : before)} → {(after.Length == 0 ? "none" : after)}", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { major = majorCode });
    }

    private Task Audit(string action, string code, string details, CancellationToken token, string severity = "INFO") => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin",
        Action = action, EntityType = "Major", EntityId = code, Details = details, Severity = severity,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);

    public sealed record MajorPageViewModel(IReadOnlyList<MajorRow> Majors, MajorDetail? Selected);
}
