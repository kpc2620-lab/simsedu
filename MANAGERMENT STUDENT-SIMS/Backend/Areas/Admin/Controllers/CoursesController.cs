using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[RequirePermission("Môn học", "Xem")]
public sealed class CoursesController(CourseService courses, MajorService majors, IAuditLogService auditLogs) : Controller
{
    private const int DefaultPageSize = 10;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? credits, string? prerequisite, int page = 1, int pageSize = DefaultPageSize, CancellationToken cancellationToken = default)
    {
        var all = await courses.GetCourses(cancellationToken);
        var byMajor = await majors.GetPrerequisitesByCourseAsync(cancellationToken);
        var filtered = ApplyFilters(all, search, credits, prerequisite, byMajor).ToList();
        pageSize = pageSize is 10 or 20 or 50 ? pageSize : DefaultPageSize;
        var totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);
        // Named explicitly: Create/Edit call Index() to redisplay the form with errors, and an unnamed
        // View() would then look for Create.cshtml / Edit.cshtml, which do not exist.
        return View(nameof(Index), new CourseListViewModel
        {
            Courses = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            AllCourses = all.OrderBy(x => x.CourseCode).ToList(),
            CreditOptions = all.Select(x => x.TotalCredits).Distinct().Order().ToList(),
            Search = search?.Trim() ?? string.Empty,
            Credits = credits,
            Prerequisite = prerequisite ?? string.Empty,
            Page = page, PageSize = pageSize, TotalItems = filtered.Count, TotalPages = totalPages,
            TotalCourses = all.Count, TotalCredits = all.Sum(x => x.TotalCredits),
            WithPrerequisite = all.Count(x => HasPrerequisite(x, byMajor)),
            MajorPrerequisites = byMajor,
            Majors = await majors.GetMajorsAsync(cancellationToken),
            CourseMajors = await majors.GetMajorCodesByCourseAsync(cancellationToken)
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Môn học", "Thêm mới")]
    public async Task<IActionResult> Create(CourseFormViewModel model, CancellationToken cancellationToken)
    {
        var all = await courses.GetCourses(cancellationToken);
        Validate(model, all, null);
        if (!ModelState.IsValid) return await WithError(model, nameof(Create), cancellationToken);
        var course = ToCourse(model); course.Id = all.Count == 0 ? 1 : all.Max(x => x.Id) + 1;
        try { await courses.AddCourse(course, cancellationToken); }
        catch (InvalidOperationException exception) { ModelState.AddModelError(nameof(model.PrerequisiteCodes), exception.Message); return await WithError(model, nameof(Create), cancellationToken); }
        await AuditAsync("Create", course.CourseCode, $"Add course {course.CourseCode} - {course.NameVi}", cancellationToken);
        var (majorResult, added, _) = await majors.SetCourseMajorsAsync(course.CourseCode, model.MajorCodes, cancellationToken);
        if (added.Count > 0) await AuditAsync("UpdateMajors", course.CourseCode, $"Add {course.CourseCode} into the major {string.Join(", ", added)}", cancellationToken);
        if (majorResult.IsSuccess) TempData["Success"] = added.Count == 0 ? "Course added." : $"Course added to the majors {string.Join(", ", added)}.";
        else TempData["Error"] = $"Course added but not assigned to a major: {majorResult.Message}";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Môn học", "Sửa")]
    public async Task<IActionResult> Edit(CourseFormViewModel model, CancellationToken cancellationToken)
    {
        var all = await courses.GetCourses(cancellationToken);
        var original = all.FirstOrDefault(x => x.CourseCode.Equals(model.OriginalCode, StringComparison.OrdinalIgnoreCase));
        if (original is null) return NotFound();
        Validate(model, all, original.CourseCode);
        if (!ModelState.IsValid) return await WithError(model, nameof(Edit), cancellationToken);
        var course = ToCourse(model); course.Id = original.Id;
        try { await courses.UpdateCourse(original.CourseCode, course, cancellationToken); }
        catch (InvalidOperationException exception) { ModelState.AddModelError(exception.Message.StartsWith("Course ", StringComparison.Ordinal) ? nameof(model.CourseCode) : nameof(model.PrerequisiteCodes), exception.Message); return await WithError(model, nameof(Edit), cancellationToken); }
        await AuditAsync("Update", course.CourseCode, $"Update course {course.CourseCode} - {course.NameVi}", cancellationToken);
        var (majorResult, added, removed) = await majors.SetCourseMajorsAsync(course.CourseCode, model.MajorCodes, cancellationToken);
        if (added.Count + removed.Count > 0)
            await AuditAsync("UpdateMajors", course.CourseCode, $"Majors of {course.CourseCode}: added {(added.Count == 0 ? "—" : string.Join(", ", added))}; remove {(removed.Count == 0 ? "—" : string.Join(", ", removed))}", cancellationToken);
        if (majorResult.IsSuccess) TempData["Success"] = "Course updated.";
        else TempData["Error"] = $"Course saved but its majors were not changed: {majorResult.Message}";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Môn học", "Xóa")]
    public async Task<IActionResult> Delete(string code, CancellationToken cancellationToken)
    {
        var course = await courses.GetByCode(code, cancellationToken);
        if (course is null) return NotFound();
        try { await courses.DeleteCourse(course.CourseCode, cancellationToken); }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
            return RedirectToAction(nameof(Index));
        }
        await AuditAsync("Delete", course.CourseCode, $"Delete course {course.CourseCode} - {course.NameVi}", cancellationToken);
        TempData["Success"] = "Course deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [RequirePermission("Môn học", "Xuất file")]
    public async Task<IActionResult> Export(string? search, int? credits, string? prerequisite, CancellationToken cancellationToken)
    {
        var byMajor = await majors.GetPrerequisitesByCourseAsync(cancellationToken);
        var filtered = ApplyFilters(await courses.GetCourses(cancellationToken), search, credits, prerequisite, byMajor).ToList();
        var csv = new StringBuilder("Course Code,Name (Vietnamese),Name (English),Credits,Prerequisites,Prerequisites by Major,Attendance %,Practice %,Midterm %,Final %\r\n");
        foreach (var item in filtered)
        {
            var perMajor = byMajor.TryGetValue(item.CourseCode, out var list)
                ? string.Join(" | ", list.Select(m => $"{m.MajorCode}: {(m.Prerequisites.Count == 0 ? "none" : string.Join(";", m.Prerequisites))}"))
                : string.Empty;
            csv.AppendLine(string.Join(',', new[] { item.CourseCode, item.NameVi, item.NameEn, item.TotalCredits.ToString(), item.PrerequisiteCodes, perMajor, Percent(item.WeightAttendance), Percent(item.WeightPractical), Percent(item.WeightMidterm), Percent(item.WeightFinal) }.Select(EscapeCsv)));
        }
        await AuditAsync("Export", string.Empty, $"Export CSV {filtered.Count} courses in the current filter", cancellationToken);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"danh-muc-mon-hoc-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    private void Validate(CourseFormViewModel model, IReadOnlyList<Course> all, string? originalCode)
    {
        var code = model.CourseCode?.Trim() ?? string.Empty;
        if (all.Any(x => !x.CourseCode.Equals(originalCode, StringComparison.OrdinalIgnoreCase) && x.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase))) ModelState.AddModelError(nameof(model.CourseCode), "The course code already exists.");
        if (model.WeightAttendance + model.WeightPractical + model.WeightMidterm + model.WeightFinal != 100) ModelState.AddModelError(nameof(model.WeightFinal), "The grade weights must total 100%.");
        // Several prerequisite codes may be given, separated by ';', ',' or '|'. Each one is checked here;
        // cycles across the whole chain are checked by CourseService (FindCycle) when saving.
        var prerequisites = SplitPrerequisites(model.PrerequisiteCodes);
        var duplicates = prerequisites.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
        if (duplicates.Count > 0) ModelState.AddModelError(nameof(model.PrerequisiteCodes), $"Duplicate prerequisite: {string.Join(", ", duplicates)}.");
        if (prerequisites.Contains(code, StringComparer.OrdinalIgnoreCase)) ModelState.AddModelError(nameof(model.PrerequisiteCodes), "A course cannot be its own prerequisite.");
        var missing = prerequisites.Where(p => !p.Equals(code, StringComparison.OrdinalIgnoreCase)
            && !all.Any(x => x.CourseCode.Equals(p, StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count > 0) ModelState.AddModelError(nameof(model.PrerequisiteCodes), $"The prerequisite does not exist: {string.Join(", ", missing)}.");
    }

    private static List<string> SplitPrerequisites(string? value) =>
        (value ?? string.Empty).Split([';', ',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToUpperInvariant()).ToList();
    private async Task<IActionResult> WithError(CourseFormViewModel model, string action, CancellationToken token)
    {
        ViewData["CourseForm"] = model;
        ViewData["CourseFormAction"] = action;
        ViewData["FormError"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
        return await Index(null, null, null, 1, DefaultPageSize, token);
    }
    private static Course ToCourse(CourseFormViewModel m) => new() { CourseCode = m.CourseCode.Trim().ToUpperInvariant(), NameVi = m.NameVi.Trim(), NameEn = m.NameEn.Trim(), TotalCredits = m.TotalCredits, PrerequisiteCodes = string.Join(';', SplitPrerequisites(m.PrerequisiteCodes)), WeightAttendance = m.WeightAttendance / 100, WeightPractical = m.WeightPractical / 100, WeightMidterm = m.WeightMidterm / 100, WeightFinal = m.WeightFinal / 100 };
    private static IEnumerable<Course> ApplyFilters(IEnumerable<Course> source, string? search, int? credits, string? prerequisite,
        IReadOnlyDictionary<string, IReadOnlyList<MajorPrerequisite>> byMajor)
    {
        var q = source;
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); q = q.Where(x => x.CourseCode.Contains(term, StringComparison.OrdinalIgnoreCase) || x.NameVi.Contains(term, StringComparison.OrdinalIgnoreCase) || x.NameEn.Contains(term, StringComparison.OrdinalIgnoreCase)); }
        if (credits.HasValue) q = q.Where(x => x.TotalCredits == credits);
        if (prerequisite == "yes") q = q.Where(x => HasPrerequisite(x, byMajor));
        if (prerequisite == "no") q = q.Where(x => !HasPrerequisite(x, byMajor));
        return q.OrderBy(x => x.CourseCode);
    }
    // The "Prerequisites" column shows the major a course belongs to, so a course counts as having a prerequisite
    // when it has catalog prerequisites or belongs to at least one major.
    private static bool HasPrerequisite(Course course, IReadOnlyDictionary<string, IReadOnlyList<MajorPrerequisite>> byMajor) =>
        !string.IsNullOrWhiteSpace(course.PrerequisiteCodes)
        || (byMajor.TryGetValue(course.CourseCode, out var list) && list.Any(x => x.Prerequisites.Count > 0));
    private Task AuditAsync(string action, string entityId, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog { Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now, Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin", Action = action, EntityType = "Course", EntityId = entityId, Details = details, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown" }, token);
    private static string Percent(decimal value) => $"{value * 100:0.##}%";
    private static string EscapeCsv(string value) => value.ContainsAny([',', '"', '\r', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
