using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Infrastructure;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Teacher.Controllers;

[Area("Teacher"), Authorize(Roles = "Teacher")]
public sealed class GradesController(ClassSectionContextCsv sections, FacultyContextCsv faculties, ICourseContext courses,
    IEnrollmentContext enrollments, IStudentContext students, GradeService gradeService,
    IAuditLogService auditLogs, AssignmentGradeSync gradeSync, IAssignmentContext assignments) : Controller
{
    [RequirePermission("Nhập điểm", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Index(string? sectionCode, CancellationToken token = default)
    {
        var owned = await GetOwnedClasses(token);
        if (owned.Count == 0) return View(new TeacherGradesViewModel());
        var selected = string.IsNullOrWhiteSpace(sectionCode) ? owned[0]
            : owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        return View(await BuildViewModel(owned, selected, token));
    }

    [RequirePermission("Nhập điểm", "Sửa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(GradeSaveViewModel model, CancellationToken token)
    {
        var selected = (await GetOwnedClasses(token)).FirstOrDefault(x => x.SectionCode.Equals(model.SectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        if (await gradeService.IsLocked(selected.SectionCode, token)) return LockedRedirect(selected.SectionCode);
        var registrations = await GetRegistrations(selected, token);
        var allowed = registrations.Select(x => x.Id).ToHashSet();
        if (model.Entries.Select(x => x.EnrollmentId).Distinct().Count() != model.Entries.Count || model.Entries.Any(x => !allowed.Contains(x.EnrollmentId))) return BadRequest();

        // Blank columns are allowed in a draft (the component stays pending, no TOTAL). Columns linked to assignments
        // are not posted by the page and are ignored by the service even if a client sends them.
        var errors = model.Entries.Where(e => new[] { e.ScoreAttendance, e.ScorePractical, e.ScoreMidterm, e.ScoreFinal }.Any(x => x is < 0 or > 10))
            .Select(e => $"Registration ID {e.EnrollmentId}: grades must be from 0 to 10.").ToList();
        if (errors.Count > 0) { TempData["Error"] = string.Join(" | ", errors); return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode }); }
        IReadOnlyList<GradeSyncChange> changes;
        try { changes = await gradeService.SaveGrades(selected.SectionCode, model.Entries, token); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode }); }
        catch (IOException) { TempData["Error"] = "Could not save the grade sheet. Nothing was changed; please try again."; return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode }); }
        await AuditAsync("SaveGradesDraft", selected.SectionCode, $"Save draft class grade sheet {selected.SectionCode}: {changes.Count} component value(s) changed. {Describe(changes)}", token);
        TempData["Success"] = "Grade sheet draft saved.";
        return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode });
    }

    [RequirePermission("Nhập điểm", "Sửa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(string sectionCode, IFormFile? csvFile, CancellationToken token)
    {
        var selected = (await GetOwnedClasses(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        if (await gradeService.IsLocked(selected.SectionCode, token)) return LockedRedirect(selected.SectionCode);
        if (csvFile is null || csvFile.Length == 0) { TempData["Error"] = "Please choose a CSV file."; return RedirectToAction(nameof(Index), new { sectionCode }); }
        using var reader = new StreamReader(csvFile.OpenReadStream(), Encoding.UTF8, true);
        GradeImportResult result;
        try { result = await gradeService.ImportCsv(selected.SectionCode, await reader.ReadToEndAsync(token), token); }
        catch (InvalidOperationException ex) { result = new GradeImportResult(0, [ex.Message]); }
        catch (IOException) { result = new GradeImportResult(0, ["Could not save the imported grades. Nothing was changed."]); }
        if (!result.IsSuccess) { TempData["Error"] = string.Join(" | ", result.Errors); return RedirectToAction(nameof(Index), new { sectionCode }); }
        await AuditAsync("ImportGradesCsv", sectionCode, $"Import CSV {result.ImportedCount} class grade sheet {sectionCode}", token);
        TempData["Success"] = $"Entered {result.ImportedCount} grade rows from CSV.";
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [RequirePermission("Nhập điểm", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> Export(string sectionCode, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        var selected = owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        var model = await BuildViewModel(owned, selected, token);
        var csv = new StringBuilder("MSSV,CC,TH,GK,CK,TongHe10,DiemChu\r\n");
        foreach (var row in model.Rows)
            csv.AppendLine(string.Join(',', new[] { row.StudentCode, Format(row.ScoreAttendance), Format(row.ScorePractical), Format(row.ScoreMidterm), Format(row.ScoreFinal), Format(row.ScoreTotal10), row.LetterGrade }.Select(EscapeCsv)));
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"bang-diem-{sectionCode}.csv");
    }

    [RequirePermission("Nhập điểm", "Phê duyệt/Khóa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Lock(string sectionCode, CancellationToken token)
    {
        var selected = (await GetOwnedClasses(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        if (await gradeService.IsLocked(sectionCode, token)) return LockedRedirect(selected.SectionCode);
        try
        {
            var updated = await gradeService.LockGrades(sectionCode, token);
            await AuditAsync("LockGrades", sectionCode, $"Lock and publish the class grade sheet {sectionCode}", token);
            await AuditAsync("UpdateCpa", sectionCode, $"Update CPA and cumulative credits for {updated.Count} students: {string.Join(", ", updated.Select(x => x.StudentCode))}", token);
            TempData["Success"] = "Grade sheet locked and published. Students can now see these grades; CPA and credits were updated.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (IOException) { TempData["Error"] = "Could not lock the grade sheet. Please try again."; }
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    /// <summary>
    /// A locked grade sheet is read-only. Stay on Grade Entry and say why, instead of Forbid(), which went through
    /// AccessDenied and dropped the lecturer on the home page with no explanation. Only an administrator can unlock.
    /// </summary>
    private IActionResult LockedRedirect(string sectionCode)
    {
        TempData["Error"] = "This grade sheet is locked, so grades can no longer be changed. Ask an administrator to unlock it if a correction is needed.";
        return RedirectToAction(nameof(Index), new { sectionCode });
    }
    private async Task<TeacherGradesViewModel> BuildViewModel(IReadOnlyList<ClassSection> owned, ClassSection selected, CancellationToken token)
    {
        var course = await courses.GetByCode(selected.CourseCode, token) ?? new Course { CourseCode = selected.CourseCode };
        var facultyName = (await faculties.GetAllAsync(token)).FirstOrDefault(x => x.FacultyCode.Equals(selected.FacultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? selected.FacultyCode;
        var registrations = await GetRegistrations(selected, token);
        var studentCodes = registrations.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var studentLookup = (await students.GetAll(token)).Where(x => studentCodes.Contains(x.StudentCode)).ToDictionary(x => x.StudentCode, StringComparer.OrdinalIgnoreCase);
        var gradeLookup = (await gradeService.GetBySection(selected.SectionCode, token)).ToDictionary(x => x.EnrollmentId);
        var sectionData = await gradeSync.GetSection(selected.SectionCode, token);
        var progress = await gradeSync.GetProgress(sectionData, token);
        var linkedCounts = (await assignments.GetAll(token)).Where(a => a.GradeComponent != GradeComponent.None
                && a.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase))
            .GroupBy(a => a.GradeComponent).ToDictionary(g => g.Key, g => g.Count());
        var rows = registrations.Select(enrollment =>
        {
            gradeLookup.TryGetValue(enrollment.Id, out var grade); studentLookup.TryGetValue(enrollment.StudentCode, out var student);
            // TOTAL/letter/4-pt are shown only when every weighted component has an official value ("—" otherwise).
            var hasTotal = grade is not null && GradeComponents.HasTotal(grade, course);
            return new TeacherGradeRowViewModel { EnrollmentId = enrollment.Id, StudentCode = enrollment.StudentCode,
                FullName = student?.FullName ?? enrollment.StudentCode,
                ScoreAttendance = GradeComponents.Official(grade, GradeComponent.Attendance),
                ScorePractical = GradeComponents.Official(grade, GradeComponent.Practical),
                ScoreMidterm = GradeComponents.Official(grade, GradeComponent.Midterm),
                ScoreFinal = GradeComponents.Official(grade, GradeComponent.Final),
                ScoreTotal10 = hasTotal ? grade!.ScoreTotal10 : null, LetterGrade = hasTotal ? grade!.LetterGrade : string.Empty,
                ScoreGpa4 = hasTotal ? grade!.ScoreGpa4 : null, Note = grade?.Note ?? string.Empty, IsEntered = hasTotal,
                Linked = progress.TryGetValue(enrollment.Id, out var linked) ? linked : new Dictionary<GradeComponent, ComponentProgress>() };
        }).OrderBy(x => x.StudentCode).ToList();
        var labels = new[] { "A", "B+", "B", "C+", "C", "D+", "D", "F" };
        var distribution = labels.ToDictionary(label => label, label => rows.Count(x => x.LetterGrade == label));
        var entered = rows.Count(x => x.IsEntered);
        return new TeacherGradesViewModel { Classes = owned, SelectedClass = selected, Course = course, FacultyName = facultyName, Rows = rows,
            Distribution = distribution, EnteredCount = entered, MissingCount = rows.Count - entered,
            ProgressPercent = rows.Count == 0 ? 0 : Math.Round(entered * 100m / rows.Count, 1),
            IsLocked = rows.Count > 0 && rows.All(x => gradeLookup.TryGetValue(x.EnrollmentId, out var grade) && grade.IsLocked),
            LinkedAssignmentCounts = linkedCounts };
    }

    private static string Describe(IReadOnlyList<GradeSyncChange> changes) => string.Join("; ", changes.Take(30).Select(c =>
        $"{c.StudentCode} {GradeComponents.Code(c.Component)}: {(c.Before is null ? "—" : Format(c.Before))} -> {(c.After is null ? "—" : Format(c.After))}"))
        + (changes.Count > 30 ? "; …" : string.Empty);

    private async Task<IReadOnlyList<Enrollment>> GetRegistrations(ClassSection section, CancellationToken token) =>
        (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered &&
            (x.SectionId == section.Id || (x.SectionId == 0 && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))).ToList();

    private async Task<IReadOnlyList<ClassSection>> GetOwnedClasses(CancellationToken token)
    {
        var facultyCode = User.FindFirstValue("related_entity_id");
        if (!User.IsInRole("Admin") && string.IsNullOrWhiteSpace(facultyCode)) return [];
        return (await sections.GetAllAsync(token)).Where(x => User.IsInRole("Admin") || x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.SemesterName).ThenBy(x => x.SectionCode).ToList();
    }

    private Task AuditAsync(string action, string entityId, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", Role = "Teacher", Action = action,
        EntityType = "GradeRecord", EntityId = entityId, Details = details, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);
    private static string Format(decimal? value) => value?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    private static string EscapeCsv(string value) => value.ContainsAny([',', '"', '\r', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
