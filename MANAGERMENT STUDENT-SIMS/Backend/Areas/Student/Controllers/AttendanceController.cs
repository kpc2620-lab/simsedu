using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student"), Authorize(Roles = "Student")]
public sealed class AttendanceController(
    IEnrollmentContext enrollments, AttendanceContextCsv records, ClassSectionContextCsv sections,
    ICourseContext courses, IAttendanceSessionContext sessions, AttendanceService attendanceService, IAuditLogService auditLogs) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string tab = "code", CancellationToken token = default)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return Forbid();
        var mine = (await enrollments.GetByStudent(studentCode, token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var sectionLookup = (await sections.GetAllAsync(token)).ToDictionary(x => x.SectionCode, StringComparer.OrdinalIgnoreCase);
        var courseLookup = (await courses.GetAll(token)).ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
        var allRecords = await records.GetAllAsync(token);
        var rows = new List<StudentAttendanceClass>();
        foreach (var enrollment in mine)
        {
            if (!sectionLookup.TryGetValue(enrollment.SectionCode, out var section)) continue;
            var history = allRecords.Where(x => x.EnrollmentId == enrollment.Id).OrderByDescending(x => x.SessionNo).ToList();
            courseLookup.TryGetValue(section.CourseCode, out var course);
            rows.Add(new StudentAttendanceClass
            {
                SectionCode = section.SectionCode, CourseName = course?.NameVi ?? section.CourseCode,
                Present = history.Count(x => x.Status == AttendanceStatus.Present),
                Late = history.Count(x => x.Status == AttendanceStatus.Late),
                Excused = history.Count(x => x.Status == AttendanceStatus.Excused),
                Absent = history.Count(x => x.Status == AttendanceStatus.Absent),
                AbsenceRate = history.Count == 0 ? 0 : Math.Round(history.Count(x => x.Status is AttendanceStatus.Absent or AttendanceStatus.Excused) * 100m / history.Count, 1),
                Records = history
            });
        }
        // Sessions may be opened for any numbered lesson, not only lesson one.
        var openSessions = (await sessions.GetAll(token))
            .Where(x => x.ClosedAt is null && x.ExpiresAt > DateTime.Now).ToList();
        rows = rows.Select(row => new StudentAttendanceClass
        {
            SectionCode = row.SectionCode, CourseName = row.CourseName, Present = row.Present,
            Late = row.Late, Excused = row.Excused, Absent = row.Absent, AbsenceRate = row.AbsenceRate,
            Records = row.Records,
            OpenSession = openSessions.Where(x => x.SectionCode.Equals(row.SectionCode, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.OpenedAt).FirstOrDefault()
        }).ToList();
        return View(new StudentAttendanceViewModel { Classes = rows, ActiveTab = tab == "history" ? "history" : "code" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(string sectionCode, int sessionNo, string code, CancellationToken token)
    {
        var studentCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(studentCode)) return Forbid();
        var result = await attendanceService.CheckIn(studentCode, sectionCode, sessionNo, code ?? string.Empty, token);
        await auditLogs.AddAsync(new AuditLog
        {
            Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
            Username = User.FindFirstValue("username") ?? studentCode, Role = "Student",
            Action = result.IsSuccess ? "AttendanceSelfCheckIn" : "AttendanceSelfCheckInRejected",
            EntityType = "AttendanceRecord", EntityId = sectionCode,
            Details = $"{studentCode}, class {sectionCode}, sessions {sessionNo}; {(result.IsSuccess ? "successfully" : "was rejected")}",
            Severity = result.IsSuccess ? "INFO" : "WARNING",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
        }, token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { tab = "code" });
    }
}
