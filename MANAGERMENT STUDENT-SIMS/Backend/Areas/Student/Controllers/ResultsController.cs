using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student"), Authorize(Roles = "Student")]
// Permission Matrix: "Kết quả học tập & GPA → Xem" covers results, transcript and curriculum.
[RequirePermission("Kết quả học tập & GPA", "Xem")]
public sealed class ResultsController(GradeService grades) : Controller
{
    public async Task<IActionResult> Index(CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        var result = await grades.GetStudentResults(code, token);
        return result is null ? Forbid() : View(result);
    }

    // Student không được xuất CSV (chỉ Lecturer and Administrator). Các action Export/ExportTranscript
    // của khu vực Student đã remove; students vẫn xem and "Print / Save PDF" trên trang.
    public async Task<IActionResult> Transcript(CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        var result = await grades.GetLockedTranscript(code, token);
        return result is null ? Forbid() : View(result);
    }

    public async Task<IActionResult> Curriculum(CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        var result = await grades.GetStudentResults(code, token);
        if (result is null) return Forbid();
        ViewData["Curriculum"] = await grades.GetCurriculum(code, token);
        return View(result);
    }
}
