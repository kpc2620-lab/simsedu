using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class HomeController(ReportService reports) : Controller
{
    public async Task<IActionResult> Index(CancellationToken token) =>
        View(await reports.GetDashboard(User.Identity?.Name ?? "Administrator", token));
}
