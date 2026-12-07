using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class SemestersController(SemesterService semesters, IAuditLogService auditLogs) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken token)
    {
        var all = await semesters.GetAllAsync(token);
        var current = await semesters.GetCurrentAsync(token);
        return View(new SemesterListViewModel(all, current?.Id));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string semesterName, DateTime startDate, DateTime endDate, CancellationToken token)
    {
        if (startDate == default || endDate == default) { TempData["Error"] = "Enter both the start date and the end date."; return RedirectToAction(nameof(Index)); }
        var start = DateOnly.FromDateTime(startDate);
        var end = DateOnly.FromDateTime(endDate);
        var result = await semesters.CreateAsync(semesterName, start, end, token);
        if (result.IsSuccess)
            await Audit("Add semester", semesterName?.Trim() ?? "", $"Create semester {semesterName?.Trim()} ({start:dd/MM/yyyy} – {end:dd/MM/yyyy})", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, string semesterName, DateTime startDate, DateTime endDate, CancellationToken token)
    {
        if (startDate == default || endDate == default) { TempData["Error"] = "Enter both the start date and the end date."; return RedirectToAction(nameof(Index)); }
        var (result, before, after) = await semesters.UpdateAsync(id, semesterName, DateOnly.FromDateTime(startDate), DateOnly.FromDateTime(endDate), token);
        if (before is null) return NotFound();
        if (result.IsSuccess && after is not null && !ReferenceEquals(before, after))
            await Audit("Edit semester", after.Name,
                $"{before.Name} ({before.StartDate:dd/MM/yyyy} – {before.EndDate:dd/MM/yyyy}) → {after.Name} ({after.StartDate:dd/MM/yyyy} – {after.EndDate:dd/MM/yyyy})", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private Task Audit(string action, string code, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin",
        Action = action, EntityType = "Semester", EntityId = code, Details = details, Severity = "INFO",
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);

    public sealed record SemesterListViewModel(IReadOnlyList<SemesterInfo> Semesters, int? CurrentId);
}
