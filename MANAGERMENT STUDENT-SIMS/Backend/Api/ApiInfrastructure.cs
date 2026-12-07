using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.IdentityModel.Tokens;

namespace MANAGERMENT_STUDENT_SIMS.Api;

/// <summary>
/// REST API that runs next to the MVC web app (same services, same CSV data, same Permission Matrix).
/// Conventions every endpoint follows, so new endpoints can be added later without changing existing ones:
///  - Routes live under /api/v1/... ; a future breaking change goes to /api/v2 instead of editing v1.
///  - Callers sign in either with a JWT (POST /api/v1/auth/login, then "Authorization: Bearer ...")
///    or with the web cookie. Cookie callers must send the antiforgery token on writes (CSRF protection).
///  - Success returns the resource (or { message }); failures return RFC 7807 ProblemDetails with a status code.
///  - Models never leave the API directly: responses use DTO records (no password hashes, no internal paths).
/// </summary>
public static class ApiAuth
{
    /// <summary>Accepts either the web cookie or a JWT bearer token.</summary>
    public const string Schemes = CookieAuthenticationDefaults.AuthenticationScheme + "," + JwtBearerDefaults.AuthenticationScheme;
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "SIMS";
    public string Audience { get; set; } = "SIMS.Api";
    /// <summary>Signing key (≥ 32 characters). Keep it out of source control: user-secrets "Jwt:Key".</summary>
    public string Key { get; set; } = string.Empty;
    public int ExpiresMinutes { get; set; } = 60;
}

/// <summary>Issues JWTs carrying exactly the claims the web cookie carries, so services and filters work unchanged.</summary>
public sealed class JwtTokenService(JwtOptions options)
{
    public static SymmetricSecurityKey SigningKey(JwtOptions options) => new(Encoding.UTF8.GetBytes(options.Key));

    public (string Token, DateTime ExpiresAtUtc) Issue(User user)
    {
        var expires = DateTime.UtcNow.AddMinutes(options.ExpiresMinutes);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role),
            new("username", user.Username),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        if (!string.IsNullOrWhiteSpace(user.RelatedEntityId)) claims.Add(new("related_entity_id", user.RelatedEntityId));
        var token = new JwtSecurityToken(options.Issuer, options.Audience, claims, DateTime.UtcNow, expires,
            new SigningCredentials(SigningKey(options), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    /// <summary>
    /// Reads "Jwt" settings. Without a configured key a random one is generated for this run only
    /// (tokens then stop working after a restart) and a warning tells the developer to set user-secrets.
    /// </summary>
    public static JwtOptions Load(IConfiguration configuration, out bool generatedKey)
    {
        var options = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        generatedKey = string.IsNullOrWhiteSpace(options.Key) || options.Key.Length < 32;
        if (generatedKey) options.Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        return options;
    }
}

/// <summary>
/// CSRF protection for cookie-authenticated API writes. JWT callers are not affected (a browser never attaches the
/// bearer header on its own). Cookie callers send the token in the "RequestVerificationToken" header
/// (GET /api/v1/auth/antiforgery returns it).
/// </summary>
public sealed class ApiAntiforgeryAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)) return;
        if (request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return;
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any()) return;
        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        if (!await antiforgery.IsRequestValidAsync(context.HttpContext))
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest, Title = "Missing or invalid antiforgery token",
                Detail = "Cookie-authenticated writes need the RequestVerificationToken header (GET /api/v1/auth/antiforgery). Or use a Bearer token."
            }) { StatusCode = StatusCodes.Status400BadRequest };
    }
}

/// <summary>Base class for every API controller: routing conventions, auth schemes, JSON, shared helpers.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = ApiAuth.Schemes)]
[ApiAntiforgery]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected string? RelatedCode => User.FindFirstValue("related_entity_id");
    protected string Username => User.FindFirstValue("username") ?? User.Identity?.Name ?? "unknown";
    protected string RoleName => User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
    protected bool IsAdmin => User.IsInRole("Admin");

    /// <summary>Maps a service RuleResult to 200 { message } or 400 ProblemDetails.</summary>
    protected IActionResult FromRule(RuleResult result) => result.IsSuccess
        ? Ok(new MessageDto(result.Message))
        : Problem(statusCode: StatusCodes.Status400BadRequest, title: "Request rejected", detail: result.Message);

    protected IActionResult Rejected(string detail, int status = StatusCodes.Status400BadRequest) =>
        Problem(statusCode: status, title: status == StatusCodes.Status409Conflict ? "Conflict" : "Request rejected", detail: detail);

    /// <summary>Same audit trail as the web pages; Source "API" makes API actions easy to tell apart.</summary>
    protected Task AuditAsync(IAuditLogService audit, string action, string entityType, string entityId, string details,
        CancellationToken token, string severity = "INFO") => audit.AddAsync(new AuditLog
    {
        Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now, Username = Username, Role = RoleName,
        Action = action, EntityType = entityType, EntityId = entityId, Details = $"[API] {details}", Severity = severity,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty
    }, token);
}

public sealed record MessageDto(string Message);
