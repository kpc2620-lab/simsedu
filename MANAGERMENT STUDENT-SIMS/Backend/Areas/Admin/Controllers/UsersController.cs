using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[RequirePermission("Người dùng", "Xem")]
public sealed class UsersController(UserService users, IAuditLogService auditLogs) : Controller
{
    private const int DefaultPageSize = 10;

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(string? search, string? role, string? department, int page = 1, int pageSize = DefaultPageSize, CancellationToken cancellationToken = default)
    {
        var all = await users.GetUsers(cancellationToken);
        var list = ApplyFilters(all, search, role, department).OrderBy(x => x.FullName).ToList();
        pageSize = pageSize is 10 or 20 or 50 ? pageSize : DefaultPageSize;
        var totalPages = Math.Max(1, (int)Math.Ceiling(list.Count / (double)pageSize)); page = Math.Clamp(page, 1, totalPages);
        return View(new UserListViewModel { Users = list.Skip((page - 1) * pageSize).Take(pageSize).ToList(), Roles = ["Admin", "Teacher", "Student"], Departments = all.Select(x => x.DepartmentName).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(), Search = search?.Trim() ?? string.Empty, Role = role ?? string.Empty, Department = department ?? string.Empty, Page = page, PageSize = pageSize, TotalItems = list.Count, TotalPages = totalPages, TotalUsers = all.Count, ActiveUsers = all.Count(x => x.Status == AccountStatus.Active), LockedUsers = all.Count(x => x.Status == AccountStatus.Locked), AdminUsers = all.Count(x => x.Role == "Admin"), TeacherUsers = all.Count(x => x.Role == "Teacher"), StudentUsers = all.Count(x => x.Role == "Student"), CurrentUserId = CurrentUserId() });
    }

