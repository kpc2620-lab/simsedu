using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class AuditLogsController(IAuditLogRepository auditLogs, IAuditLogService auditService) : Controller
{
    private const int PageSize = 12;

    [HttpGet]
    // "action" must come from the query string: unqualified, MVC fills it from the route value (always "Index"),
    // so the list matched no rows.
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to, string? actor, [FromQuery(Name = "action")] string? action,
        string? severity, string? search, int page = 1, CancellationToken token = default)
    {
        if (from > to) { TempData["Error"] = "The start date must be on or before the end date."; return RedirectToAction(nameof(Index)); }
        var query = new AuditQuery(from, to, actor?.Trim(), action?.Trim(), severity?.Trim(), search?.Trim());
        var total = 0; var high = 0; var failed = 0; var today = 0; var matched = 0;
        var actors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var log in auditLogs.StreamAsync(token))
        {
            total++;
            if (log.Severity.Equals("HIGH", StringComparison.OrdinalIgnoreCase)) high++;
            if (log.Action.Equals("LoginFailed", StringComparison.OrdinalIgnoreCase)) failed++;
            if (DateOnly.FromDateTime(log.Timestamp) == DateOnly.FromDateTime(DateTime.Now)) today++;
            if (!string.IsNullOrWhiteSpace(log.Username)) actors.Add(log.Username);
            if (!string.IsNullOrWhiteSpace(log.Action)) actions.Add(log.Action);
            if (Matches(log, query)) matched++;
        }
        var pageCount = Math.Max(1, (int)Math.Ceiling(matched / (double)PageSize));
        page = Math.Clamp(page, 1, pageCount);
        var needed = page * PageSize;
        var newest = new PriorityQueue<AuditLog, (DateTime Timestamp, string Id)>();
        await foreach (var log in auditLogs.StreamAsync(token))
        {
            if (!Matches(log, query)) continue;
            var priority = (log.Timestamp, log.Id);
            if (newest.Count < needed) newest.Enqueue(log, priority);
            else if (Comparer<(DateTime Timestamp, string Id)>.Default.Compare(priority, (newest.Peek().Timestamp, newest.Peek().Id)) > 0)
            { newest.Dequeue(); newest.Enqueue(log, priority); }
        }
        var rows = newest.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.Timestamp)
            .ThenByDescending(x => x.Id).Skip((page - 1) * PageSize).Take(PageSize).ToList();
        return View(new AuditLogViewModel(total, high, failed, today, matched, rows, query, page, pageCount,
            actors.Order(StringComparer.OrdinalIgnoreCase).ToList(), actions.Order(StringComparer.OrdinalIgnoreCase).ToList()));
    }

    [HttpGet]
    public async Task<IActionResult> Export(DateOnly? from, DateOnly? to, string? actor, [FromQuery(Name = "action")] string? action,
        string? severity, string? search, CancellationToken token)
    {
        if (from > to) return BadRequest("The start date must be on or before the end date.");
        var query = new AuditQuery(from, to, actor?.Trim(), action?.Trim(), severity?.Trim(), search?.Trim());
        var exportId = Guid.NewGuid().ToString("N");
        await auditService.AddAsync(new AuditLog
        {
            Id = exportId, Timestamp = DateTime.Now, Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin",
            Role = "Admin", Action = "Export", EntityType = "AuditLog", Severity = "INFO",
            Details = $"Export system log; from {from:yyyy-MM-dd} to {to:yyyy-MM-dd}; users={actor}; actions={action}; level={severity}; search={search}",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
        }, token);
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=nhat-ky-he-thong-{DateTime.Now:yyyyMMdd-HHmm}.csv";
        await using var writer = new StreamWriter(Response.Body, new UTF8Encoding(true), leaveOpen: true);
        await writer.WriteLineAsync("Time,Actor,Role,Action,Entity,Entity ID,Severity,Details,IP Address");
        await foreach (var log in auditLogs.StreamAsync(token))
        {
            if (log.Id == exportId || !Matches(log, query)) continue;
            await writer.WriteLineAsync(string.Join(',', new[] { Csv(log.Timestamp.ToString("dd/MM/yyyy HH:mm:ss")),
                Csv(log.Username), Csv(log.Role), Csv(ActionLabel(log.Action)), Csv(log.EntityType), Csv(log.EntityId),
                Csv(log.Severity), Csv(log.Details), Csv(log.IpAddress) }));
        }
        await writer.FlushAsync(token);
        return new EmptyResult();
    }

    private static bool Matches(AuditLog log, AuditQuery query) =>
        (!query.From.HasValue || DateOnly.FromDateTime(log.Timestamp) >= query.From.Value) &&
        (!query.To.HasValue || DateOnly.FromDateTime(log.Timestamp) <= query.To.Value) &&
        (string.IsNullOrWhiteSpace(query.Actor) || log.Username.Equals(query.Actor, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(query.Action) || log.Action.Equals(query.Action, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(query.Severity) || log.Severity.Equals(query.Severity, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(query.Search) || new[] { log.Username, log.Action, ActionLabel(log.Action), log.EntityType,
            log.EntityId, log.Details, log.IpAddress }.Any(x => x.Contains(query.Search, StringComparison.OrdinalIgnoreCase)));

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

    public static string ActionLabel(string action) => action switch
    {
        "LoginSuccess" => "Signed in successfully", "LoginFailed" => "Sign-in failed",
        "Create" => "Create", "Update" => "Update", "Delete" => "Delete", "Export" => "Export",
        "FinalizeAttendance" => "Finalize attendance", "Cancel" => "Cancel", "UpdateCapacity" => "Update capacity",
        "AssignFaculty" => "Assign lecturer", "ChangeRole" => "Change role",
        "UpdatePermissions" => "Update permissions", "RegisterCourse" => "Course Registration",
        "UpdateCpa" => "Update GPA", "Assign" => "Assign students", "LockGrades" => "Lock grades",
        "CreateSection" => "Create class section", "CancelCourseRegistration" => "Cancel course registration",
        "UpdateRegistrationPeriod" => "Update registration period", "Seed" => "Initialize sample data",
        _ => action
    };

    public sealed record AuditQuery(DateOnly? From, DateOnly? To, string? Actor, string? Action, string? Severity, string? Search);
    public sealed record AuditLogViewModel(int Total, int High, int FailedLogins, int Today, int Matched,
        IReadOnlyList<AuditLog> Rows, AuditQuery Query, int Page, int PageCount,
        IReadOnlyList<string> Actors, IReadOnlyList<string> Actions);
}
