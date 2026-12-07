using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student"), Authorize(Roles = "Student")]
public sealed class MaterialsController(
    IEnrollmentContext enrollments, ClassSectionContextCsv sections,
    ICourseMaterialContext materials, CourseMaterialService materialService,
    IAssignmentContext assignments, ISubmissionContext submissions, AssignmentService assignmentService,
    IAuditLogService audit) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sectionCode, string? tab, CancellationToken token)
    {
        var mine = await RegisteredSections(token);
        var selected = string.IsNullOrWhiteSpace(sectionCode) ? mine.FirstOrDefault()
            : mine.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(sectionCode) && selected is null) return NotFound();
        ViewBag.Classes = mine;
        ViewBag.Selected = selected;
        ViewBag.Tab = tab == "assignments" ? "assignments" : "materials";
        if (tab == "assignments")
        {
            var studentCode = User.FindFirstValue("related_entity_id");
            ViewBag.Assignments = selected is null ? new List<Assignment>() : (await assignments.GetAll(token))
                .Where(x => x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.DueAt).ToList();
            ViewBag.Submissions = string.IsNullOrWhiteSpace(studentCode) ? new List<Submission>() : (await submissions.GetAll(token))
                .Where(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        IReadOnlyList<CourseMaterial> rows = selected is null ? [] : (await materials.GetAll(token))
            .Where(x => x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.WeekNo).ThenByDescending(x => x.UploadedAt).ToList();
        return View(rows);
    }

    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken token)
    {
        var item = await materials.GetById(id, token);
        if (item is null || !(await RegisteredSections(token)).Any(x => x.SectionCode.Equals(item.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return NotFound();
        try
        {
            var download = await materialService.OpenDownload(id, token);
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(download.Stream, download.ContentType, download.FileName);
        }
        catch (FileNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException) { return NotFound(); }
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(AssignmentService.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AssignmentService.MaxFileBytes)]
    public async Task<IActionResult> Submit(int assignmentId, IFormFile? file, string? note, CancellationToken token)
    {
        var item = await assignments.GetById(assignmentId, token);
        if (item is null || !(await RegisteredSections(token)).Any(x => x.SectionCode.Equals(item.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return NotFound();
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return Forbid();
        try
        {
            if (file is null) throw new InvalidOperationException("Please choose a file to submit.");
            var entry = await assignmentService.Submit(assignmentId, studentCode, file, note, token);
            await audit.AddAsync(new AuditLog
            {
                Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
                Username = User.FindFirstValue("username") ?? studentCode, Role = "Student",
                Action = "Submit assignment", EntityType = "Submission", EntityId = entry.Id.ToString(),
                Details = $"Student {studentCode}, class {item.SectionCode}, assignments {assignmentId}, {(entry.IsLate ? "late submission" : "on time")}",
                Severity = entry.IsLate ? "WARNING" : "INFO", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
            }, token);
            TempData["Success"] = entry.IsLate ? "Submitted late." : "Submitted.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not save the submission."; }
        return RedirectToAction(nameof(Index), new { sectionCode = item.SectionCode, tab = "assignments" });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadAssignmentAttachment(int id, CancellationToken token)
    {
        var item = await assignments.GetById(id, token);
        if (item is null || !(await RegisteredSections(token)).Any(x => x.SectionCode.Equals(item.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return NotFound();
        try { var file = await assignmentService.OpenAttachment(id, token); Response.Headers.XContentTypeOptions = "nosniff"; return File(file.Stream, file.ContentType, file.Name); }
        catch (FileNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException) { return NotFound(); }
    }

    [HttpGet]
    public async Task<IActionResult> DownloadSubmission(int id, CancellationToken token)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        var entry = await submissions.GetById(id, token);
        var item = entry is null ? null : await assignments.GetById(entry.AssignmentId, token);
        if (item is null || !entry!.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase))
            return NotFound();
        try { var file = await assignmentService.OpenSubmission(id, token); Response.Headers.XContentTypeOptions = "nosniff"; return File(file.Stream, file.ContentType, file.Name); }
        catch (FileNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException) { return NotFound(); }
    }

    private async Task<IReadOnlyList<ClassSection>> RegisteredSections(CancellationToken token)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return [];
        var codes = (await enrollments.GetByStudent(studentCode, token))
            .Where(x => x.Status == EnrollmentStatus.Registered).Select(x => x.SectionCode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (await sections.GetAllAsync(token)).Where(x => codes.Contains(x.SectionCode))
            .OrderBy(x => x.SectionCode).ToList();
    }
}
