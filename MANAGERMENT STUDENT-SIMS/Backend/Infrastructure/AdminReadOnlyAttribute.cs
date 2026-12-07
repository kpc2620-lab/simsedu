using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MANAGERMENT_STUDENT_SIMS.Infrastructure;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminReadOnlyAttribute() : TypeFilterAttribute(typeof(AdminReadOnlyFilter));

public sealed class AdminReadOnlyFilter(IAuditLogService auditLogs) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!context.HttpContext.User.IsInRole("Admin") || HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            await next();
            return;
        }

        var route = context.RouteData.Values;
        var area = route["area"]?.ToString() ?? string.Empty;
        var controller = route["controller"]?.ToString() ?? string.Empty;
        var action = route["action"]?.ToString() ?? string.Empty;
        await auditLogs.AddAsync(new AuditLog
        {
            Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
            Timestamp = DateTime.Now,
            Username = context.HttpContext.User.FindFirstValue("username")
                ?? context.HttpContext.User.Identity?.Name ?? "admin",
            Role = "Admin",
            Action = "Write denied - view only",
            EntityType = $"{area}/{controller}",
            EntityId = action,
            Details = $"Reject {request.Method} {request.Path}; Admin has view-only access in Area {area}.",
            IpAddress = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
        }, context.HttpContext.RequestAborted);
        context.Result = new ForbidResult();
    }
}
