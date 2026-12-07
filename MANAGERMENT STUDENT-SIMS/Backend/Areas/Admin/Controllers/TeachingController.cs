using System.Globalization;
using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class TeachingController(
    ClassSectionContextCsv sections, ICourseContext courses, FacultyContextCsv faculties,
    IEnrollmentContext enrollments, IStudentContext students, AttendanceContextCsv attendance,
    GradeService gradeService, ClassSectionService classSectionService, IAuditLogService auditLogs) : Controller
{
    private const decimal ExamAbsenceThresholdPercent = 20m;
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? facultyCode, string? semester, string? courseCode, string? status,
        string? sectionCode, CancellationToken token)
    {
        var model = await Build(sectionCode, token);
        var rows = model.ClassRows.Where(x =>
            (string.IsNullOrWhiteSpace(search) || x.Section.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(facultyCode) || x.Section.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(semester) || x.Section.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(courseCode) || x.Section.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(status) || x.Section.Status.ToString().Equals(status, StringComparison.OrdinalIgnoreCase))).ToList();
        return View(WithFilters(model, rows, search, facultyCode, semester, courseCode, status));
    }

    [HttpGet]
    public async Task<IActionResult> Attendance(string? sectionCode, CancellationToken token)
        => View(await Build(sectionCode, token));

    [HttpGet]
    public async Task<IActionResult> Grades(string? sectionCode, CancellationToken token)
        => View(await Build(sectionCode, token));

    [HttpGet]
    public async Task<IActionResult> ExportClasses(string? search, string? facultyCode, string? semester, string? courseCode, string? status, CancellationToken token)
    {
        var model = await Build(null, token);
        var rows = model.ClassRows.Where(x =>
            (string.IsNullOrWhiteSpace(search) || x.Section.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(facultyCode) || x.Section.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(semester) || x.Section.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(courseCode) || x.Section.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(status) || x.Section.Status.ToString().Equals(status, StringComparison.OrdinalIgnoreCase)));
        var csv = new StringBuilder("Class Code,Course,Lecturer,Day,Periods,Room,Enrollment,Class Status,Finalized Sessions,Total Sessions,Grade Status\r\n");
        foreach (var row in rows) csv.AppendLine(string.Join(',', new[] { row.Section.SectionCode, row.CourseName, row.FacultyName,
            row.Section.DayOfWeek.ToString(), $"{row.Section.StartPeriod}-{row.Section.EndPeriod}", row.Section.Room,
            row.StudentCount.ToString(), StatusText(row.Section.Status), row.ClosedSessions.ToString(), row.TotalSessions.ToString(), row.GradeStatus }.Select(Escape)));
        return Csv(csv, "lop-hoc-phan.csv");
    }

    [HttpGet]
    public async Task<IActionResult> ExportAttendance(string sectionCode, CancellationToken token)
    {
        var model = await Build(sectionCode, token);
        if (model.Selected is null || !model.Selected.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)) return NotFound();
        var csv = new StringBuilder("Student ID,Full Name,Present,Late,Excused Absence,Unexcused Absence,Absence Rate,Eligible for Exam\r\n");
        foreach (var row in model.Students) csv.AppendLine(string.Join(',', new[] { row.Student.StudentCode, row.Student.FullName,
            row.Present.ToString(), row.Late.ToString(), row.Excused.ToString(), row.Absent.ToString(),
            row.AbsenceRate.ToString(CultureInfo.InvariantCulture), row.AbsenceRate > ExamAbsenceThresholdPercent ? "Insufficient" : "Enough" }.Select(Escape)));
        return Csv(csv, $"chuyen-can-{sectionCode}.csv");
    }

    [HttpGet]
    public async Task<IActionResult> ExportPendingGrades(CancellationToken token)
    {
        var model = await Build(null, token);
        var csv = new StringBuilder("Class Code,Lecturer,Entered,Total Students,Progress,Status\r\n");
        foreach (var row in model.PendingGrades)
            csv.AppendLine(string.Join(',', new[] { row.Section.SectionCode, row.FacultyName, row.EnteredCount.ToString(),
                row.StudentCount.ToString(), row.StudentCount == 0 ? "0%" : $"{Math.Round(row.EnteredCount * 100m / row.StudentCount, 1)}%", row.GradeStatus }.Select(Escape)));
        return Csv(csv, "lop-chua-khoa-diem.csv");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeStatus(string sectionCode, SectionStatus status, CancellationToken token)
    {
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return NotFound();
        var before = section.Status;
        var result = await classSectionService.UpdateStatus(sectionCode, status, token);
        if (result.IsSuccess)
        {
            await Audit("Change class status", "ClassSection", sectionCode, $"{StatusText(before)} → {StatusText(status)}", "INFO", token);
            TempData["Success"] = result.Message;
        }
        else TempData["Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeAttendance(string sectionCode, int sessionNo, string studentCode,
        AttendanceStatus status, string reason, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reason)) { TempData["Error"] = "A reason for the attendance change is required."; return RedirectToAction(nameof(Attendance), new { sectionCode }); }
        if (!Enum.IsDefined(status)) return BadRequest();
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return NotFound();
        var enrollment = (await enrollments.GetAll(token)).FirstOrDefault(x => x.Status == EnrollmentStatus.Registered &&
            x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase) && Belongs(x, section));
        if (enrollment is null) return NotFound();
        var record = (await attendance.GetAllAsync(token)).FirstOrDefault(x => x.EnrollmentId == enrollment.Id && x.SessionNo == sessionNo);
        if (record is null) return NotFound();
        var before = record.Status;
        await attendance.OverrideStatusAsync(enrollment.Id, sessionNo, status, token);
        await Audit("Adjust attendance", "AttendanceRecord", sectionCode,
            $"Class {sectionCode}, sessions {sessionNo}, MSSV {studentCode}: {AttendanceText(before)} → {AttendanceText(status)}. Reason: {reason.Trim()}", "HIGH", token);
        TempData["Success"] = "Attendance adjusted.";
        return RedirectToAction(nameof(Attendance), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LockGrades(string sectionCode, CancellationToken token)
    {
        if (!(await sections.GetAllAsync(token)).Any(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))) return NotFound();
        try
        {
            var affected = await gradeService.LockGrades(sectionCode, token, allowIncomplete: true);
            await Audit("Lock class grades", "ClassSection", sectionCode,
                $"Lock the grade sheet and recalculate Cpa, CumulativeCredits for {affected.Count} students.", "HIGH", token);
            TempData["Success"] = "Class grades locked.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Grades), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlockGrades(string sectionCode, string reason, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reason)) { TempData["Error"] = "A reason for unlocking grades is required."; return RedirectToAction(nameof(Grades), new { sectionCode }); }
        var selected = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (selected is null) return NotFound();
        if (!await gradeService.IsLocked(sectionCode, token)) { TempData["Error"] = "Grade sheet not locked."; return RedirectToAction(nameof(Grades), new { sectionCode }); }
        try
        {
            var affected = await gradeService.UnlockGrades(sectionCode, token);
            await auditLogs.AddAsync(new AuditLog { Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
                Timestamp = DateTime.Now, Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin",
                Role = "Admin", Action = "Unlock grades", EntityType = "ClassSection", EntityId = sectionCode,
                Details = $"Reason: {reason.Trim()}; recalculate Cpa and CumulativeCredits for {affected.Count} students.",
                Severity = "HIGH", IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown" }, token);
            TempData["Success"] = "Grades unlocked and cumulative GPA recalculated.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Grades), new { sectionCode });
    }

    private async Task<AdminTeachingViewModel> Build(string? sectionCode, CancellationToken token)
    {
        var all = (await sections.GetAllAsync(token)).OrderBy(x => x.SectionCode).ToList();
        var courseRows = await courses.GetAll(token);
        var facultyRows = await faculties.GetAllAsync(token);
        var registrations = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var studentRows = await students.GetAll(token);
        var attendanceRows = await attendance.GetAllAsync(token);
        var classRows = new List<AdminTeachingClassRow>();
        foreach (var section in all)
        {
            var ids = registrations.Where(x => Belongs(x, section)).Select(x => x.Id).ToHashSet();
            var sessions = attendanceRows.Where(x => ids.Contains(x.EnrollmentId)).GroupBy(x => x.SessionNo).ToList();
            var grades = await gradeService.GetBySection(section.SectionCode, token);
            classRows.Add(new(section, courseRows.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase))?.NameVi ?? section.CourseCode,
                facultyRows.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? section.FacultyCode,
                ids.Count, sessions.Count(x => x.Any(y => y.IsLocked)), sessions.Count,
                grades.Count == 0 ? "Not entered" : grades.All(x => x.IsLocked) ? "Locked" : "Draft", grades.Count));
        }
        var selected = string.IsNullOrWhiteSpace(sectionCode) ? all.FirstOrDefault() : all.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var roster = new List<AdminTeachingStudentRow>();
        var sessionRows = new List<AdminTeachingSessionRow>();
        var attendanceEdits = new List<AdminTeachingAttendanceEdit>();
        if (selected is not null)
        {
            var classEnrollments = registrations.Where(x => Belongs(x, selected)).ToList();
            var gradeLookup = (await gradeService.GetBySection(selected.SectionCode, token)).GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.Last());
            var ids = classEnrollments.Select(x => x.Id).ToHashSet();
            var classRecords = attendanceRows.Where(x => ids.Contains(x.EnrollmentId)).GroupBy(x => (x.EnrollmentId, x.SessionNo)).Select(x => x.Last()).ToList();
            sessionRows = classRecords.GroupBy(x => x.SessionNo).OrderBy(x => x.Key).Select(x => new AdminTeachingSessionRow(x.Key, x.Count(), x.Any(y => y.IsLocked))).ToList();
            attendanceEdits = classRecords.Select(record =>
            {
                var enrollment = classEnrollments.First(x => x.Id == record.EnrollmentId);
                var student = studentRows.FirstOrDefault(x => x.StudentCode.Equals(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase));
                return new AdminTeachingAttendanceEdit(record.SessionNo, enrollment.StudentCode, student?.FullName ?? enrollment.StudentCode,
                    record.Status, record.IsLocked, record.Source);
            }).OrderBy(x => x.SessionNo).ThenBy(x => x.StudentCode).ToList();
            foreach (var enrollment in classEnrollments.GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).OrderBy(x => x.StudentCode))
            {
                var student = studentRows.FirstOrDefault(x => x.StudentCode.Equals(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase)) ?? new MANAGERMENT_STUDENT_SIMS.Models.Student { StudentCode = enrollment.StudentCode, FullName = enrollment.StudentCode };
                var own = classRecords.Where(x => x.EnrollmentId == enrollment.Id).ToList();
                gradeLookup.TryGetValue(enrollment.Id, out var grade);
                roster.Add(new(student, own.Count(x => x.Status == AttendanceStatus.Present), own.Count(x => x.Status == AttendanceStatus.Late),
                    own.Count(x => x.Status == AttendanceStatus.Excused), own.Count(x => x.Status == AttendanceStatus.Absent),
                    own.Count == 0 ? 0 : Math.Round(own.Count(x => x.Status is AttendanceStatus.Absent or AttendanceStatus.Excused) * 100m / own.Count, 1), grade));
            }
        }
        return new AdminTeachingViewModel { Classes = all, Selected = selected, Courses = courseRows, Faculties = facultyRows,
            Semesters = all.Select(x => x.SemesterName).Distinct().OrderBy(x => x).ToList(), ClassRows = classRows,
            Students = roster, Sessions = sessionRows, AttendanceEdits = attendanceEdits, GradeStatus = selected is null ? "" : classRows.First(x => x.Section.Id == selected.Id).GradeStatus,
            EnteredCount = roster.Count(x => x.Grade is not null), PendingGrades = classRows.Where(x => x.GradeStatus != "Locked").ToList() };
    }

    private static AdminTeachingViewModel WithFilters(AdminTeachingViewModel model, IReadOnlyList<AdminTeachingClassRow> rows,
        string? search, string? facultyCode, string? semester, string? courseCode, string? status) => new()
    { Classes = model.Classes, Selected = model.Selected, Semesters = model.Semesters, Courses = model.Courses,
        Faculties = model.Faculties, ClassRows = rows, Students = model.Students, Sessions = model.Sessions, AttendanceEdits = model.AttendanceEdits,
        Search = search ?? "", FacultyCode = facultyCode ?? "", Semester = semester ?? "", CourseCode = courseCode ?? "", Status = status ?? "",
        GradeStatus = model.GradeStatus, EnteredCount = model.EnteredCount, PendingGrades = model.PendingGrades };
    private Task Audit(string action, string entityType, string entityId, string details, string severity, CancellationToken token)
        => auditLogs.AddAsync(new AuditLog { Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
            Timestamp = DateTime.Now, Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin",
            Role = "Admin", Action = action, EntityType = entityType, EntityId = entityId, Details = details,
            Severity = severity, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown" }, token);
    private static string StatusText(SectionStatus status) => status switch { SectionStatus.Open => "Open", SectionStatus.Closed => "Close", SectionStatus.Cancelled => "Cancel", _ => status.ToString() };
    private static string AttendanceText(AttendanceStatus status) => status switch { AttendanceStatus.Present => "Present", AttendanceStatus.Late => "Late", AttendanceStatus.Excused => "Excused absence", _ => "Unexcused" };
    private static bool Belongs(Enrollment enrollment, ClassSection section) => enrollment.SectionId == section.Id || enrollment.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase);
    private FileContentResult Csv(StringBuilder content, string name) => File(CsvExport.Utf8WithBom(content.ToString()), "text/csv; charset=utf-8", name);
    private static string Escape(string value) => value.ContainsAny([',', '"', '\r', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
