using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Controllers;

[Authorize]
public sealed class NotificationsController(INotificationContext notifications) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken token)
        => View(await notifications.GetByUser(UserId, token));

    [HttpGet]
    public async Task<IActionResult> Latest(CancellationToken token)
    {
        var rows = await notifications.GetByUser(UserId, token);
        return Json(new
        {
            unread = rows.Count(x => !x.IsRead),
            items = rows.Take(5).Select(x => new { x.Id, x.Title, x.Message, x.LinkUrl, x.IsRead, createdAt = x.CreatedAt.ToString("dd/MM/yyyy HH:mm") })
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(string id, CancellationToken token)
    {
        var item = (await notifications.GetByUser(UserId, token)).FirstOrDefault(x => x.Id == id);
        if (item is null) return NotFound();
        await notifications.MarkRead(UserId, id, token);
        return Url.IsLocalUrl(item.LinkUrl) ? LocalRedirect(item.LinkUrl) : RedirectToAction(nameof(Index))!;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(CancellationToken token)
    {
        await notifications.MarkAllRead(UserId, token);
        return RedirectToAction(nameof(Index))!;
    }
}
