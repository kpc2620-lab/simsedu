using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin"), RequirePermission("Ma trận Phân quyền", "Xem")]
public sealed class PermissionsController(PermissionService permissions, IAuditLogService audit, IAuditLogRepository logs) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? role, CancellationToken token)
    {
        var roles = await permissions.GetRoles(token);
        role = roles.FirstOrDefault(x => x.Name.Equals(role, StringComparison.OrdinalIgnoreCase))?.Name ?? "Admin";
        var granted = (await permissions.GetPermissions(token)).Where(x => x.RoleName == role)
            .Select(x => $"{x.Module}|{x.Action}").ToHashSet(StringComparer.Ordinal);
        var history = (await logs.GetAllAsync(token)).Where(x => x.EntityType == "Permission")
            .OrderByDescending(x => x.Timestamp).Take(8).ToList();
        return View(new PermissionMatrixViewModel(roles, role, granted, history));
    }

    [HttpPost, ValidateAntiForgeryToken, RequirePermission("Ma trận Phân quyền", "Sửa")]
    public async Task<IActionResult> Save(string role, string[] selected, CancellationToken token)
    {
        var next = new List<Permission>();
        foreach (var value in selected.Distinct(StringComparer.Ordinal))
        {
            var parts = value.Split('|');
            if (parts.Length != 2) return BadRequest("Invalid permission.");
            next.Add(new Permission { RoleName = role, Module = parts[0], Action = parts[1] });
        }
        try
        {
            var changes = await permissions.Save(role, next, token);
            if (changes.Count > 0)
            {
                await audit.AddAsync(new AuditLog
                {
                    Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
                    Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin",
                    Action = "UpdatePermissions", EntityType = "Permission", EntityId = role,
                    Details = string.Join("; ", changes), Severity = "HIGH",
                    IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
                }, token);
            }
            TempData["Success"] = changes.Count == 0 ? "No changes." : $"Saved {changes.Count} permission changes.";
        }
        catch (InvalidOperationException exception) { TempData["Error"] = exception.Message; }
        return RedirectToAction(nameof(Index), new { role });
    }

    public sealed record PermissionMatrixViewModel(IReadOnlyList<Role> Roles, string SelectedRole,
        IReadOnlySet<string> Granted, IReadOnlyList<AuditLog> History);
}
