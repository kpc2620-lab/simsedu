using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Teacher.Controllers;

[Area("Teacher"), Authorize(Roles = "Teacher")]
public sealed class MaterialsController(
    ClassSectionContextCsv sections, ICourseMaterialContext materials,
    CourseMaterialService materialService, IAssignmentContext assignments,
    ISubmissionContext submissions, IEnrollmentContext enrollments, IStudentContext students,
    AssignmentService assignmentService, IAuditLogService audit, AssignmentGradeSync gradeSync) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sectionCode, string? tab, CancellationToken token)
    {
        var owned = await OwnedSections(token);
        var selected = string.IsNullOrWhiteSpace(sectionCode) ? owned.FirstOrDefault()
            : owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(sectionCode) && selected is null) return NotFound();
        ViewBag.Classes = owned;
        ViewBag.Selected = selected;
        ViewBag.Tab = tab == "assignments" ? "assignments" : "materials";
        if (selected is not null && tab == "assignments")
        {
            ViewBag.Assignments = (await assignments.GetAll(token)).Where(x => x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase))
                // Same order as the Grade Entry columns (CC → TH → Midterm → Final), unlinked assignments last;
                // within one component, earliest due date first.
                .OrderBy(x => x.GradeComponent switch
                {
                    GradeComponent.Attendance => 0, GradeComponent.Practical => 1,
                    GradeComponent.Midterm => 2, GradeComponent.Final => 3, _ => 4
                }).ThenBy(x => x.DueAt).ThenBy(x => x.Id).ToList();
            ViewBag.Submissions = await submissions.GetAll(token);
            ViewBag.Enrollments = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered
                && x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
            ViewBag.Students = await students.GetAll(token);
            ViewBag.GradesLocked = await gradeSync.IsLocked(selected.SectionCode, token);
        }
        IReadOnlyList<CourseMaterial> rows = selected is null ? [] : (await materials.GetAll(token))
            .Where(x => x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.WeekNo).ThenByDescending(x => x.UploadedAt).ToList();
        return View(rows);
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(CourseMaterialService.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = CourseMaterialService.MaxFileBytes)]
    public async Task<IActionResult> Create(string sectionCode, string title, string? description, string type,
        string? url, IFormFile? file, int weekNo, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        try
        {
            var item = await materialService.Create(section.SectionCode, title, description ?? "", type, url, file,
                weekNo, User.FindFirstValue("username") ?? User.Identity?.Name ?? section.FacultyCode, token);
            await Audit("Post material", item, token);
            TempData["Success"] = "Material posted.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not save the material. Please try again."; }
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(CourseMaterialService.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = CourseMaterialService.MaxFileBytes)]
    public async Task<IActionResult> Edit(int id, string title, string? description, string type,
        string? url, IFormFile? file, int weekNo, CancellationToken token)
    {
        var existing = await materials.GetById(id, token);
        if (existing is null || await OwnedSection(existing.SectionCode, token) is null) return NotFound();
        try
        {
            var item = await materialService.Update(id, title, description ?? "", type, url, file, weekNo, token);
            await Audit("Edit material", item, token);
            TempData["Success"] = "Material updated.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not update the material. Please try again."; }
        return RedirectToAction(nameof(Index), new { sectionCode = existing.SectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken token)
    {
        var existing = await materials.GetById(id, token);
        if (existing is null || await OwnedSection(existing.SectionCode, token) is null) return NotFound();
        try
        {
            await materialService.Delete(id, token);
            await Audit("Delete material", existing, token);
            TempData["Success"] = "Material deleted.";
        }
        catch (IOException) { TempData["Error"] = "Could not delete the material. Please try again."; }
        return RedirectToAction(nameof(Index), new { sectionCode = existing.SectionCode });
    }

    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken token)
    {
        var item = await materials.GetById(id, token);
        if (item is null || await OwnedSection(item.SectionCode, token) is null) return NotFound();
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
    public async Task<IActionResult> CreateAssignment(string sectionCode, string title, string? description,
        DateTime dueAt, decimal maxScore, IFormFile? attachment, string[] allowedSubmissionExtensions,
        GradeComponent gradeComponent, CancellationToken token)
    {
        var section = await OwnedSection(sectionCode, token);
        if (section is null) return NotFound();
        try
        {
            var outcome = await assignmentService.Create(section.SectionCode, title, description ?? "", dueAt,
                maxScore, attachment, User.FindFirstValue("username") ?? User.Identity?.Name ?? section.FacultyCode, token,
                allowedSubmissionExtensions, gradeComponent);
            var item = outcome.Assignment;
            await AuditAssignment("Create assignment", item.Id, item.SectionCode,
                $"{item.Title}; submission formats: {item.AllowedSubmissionExtensions}; counts toward: {GradeComponents.Label(item.GradeComponent)}", token);
            await AuditSync(item, outcome.Changes, token);
            TempData["Success"] = "Assignment created.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not save the assignment."; }
        return RedirectToAction(nameof(Index), new { sectionCode, tab = "assignments" });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(AssignmentService.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AssignmentService.MaxFileBytes)]
    public async Task<IActionResult> EditAssignment(int id, string title, string? description,
        DateTime dueAt, decimal maxScore, IFormFile? attachment, string[] allowedSubmissionExtensions,
        GradeComponent? gradeComponent, CancellationToken token)
    {
        var old = await assignments.GetById(id, token);
        if (old is null || await OwnedSection(old.SectionCode, token) is null) return NotFound();
        try
        {
            var outcome = await assignmentService.Edit(id, title, description ?? "", dueAt, maxScore, attachment, token,
                allowedSubmissionExtensions, gradeComponent);
            var item = outcome.Assignment;
            await AuditAssignment("Edit assignment", item.Id, item.SectionCode,
                $"{item.Title}; submission formats: {old.AllowedSubmissionExtensions} → {item.AllowedSubmissionExtensions}; counts toward: {GradeComponents.Label(old.GradeComponent)} → {GradeComponents.Label(item.GradeComponent)}", token);
            await AuditSync(item, outcome.Changes, token);
            TempData["Success"] = "Assignment edited.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException ex) { TempData["Error"] = ex.Message.StartsWith("The grade sheet") ? ex.Message : "Could not edit the assignment."; }
        return RedirectToAction(nameof(Index), new { sectionCode = old.SectionCode, tab = "assignments" });
    }

    // Relinking is allowed after students submitted (the full edit form is not), but never after grades are locked.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeAssignmentComponent(int id, GradeComponent gradeComponent, CancellationToken token)
    {
        var old = await assignments.GetById(id, token);
        if (old is null || await OwnedSection(old.SectionCode, token) is null) return NotFound();
        try
        {
            var outcome = await assignmentService.ChangeComponent(id, gradeComponent, token);
            if (old.GradeComponent != outcome.Assignment.GradeComponent)
            {
                await AuditAssignment("Change assignment grade link", id, old.SectionCode,
                    $"{old.Title}: {GradeComponents.Label(old.GradeComponent)} → {GradeComponents.Label(outcome.Assignment.GradeComponent)}", token);
                await AuditSync(outcome.Assignment, outcome.Changes, token);
            }
            TempData["Success"] = "Grade component link saved.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException ex) { TempData["Error"] = ex.Message.StartsWith("The grade sheet") ? ex.Message : "Could not save the grade component link."; }
        return RedirectToAction(nameof(Index), new { sectionCode = old.SectionCode, tab = "assignments" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkZero(int assignmentId, string studentCode, bool confirmZero, string? feedback, CancellationToken token)
    {
        var item = await assignments.GetById(assignmentId, token);
        if (item is null || await OwnedSection(item.SectionCode, token) is null) return NotFound();
        try
        {
            var outcome = await assignmentService.MarkZero(assignmentId, studentCode ?? "", confirmZero, feedback, token);
            await AuditAssignment("Grade assignment", item.Id, item.SectionCode,
                $"{item.Title}, student {outcome.Submission.StudentCode}, component {GradeComponents.Label(item.GradeComponent)}, no submission: score — → 0/{item.MaxScore:0.##} (explicit, confirmed)", token);
            await AuditSync(item, outcome.Changes, token);
            TempData["Success"] = $"0 recorded for {outcome.Submission.StudentCode}.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException ex) { TempData["Error"] = ex.Message.StartsWith("The grade sheet") ? ex.Message : "Could not save the score."; }
        return RedirectToAction(nameof(Index), new { sectionCode = item.SectionCode, tab = "assignments" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAssignment(int id, CancellationToken token)
    {
        var old = await assignments.GetById(id, token);
        if (old is null || await OwnedSection(old.SectionCode, token) is null) return NotFound();
        try
        {
            var outcome = await assignmentService.Delete(id, token);
            await AuditAssignment("Delete assignment", old.Id, old.SectionCode, $"{old.Title}; counted toward: {GradeComponents.Label(old.GradeComponent)}", token);
            await AuditSync(old, outcome.Changes, token);
            TempData["Success"] = "Assignment deleted.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not delete the assignment."; }
        return RedirectToAction(nameof(Index), new { sectionCode = old.SectionCode, tab = "assignments" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> GradeSubmission(int id, decimal score, string? feedback, CancellationToken token)
    {
        var submission = await submissions.GetById(id, token);
        var assignment = submission is null ? null : await assignments.GetById(submission.AssignmentId, token);
        if (assignment is null || await OwnedSection(assignment.SectionCode, token) is null) return NotFound();
        try
        {
            var outcome = await assignmentService.Grade(id, score, feedback, token);
            await AuditAssignment("Grade assignment", assignment.Id, assignment.SectionCode,
                $"{assignment.Title}, student {submission!.StudentCode}, component {GradeComponents.Label(assignment.GradeComponent)}, score {outcome.PreviousScore?.ToString("0.##") ?? "—"} -> {score:0.##}/{assignment.MaxScore:0.##}", token);
            await AuditSync(assignment, outcome.Changes, token);
            TempData["Success"] = assignment.GradeComponent == GradeComponent.None ? "Score and feedback saved."
                : $"Score saved and {GradeComponents.Label(assignment.GradeComponent)} updated in Grade Entry.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException ex) { TempData["Error"] = ex.Message.StartsWith("The grade sheet") ? ex.Message : "Could not save the assignment score."; }
        return RedirectToAction(nameof(Index), new { sectionCode = assignment.SectionCode, tab = "assignments" });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadAssignmentAttachment(int id, CancellationToken token)
    {
        var item = await assignments.GetById(id, token);
        if (item is null || await OwnedSection(item.SectionCode, token) is null) return NotFound();
        try { var file = await assignmentService.OpenAttachment(id, token); Response.Headers.XContentTypeOptions = "nosniff"; return File(file.Stream, file.ContentType, file.Name); }
        catch (FileNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException) { return NotFound(); }
    }

    [HttpGet]
    public async Task<IActionResult> DownloadSubmission(int id, CancellationToken token)
    {
        var submission = await submissions.GetById(id, token);
        var item = submission is null ? null : await assignments.GetById(submission.AssignmentId, token);
        if (item is null || await OwnedSection(item.SectionCode, token) is null) return NotFound();
        try { var file = await assignmentService.OpenSubmission(id, token); Response.Headers.XContentTypeOptions = "nosniff"; return File(file.Stream, file.ContentType, file.Name); }
        catch (FileNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException) { return NotFound(); }
    }

    [HttpGet]
    public async Task<IActionResult> ExportAssignments(int assignmentId, CancellationToken token)
    {
        var item = await assignments.GetById(assignmentId, token);
        if (item is null || await OwnedSection(item.SectionCode, token) is null) return NotFound();
        var roster = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered
            && x.SectionCode.Equals(item.SectionCode, StringComparison.OrdinalIgnoreCase)).Select(x => x.StudentCode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var handed = (await submissions.GetAll(token)).Where(x => x.AssignmentId == assignmentId).ToList();
        foreach (var code in handed.Select(x => x.StudentCode)) roster.Add(code);
        var names = (await students.GetAll(token)).ToDictionary(x => x.StudentCode, x => x.FullName, StringComparer.OrdinalIgnoreCase);
        static string Csv(string text) => $"\"{text.Replace("\"", "\"\"")}\"";
        var csv = new StringBuilder("Student ID,Full Name,Status,Submitted At,Late,Score,Feedback\r\n");
        foreach (var code in roster.OrderBy(x => x))
        {
            var entry = handed.FirstOrDefault(x => x.StudentCode.Equals(code, StringComparison.OrdinalIgnoreCase));
            csv.AppendLine(string.Join(',', Csv(code), Csv(names.GetValueOrDefault(code, "")),
                Csv(entry is null ? "Not submitted" : entry.GradedAt is not null ? "Graded" : entry.IsLate ? "Late" : "Submitted"),
                Csv(entry?.SubmittedAt.ToString("dd/MM/yyyy HH:mm") ?? ""), Csv(entry?.IsLate == true ? "Yes" : "No"),
                entry?.Score?.ToString("0.##") ?? "", Csv(entry?.Feedback ?? "")));
        }
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"bai-nop-{assignmentId}.csv");
    }

    private Task AuditAssignment(string action, int id, string sectionCode, string details, CancellationToken token)
        => audit.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
            Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", Role = "Teacher",
            Action = action, EntityType = "Assignment", EntityId = id.ToString(),
            Details = $"{sectionCode}: {details}", Severity = "INFO",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
        }, token);

    // One audit row per student whose official component value changed because of an assignment sync.
    private async Task AuditSync(Assignment assignment, IReadOnlyList<GradeSyncChange> changes, CancellationToken token)
    {
        foreach (var change in changes)
            await audit.AddAsync(new AuditLog
            {
                Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
                Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", Role = "Teacher",
                Action = "Sync grade component", EntityType = "GradeRecord", EntityId = change.EnrollmentId.ToString(),
                Details = $"{assignment.SectionCode}: student {change.StudentCode}, {GradeComponents.Code(change.Component)} from assignment #{assignment.Id} '{assignment.Title}': {change.Before?.ToString("0.##") ?? "— (incomplete)"} -> {change.After?.ToString("0.##") ?? "— (incomplete)"}",
                Severity = "INFO", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
            }, CancellationToken.None);
    }

    private async Task<IReadOnlyList<ClassSection>> OwnedSections(CancellationToken token)
    {
        var faculty = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(faculty)) return [];
        return (await sections.GetAllAsync(token)).Where(x => x.FacultyCode.Equals(faculty, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.SectionCode).ToList();
    }
    private async Task<ClassSection?> OwnedSection(string code, CancellationToken token)
        => (await OwnedSections(token)).FirstOrDefault(x => x.SectionCode.Equals(code, StringComparison.OrdinalIgnoreCase));

    private Task Audit(string action, CourseMaterial item, CancellationToken token) => audit.AddAsync(new AuditLog
    {
        Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", Role = "Teacher",
        Action = action, EntityType = "CourseMaterial", EntityId = item.Id.ToString(),
        Details = $"{action}: {item.Title}, class {item.SectionCode}, week {item.WeekNo}", Severity = "INFO",
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""
    }, token);
}