    [HttpGet]
    [RequirePermission("Người dùng", "Xuất file")]
    public async Task<IActionResult> Export(string? search, string? role, string? department, CancellationToken cancellationToken)
    {
        var list = ApplyFilters(await users.GetUsers(cancellationToken), search, role, department).OrderBy(x => x.FullName);
        var csv = new StringBuilder("Full Name,Username,Email,Role,Department,Status,Last Login\r\n");
        foreach (var user in list)
            csv.AppendJoin(',', new[] { user.FullName, user.Username, user.Email, RoleText(user.Role), user.DepartmentName, user.Status == AccountStatus.Active ? "Active" : "Locked", user.LastLogin?.ToString("yyyy-MM-dd HH:mm:ss") ?? "" }.Select(EscapeCsv)).Append("\r\n");
        await AuditAsync("Export", 0, "Export the filtered user list to CSV", cancellationToken);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", "danh-sach-nguoi-dung.csv");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Người dùng", "Thêm mới")]
    public async Task<IActionResult> Create(CreateUserViewModel model, CancellationToken cancellationToken)
    {
        var all = await users.GetUsers(cancellationToken);
        if (all.Any(x => x.Username.Equals(model.Username?.Trim(), StringComparison.OrdinalIgnoreCase))) ModelState.AddModelError(nameof(model.Username), "The username already exists.");
        if (all.Any(x => x.Email.Equals(model.Email?.Trim(), StringComparison.OrdinalIgnoreCase))) ModelState.AddModelError(nameof(model.Email), "The email already exists.");
        if (model.Role != "Admin") ModelState.AddModelError(nameof(model.Role), "This page only creates Admin accounts. Use the Lecturer List or Student List to create a profile with an account.");
        if (!ModelState.IsValid) return WithError();
        var user = CreateTypedUser(model.Role); user.Id = all.Count == 0 ? 1 : all.Max(x => x.Id) + 1; user.Username = model.Username.Trim(); user.FullName = model.FullName.Trim(); user.Email = model.Email.Trim().ToLowerInvariant(); user.Role = model.Role; user.DepartmentName = model.DepartmentName.Trim(); user.RelatedEntityId = model.RelatedEntityId?.Trim() ?? string.Empty; user.Status = AccountStatus.Active;
        await users.AddUser(user, model.Password, cancellationToken);
        await AuditAsync("Create", user.Id, $"Add user {user.Username} with role {RoleText(user.Role)}", cancellationToken);
        TempData["Success"] = "User added."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Người dùng", "Sửa")]
    public async Task<IActionResult> ChangeRole(int id, string role, string? relatedEntityId, CancellationToken cancellationToken)
    {
        var all = await users.GetUsers(cancellationToken); var target = all.FirstOrDefault(x => x.Id == id); if (target is null) return NotFound();
        if (!ValidRole(role)) { TempData["Error"] = "Invalid role."; return RedirectToAction(nameof(Index)); }
        if (id == CurrentUserId() && role != "Admin") { TempData["Error"] = "You cannot demote the Admin account you are signed in with."; return RedirectToAction(nameof(Index)); }
        var oldRole = target.Role;
        var result = await users.ChangeRole(id, role, relatedEntityId, cancellationToken);
        if (!result.IsSuccess) { TempData["Error"] = result.Message; return RedirectToAction(nameof(Index)); }
        await AuditAsync("ChangeRole", id, $"Change role {target.Username}: {RoleText(oldRole)} → {RoleText(role)}", cancellationToken);
        TempData["Success"] = "Role updated."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Người dùng", "Sửa")]
    public async Task<IActionResult> ToggleLock(int id, CancellationToken cancellationToken)
    {
        var all = await users.GetUsers(cancellationToken); var target = all.FirstOrDefault(x => x.Id == id); if (target is null) return NotFound();
        if (id == CurrentUserId()) { TempData["Error"] = "You cannot lock the account you are signed in with."; return RedirectToAction(nameof(Index)); }
        target.Status = target.Status == AccountStatus.Locked ? AccountStatus.Active : AccountStatus.Locked; await users.UpdateUser(target, cancellationToken);
        await AuditAsync(target.Status == AccountStatus.Locked ? "Lock" : "Unlock", id, $"{(target.Status == AccountStatus.Locked ? "Lock" : "Unlock")} account {target.Username}", cancellationToken);
        TempData["Success"] = target.Status == AccountStatus.Locked ? "Account locked." : "Account unlocked."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Người dùng", "Sửa")]
    public async Task<IActionResult> ResetPassword(int id, CancellationToken cancellationToken)
    {
        if (id == CurrentUserId()) return Forbid();
        var target = (await users.GetUsers(cancellationToken)).FirstOrDefault(x => x.Id == id);
        if (target is null) return NotFound();
        var temporaryPassword = await users.ResetPassword(id, cancellationToken);
        await AuditAsync("ResetPassword", id, $"Reset password for {target.Username}", cancellationToken, "HIGH");
        TempData["ResetUsername"] = target.Username;
        TempData["ResetPassword"] = temporaryPassword;
        return RedirectToAction(nameof(Index));
    }

    private int CurrentUserId() => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private static IEnumerable<User> ApplyFilters(IEnumerable<User> source, string? search, string? role, string? department)
    {
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); source = source.Where(x => x.Username.Contains(term, StringComparison.OrdinalIgnoreCase) || x.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) || x.Email.Contains(term, StringComparison.OrdinalIgnoreCase)); }
        if (!string.IsNullOrWhiteSpace(role)) source = source.Where(x => x.Role.Equals(role, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(department)) source = source.Where(x => x.DepartmentName.Equals(department, StringComparison.OrdinalIgnoreCase));
        return source;
    }
    private static string EscapeCsv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
    private static bool ValidRole(string role) => role is "Admin" or "Teacher" or "Student";
    private static string RoleText(string role) => role switch { "Admin" => "Administrator", "Teacher" => "Lecturer", _ => "Student" };
    private static User CreateTypedUser(string role) => role switch { "Admin" => new Models.Admin(), "Teacher" => new Faculty(), _ => new Models.Student() };
    private IActionResult WithError() { TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage)); return RedirectToAction(nameof(Index)); }
    private Task AuditAsync(string action, int entityId, string details, CancellationToken token, string severity = "INFO") => auditLogs.AddAsync(new AuditLog { Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now, Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin", Action = action, EntityType = "User", EntityId = entityId.ToString(), Details = details, Severity = severity, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown" }, token);
}
