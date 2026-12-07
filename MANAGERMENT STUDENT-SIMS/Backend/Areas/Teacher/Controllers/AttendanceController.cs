using System.Security.Claims;
using System.Text;
using System.Globalization;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MANAGERMENT_STUDENT_SIMS.Infrastructure;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
public sealed class AttendanceController(ClassSectionContextCsv sections, ICourseContext courses, IEnrollmentContext enrollments,
    IStudentContext students, AttendanceContextCsv attendance, AttendanceService attendanceService,
    ClassReportService classReports, IAuditLogService auditLogs, SemesterService semesterService) : Controller
{
    [RequirePermission("Điểm danh", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Index(string? sectionCode, int sessionNo = 1, CancellationToken token = default)
    {
        var owned = await GetOwnedClasses(token);
        if (owned.Count == 0) return View(new TeacherAttendanceViewModel());
        // Default to a class of today's semester (was a hard-coded "Học kỳ 1 - 2024-2025").
        var defaultSemester = await semesterService.PickDefaultAsync(owned.Select(x => x.SemesterName), token);
        var selected = string.IsNullOrWhiteSpace(sectionCode)
            ? owned.FirstOrDefault(x => x.SemesterName.Equals(defaultSemester, StringComparison.OrdinalIgnoreCase)) ?? owned[0]
            : owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        return View(await BuildViewModel(owned, selected, Math.Clamp(sessionNo, 1, 15), token));
    }

    [RequirePermission("Điểm danh", "Sửa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(AttendanceSaveViewModel model, bool finalizeSession, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        var selected = owned.FirstOrDefault(x => x.SectionCode.Equals(model.SectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        // Saving needs "Điểm danh → Sửa" (attribute above); finalizing the session also needs "Điểm danh → Phê duyệt/Khóa".
        if (finalizeSession && !await HttpContext.RequestServices.GetRequiredService<PermissionService>()
                .HasPermission("Teacher", "Điểm danh", "Phê duyệt/Khóa", token))
            return Forbid();
        var registrations = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered
            && BelongsToSection(x, selected)).ToList();
        var allowedIds = registrations.Select(x => x.Id).ToHashSet();
        if (model.Entries.Count != allowedIds.Count || model.Entries.Any(x => !allowedIds.Contains(x.EnrollmentId))
            || model.Entries.Select(x => x.EnrollmentId).Distinct().Count() != model.Entries.Count || model.Entries.Any(x => x.Status is null))
        {
            TempData["Error"] = "The attendance list is invalid or no longer matches the class section.";
            return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode, sessionNo = model.SessionNo });
        }

        var previous = (await attendance.GetAllAsync(token)).Where(x => x.SessionNo == model.SessionNo && allowedIds.Contains(x.EnrollmentId))
            .ToDictionary(x => x.EnrollmentId);
        var records = model.Entries.Select(x => new AttendanceRecord
        {
            EnrollmentId = x.EnrollmentId, SessionNo = model.SessionNo, Status = x.Status!.Value,
            Note = x.Note?.Trim() ?? string.Empty, IsLocked = finalizeSession,
            Source = previous.TryGetValue(x.EnrollmentId, out var saved) && saved.Source == "Student"
                && saved.Status == x.Status && saved.Note == (x.Note?.Trim() ?? string.Empty) ? "Student" : "Teacher"
        }).ToList();
        try { await attendance.SaveSessionAsync(records, token); }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
            return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode, sessionNo = model.SessionNo });
        }
        if (finalizeSession && await attendanceService.GetOpen(selected.SectionCode, model.SessionNo, token) is not null)
            await attendanceService.Close(selected.SectionCode, model.SessionNo, token);
        await AuditAsync(finalizeSession ? "FinalizeAttendance" : "SaveAttendance", selected.SectionCode,
            $"{(finalizeSession ? "Finalize" : "Save")} session attendance {model.SessionNo}, class {selected.SectionCode}, {records.Count} students", token);
        TempData["Success"] = finalizeSession ? "Session saved and finalized. The data can no longer be edited." : "Session attendance saved.";
        return RedirectToAction(nameof(Index), new { sectionCode = selected.SectionCode, sessionNo = model.SessionNo });
    }

    [RequirePermission("Điểm danh", "Sửa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenCode(string sectionCode, int sessionNo, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        if (!owned.Any(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))) return NotFound();
        try
        {
            await attendanceService.Open(sectionCode, sessionNo, User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", token);
            await AuditAsync("OpenAttendanceCode", sectionCode, $"Open attendance code for session {sessionNo}, class {sectionCode}", token);
            TempData["Success"] = "Code attendance opened.";
        }
        catch (InvalidOperationException exception) { TempData["Error"] = exception.Message; }
        return RedirectToAction(nameof(Index), new { sectionCode, sessionNo });
    }

    [RequirePermission("Điểm danh", "Sửa")]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CloseCode(string sectionCode, int sessionNo, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        if (!owned.Any(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))) return NotFound();
        try
        {
            await attendanceService.Close(sectionCode, sessionNo, token);
            await AuditAsync("CloseAttendanceCode", sectionCode, $"Close the attendance code for session {sessionNo}, class {sectionCode}", token);
            TempData["Success"] = "Code attendance session closed.";
        }
        catch (InvalidOperationException exception) { TempData["Error"] = exception.Message; }
        return RedirectToAction(nameof(Index), new { sectionCode, sessionNo });
    }

    [RequirePermission("Điểm danh", "Xem")]
    [HttpGet]
    public async Task<IActionResult> CodeStatus(string sectionCode, int sessionNo, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        if (!owned.Any(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))) return NotFound();
        var session = await attendanceService.GetOpen(sectionCode, sessionNo, token);
        if (session is null) return Json(new { isOpen = false });
        var selected = owned.First(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var ids = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered && BelongsToSection(x, selected))
            .Select(x => x.Id).ToHashSet();
        var entries = (await attendance.GetAllAsync(token)).Where(x => ids.Contains(x.EnrollmentId) && x.SessionNo == sessionNo && x.Source == "Student")
            .Select(x => new { x.EnrollmentId, Status = x.Status.ToString() }).ToList();
        return Json(new { isOpen = true, expiresAt = session.ExpiresAt.ToString("O"), entries });
    }

    [RequirePermission("Điểm danh", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> Export(string sectionCode, int sessionNo, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        var selected = owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        var model = await BuildViewModel(owned, selected, Math.Clamp(sessionNo, 1, 15), token);
        var csv = new StringBuilder("Student ID,Full Name,Status,Note,Absence Rate\r\n");
        foreach (var item in model.Students)
            csv.AppendLine(string.Join(',', new[] { item.StudentCode, item.FullName, StatusText(item.Status), item.Note, $"{item.AbsenceRate:0.##}%" }.Select(EscapeCsv)));
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"diem-danh-{sectionCode}-buoi-{sessionNo}.csv");
    }

    [RequirePermission("Điểm danh", "Xem")]
    [HttpGet]
    public async Task<IActionResult> Report(string? sectionCode, CancellationToken token)
    {
        var owned = await GetOwnedClasses(token);
        var selected = string.IsNullOrWhiteSpace(sectionCode) ? owned.FirstOrDefault()
            : owned.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(sectionCode) && selected is null) return NotFound();
        ViewBag.Classes = owned;
        return View(selected is null ? null : await classReports.Build(selected, token));
    }

    [RequirePermission("Điểm danh", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> ExportReport(string sectionCode, CancellationToken token)
    {
        var selected = (await GetOwnedClasses(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        var rows = (await classReports.Build(selected, token)).AttendanceRows;
        var csv = new StringBuilder("Student ID,Full Name,Present,Late,Excused Absence,Unexcused Absence,Total Absences,Absence Rate\r\n");
        foreach (var row in rows)
            csv.AppendLine(string.Join(',', EscapeCsv(row.Student.StudentCode), EscapeCsv(row.Student.FullName),
                row.Present, row.Late, row.Excused, row.Absent, row.Excused + row.Absent,
                row.AbsenceRate.ToString(CultureInfo.InvariantCulture)));
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"bao-cao-chuyen-can-{selected.SectionCode}.csv");
    }

    [RequirePermission("Điểm danh", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> ExportGradesReport(string sectionCode, CancellationToken token)
    {
        var selected = await GetOwnedReportClass(sectionCode, token);
        if (selected is null) return NotFound();
        var model = await classReports.Build(selected, token);
        var csv = new StringBuilder("Student ID,Full Name,Total (10-pt),Letter Grade,Status\r\n");
        foreach (var row in model.GradeRows)
            csv.AppendLine(string.Join(',', EscapeCsv(row.Student.StudentCode), EscapeCsv(row.Student.FullName),
                row.ScoreTotal10?.ToString(CultureInfo.InvariantCulture) ?? "", EscapeCsv(row.LetterGrade), EscapeCsv(row.Status)));
        return ReportCsv(csv, $"bao-cao-diem-{selected.SectionCode}.csv");
    }

    [RequirePermission("Điểm danh", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> ExportAssignmentsReport(string sectionCode, CancellationToken token)
    {
        var selected = await GetOwnedReportClass(sectionCode, token);
        if (selected is null) return NotFound();
        var model = await classReports.Build(selected, token);
        var csv = new StringBuilder("Assignment,Due Date,Submitted,Submission Rate,Late Submissions,Average Score\r\n");
        foreach (var row in model.AssignmentRows)
            csv.AppendLine(string.Join(',', EscapeCsv(row.Assignment.Title), row.Assignment.DueAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                row.SubmittedCount, row.SubmissionRate.ToString(CultureInfo.InvariantCulture), row.LateCount,
                row.AverageScore?.ToString(CultureInfo.InvariantCulture) ?? ""));
        return ReportCsv(csv, $"bao-cao-bai-tap-{selected.SectionCode}.csv");
    }

    [RequirePermission("Điểm danh", "Xuất file")]
    [HttpGet]
    public async Task<IActionResult> ExportAttentionReport(string sectionCode, CancellationToken token)
    {
        var selected = await GetOwnedReportClass(sectionCode, token);
        if (selected is null) return NotFound();
        var model = await classReports.Build(selected, token);
        var csv = new StringBuilder("Student ID,Full Name,Reason for Attention\r\n");
        foreach (var row in model.AttentionRows)
            csv.AppendLine(string.Join(',', EscapeCsv(row.Student.StudentCode), EscapeCsv(row.Student.FullName), EscapeCsv(string.Join("; ", row.Reasons))));
        return ReportCsv(csv, $"sinh-vien-can-chu-y-{selected.SectionCode}.csv");
    }

    private async Task<ClassSection?> GetOwnedReportClass(string sectionCode, CancellationToken token) =>
        (await GetOwnedClasses(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));

    private FileContentResult ReportCsv(StringBuilder csv, string fileName) =>
        File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", fileName);

    private async Task<TeacherAttendanceViewModel> BuildViewModel(IReadOnlyList<ClassSection> owned, ClassSection selected, int sessionNo, CancellationToken token)
    {
        var allEnrollments = await enrollments.GetAll(token);
        var registrations = allEnrollments.Where(x => x.Status == EnrollmentStatus.Registered && BelongsToSection(x, selected)).ToList();
        var studentCodes = registrations.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var studentLookup = (await students.GetAll(token)).Where(x => studentCodes.Contains(x.StudentCode)).ToDictionary(x => x.StudentCode, StringComparer.OrdinalIgnoreCase);
        var allAttendance = await attendance.GetAllAsync(token);
        var registrationIds = registrations.Select(x => x.Id).ToHashSet();
        var classAttendance = allAttendance.Where(x => registrationIds.Contains(x.EnrollmentId)).ToList();
        var current = classAttendance.Where(x => x.SessionNo == sessionNo).ToDictionary(x => x.EnrollmentId);
        var rows = registrations.Select(enrollment =>
        {
            var historical = classAttendance.Where(x => x.EnrollmentId == enrollment.Id).ToList();
            var absenceRate = historical.Count == 0 ? 0 : Math.Round(historical.Count(x => x.Status is AttendanceStatus.Absent or AttendanceStatus.Excused) * 100m / historical.Count, 1);
            current.TryGetValue(enrollment.Id, out var record); studentLookup.TryGetValue(enrollment.StudentCode, out var student);
            return new TeacherAttendanceStudentViewModel
            {
                EnrollmentId = enrollment.Id, StudentCode = enrollment.StudentCode, FullName = student?.FullName ?? enrollment.StudentCode,
                ClassName = student?.ClassName ?? string.Empty, Status = record?.Status ?? default, HasRecord = record is not null,
                Note = record?.Note ?? string.Empty, AbsenceRate = absenceRate, Source = record?.Source ?? string.Empty
            };
        }).OrderBy(x => x.StudentCode).ToList();
        var present = rows.Count(x => x.HasRecord && x.Status == AttendanceStatus.Present); var late = rows.Count(x => x.HasRecord && x.Status == AttendanceStatus.Late);
        var absent = rows.Count(x => x.HasRecord && x.Status is AttendanceStatus.Absent or AttendanceStatus.Excused);
        return new TeacherAttendanceViewModel
        {
            Classes = owned, SelectedClass = selected, Course = await courses.GetByCode(selected.CourseCode, token), Students = rows,
            SessionNo = sessionNo, IsLocked = current.Count > 0 && current.Values.All(x => x.IsLocked),
            ActiveSession = await attendanceService.GetOpen(selected.SectionCode, sessionNo, token), PresentCount = present,
            LateCount = late, AbsentCount = absent, AttendanceRate = rows.Count == 0 ? 0 : Math.Round((present + late) * 100m / rows.Count, 1)
        };
    }

    private async Task<IReadOnlyList<ClassSection>> GetOwnedClasses(CancellationToken token)
    {
        var facultyCode = User.FindFirstValue("related_entity_id");
        if (!User.IsInRole("Admin") && string.IsNullOrWhiteSpace(facultyCode)) return [];
        return (await sections.GetAllAsync(token)).Where(x => User.IsInRole("Admin")
                || x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.SemesterName).ThenBy(x => x.SectionCode).ToList();
    }

    private Task AuditAsync(string action, string entityId, string details, CancellationToken token) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "teacher", Role = "Teacher", Action = action,
        EntityType = "AttendanceRecord", EntityId = entityId, Details = details, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);
    private static bool BelongsToSection(Enrollment enrollment, ClassSection section) => enrollment.SectionId == section.Id
        || (enrollment.SectionId == 0 && enrollment.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase));
    private static string StatusText(AttendanceStatus status) => status switch { AttendanceStatus.Present => "Present", AttendanceStatus.Late => "Late", AttendanceStatus.Excused => "Excused absence", _ => "Unexcused" };
    private static string EscapeCsv(string value) => value.ContainsAny([',', '"', '\r', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
