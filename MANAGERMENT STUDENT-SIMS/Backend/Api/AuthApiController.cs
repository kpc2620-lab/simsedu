using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Api;

public sealed record LoginRequest(string Username, string Password);
public sealed record UserDto(int Id, string Username, string FullName, string Role, string RelatedCode);
public sealed record LoginResponse(string Token, string TokenType, DateTime ExpiresAtUtc, UserDto User);
public sealed record AntiforgeryDto(string HeaderName, string Token);
public sealed record NotificationDto(string Id, string Type, string Title, string Message, string LinkUrl, DateTime CreatedAt, bool IsRead);
public sealed record SemesterDto(string Name, DateOnly? StartDate, DateOnly? EndDate, string Phase, int SectionCount);

/// <summary>Sign-in for API clients and information about the signed-in user.</summary>
[Route("api/v1/auth")]
public sealed class AuthApiController(IAccountAuthenticationService authentication, JwtTokenService tokens, IAuditLogService audit) : ApiControllerBase
{
    /// <summary>Signs in with the same username/password as the web and returns a JWT (send it as "Authorization: Bearer ...").</summary>
    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken token)
    {
        var user = await authentication.ValidateCredentialsAsync(request.Username ?? string.Empty, request.Password ?? string.Empty, token);
        if (user is null)
        {
            await audit.AddAsync(new Models.AuditLog
            {
                Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now, Username = request.Username?.Trim() ?? string.Empty, Role = "Unknown",
                Action = "LoginFailed", EntityType = "User", EntityId = request.Username?.Trim() ?? string.Empty, Details = "[API] Sign-in failed",
                Severity = "WARNING", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty
            }, token);
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed", detail: "Incorrect username or password.");
        }
        var (jwt, expires) = tokens.Issue(user);
        await audit.AddAsync(new Models.AuditLog
        {
            Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now, Username = user.Username, Role = user.Role,
            Action = "LoginSuccess", EntityType = "User", EntityId = user.Id.ToString(), Details = "[API] Signed in (token issued)",
            Severity = "INFO", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty
        }, token);
        return Ok(new LoginResponse(jwt, "Bearer", expires, new UserDto(user.Id, user.Username, user.FullName, user.Role, user.RelatedEntityId)));
    }

    /// <summary>The signed-in user (from the token or the web cookie).</summary>
    [HttpGet("me")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public IActionResult Me() => Ok(new UserDto(
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0,
        Username, User.FindFirstValue(ClaimTypes.Name) ?? string.Empty, RoleName, RelatedCode ?? string.Empty));

    /// <summary>For browser (cookie) callers only: the token to send in the RequestVerificationToken header on writes.</summary>
    [HttpGet("antiforgery")]
    [ProducesResponseType<AntiforgeryDto>(StatusCodes.Status200OK)]
    public IActionResult Antiforgery([FromServices] IAntiforgery antiforgery)
    {
        var set = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new AntiforgeryDto(set.HeaderName ?? "RequestVerificationToken", set.RequestToken ?? string.Empty));
    }
}

/// <summary>Data every signed-in role can read: own notifications and the semester list.</summary>
[Route("api/v1")]
public sealed class CommonApiController(INotificationContext notifications, SemesterService semesters) : ApiControllerBase
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    /// <summary>The signed-in user's notifications, newest first.</summary>
    [HttpGet("notifications")]
    public async Task<IEnumerable<NotificationDto>> Notifications(bool unreadOnly = false, CancellationToken token = default) =>
        (await notifications.GetByUser(UserId, token)).Where(x => !unreadOnly || !x.IsRead).OrderByDescending(x => x.CreatedAt)
            .Select(x => new NotificationDto(x.Id, x.Type, x.Title, x.Message, x.LinkUrl, x.CreatedAt, x.IsRead));

    [HttpPost("notifications/{id}/read")]
    public async Task<IActionResult> MarkRead(string id, CancellationToken token)
    {
        if (!(await notifications.GetByUser(UserId, token)).Any(x => x.Id == id)) return NotFound();
        await notifications.MarkRead(UserId, id, token);
        return Ok(new MessageDto("Notification marked as read."));
    }

    [HttpPost("notifications/read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken token)
    {
        await notifications.MarkAllRead(UserId, token);
        return Ok(new MessageDto("All notifications marked as read."));
    }

    /// <summary>Semesters (newest first) with their dates and phase; "current" is the one the web opens by default.</summary>
    [HttpGet("semesters")]
    public async Task<IActionResult> Semesters(CancellationToken token)
    {
        var all = await semesters.GetAllAsync(token);
        var current = (await semesters.GetCurrentAsync(token))?.Name;
        return Ok(new
        {
            current,
            items = all.Select(x => new SemesterDto(x.Name, x.Semester?.StartDate, x.Semester?.EndDate, x.PhaseText, x.SectionCount))
        });
    }
}
