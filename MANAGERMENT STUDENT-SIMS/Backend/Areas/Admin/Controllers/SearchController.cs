using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

/// <summary>Kết quả của ô search nhanh trên header (chỉ Admin). Chỉ đọc dữ liệu.</summary>
[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class SearchController(GlobalSearchService search) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? q, CancellationToken token)
    {
        var result = await search.SearchAsync(q, User, token);
        // Gõ đúng tên một chức năng (vd. "danh sách giảng viên") mà không trùng dữ liệu nào → mở thẳng trang đó.
        if (result.Pages.Count == 1 && result.DataCount == 0)
        {
            var page = result.Pages[0];
            return RedirectToAction(page.Action, page.Controller, new { area = page.Area });
        }
        ViewData["Title"] = "Search results";
        return View(result);
    }
}
