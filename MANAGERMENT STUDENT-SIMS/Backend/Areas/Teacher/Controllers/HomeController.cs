using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Teacher.Controllers;

[Area("Teacher")]
[Authorize(Roles = "Teacher")]
public sealed class HomeController(
    ClassSectionContextCsv sections, ICourseContext courses, IEnrollmentContext enrollments,
    AttendanceContextCsv attendance, IGradeContext grades, IAssignmentContext assignments,
    ISubmissionContext submissions, ClassReportService classReports) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken token)
    {
        var facultyCode = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(facultyCode)) return Forbid();

        var owned = (await sections.GetAllAsync(token))
            .Where(x => x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod).ThenBy(x => x.SectionCode).ToList();
        var ownedIds = owned.Select(x => x.Id).ToHashSet();
        var ownedCodes = owned.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var courseLookup = (await courses.GetAll(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var registered = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered &&
            (ownedIds.Contains(x.SectionId) || (x.SectionId == 0 && ownedCodes.Contains(x.SectionCode)))).ToList();
        var registrationIds = registered.Select(x => x.Id).ToHashSet();
        var attendanceRecords = (await attendance.GetAllAsync(token)).Where(x => registrationIds.Contains(x.EnrollmentId))
            .GroupBy(x => (x.EnrollmentId, x.SessionNo)).Select(x => x.OrderBy(r => r.Id).Last()).ToList();
        var gradeLookup = (await grades.GetAll(token)).Where(x => registrationIds.Contains(x.EnrollmentId))
            .GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.OrderBy(g => g.Id).Last());

        var pendingSessions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pendingGrades = new List<ClassSection>();
        foreach (var section in owned)
        {
            var members = registered.Where(x => x.SectionId == section.Id ||
                (x.SectionId == 0 && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase))).ToList();
            if (members.Count == 0) continue;
            var memberIds = members.Select(x => x.Id).ToHashSet();
            var nextSession = Enumerable.Range(1, 15).FirstOrDefault(sessionNo =>
                memberIds.Any(id => !attendanceRecords.Any(x => x.EnrollmentId == id && x.SessionNo == sessionNo && x.IsLocked)));
            if (nextSession > 0) pendingSessions[section.SectionCode] = nextSession;
            if (memberIds.Any(id => !gradeLookup.TryGetValue(id, out var grade) || !grade.IsLocked))
                pendingGrades.Add(section);
        }

        var sectionAssignments = (await assignments.GetAll(token)).Where(x => ownedCodes.Contains(x.SectionCode)).ToList();
        var assignmentIds = sectionAssignments.Select(x => x.Id).ToHashSet();
        var allSubmissions = (await submissions.GetAll(token)).Where(x => assignmentIds.Contains(x.AssignmentId)).ToList();
        var pendingAssignments = sectionAssignments.Select(item =>
            (Assignment: item, Pending: allSubmissions.Count(x => x.AssignmentId == item.Id && !x.Score.HasValue)))
            .Where(x => x.Pending > 0).OrderByDescending(x => x.Pending).ThenBy(x => x.Assignment.DueAt).Take(5).ToList();

        var alerts = new List<(MANAGERMENT_STUDENT_SIMS.Models.Student Student, string SectionCode, string Reason)>();
        foreach (var section in owned.Where(x => registered.Any(e => e.SectionId == x.Id ||
            (e.SectionId == 0 && e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)))))
        {
            var report = await classReports.Build(section, token);
            alerts.AddRange(report.AttentionRows.Select(x => (x.Student, section.SectionCode, string.Join("; ", x.Reasons))));
        }
        var attention = alerts.GroupBy(x => x.Student.StudentCode, StringComparer.OrdinalIgnoreCase)
            .Select(x => (Student: x.First().Student, SectionCode: x.First().SectionCode,
                Reasons: string.Join(" · ", x.Select(row => $"{row.SectionCode}: {row.Reason}"))))
            .Take(5).ToList();

        var dayOfWeek = DateTime.Today.DayOfWeek == DayOfWeek.Sunday ? 8 : (int)DateTime.Today.DayOfWeek + 1;
        ViewBag.Courses = courseLookup;
        ViewBag.TodayClasses = owned.Where(x => x.DayOfWeek == dayOfWeek).ToList();
        ViewBag.PendingAttendance = owned.Where(x => pendingSessions.ContainsKey(x.SectionCode)).ToList();
        ViewBag.PendingSessions = pendingSessions;
        ViewBag.PendingGrades = pendingGrades;
        ViewBag.PendingAssignments = pendingAssignments;
        ViewBag.Attention = attention;
        return View(owned);
    }
}
