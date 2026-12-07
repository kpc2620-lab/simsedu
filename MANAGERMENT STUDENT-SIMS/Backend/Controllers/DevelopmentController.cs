using MANAGERMENT_STUDENT_SIMS.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Controllers;

[Authorize]
[AdminReadOnly]
public sealed class DevelopmentController : Controller
{
    [Authorize(Roles = "Admin")]
    public IActionResult Permissions() => Development("Permission Matrix");

    [Authorize(Roles = "Admin")]
    public IActionResult AuditLogs() => Development("System Log (Audit Log)");

    [Authorize(Roles = "Admin")]
    public IActionResult Reports() => Development("Reports");

    [Authorize(Roles = "Student,Admin")]
    public IActionResult StudentRegistration() => Development("Course Registration");

    [Authorize(Roles = "Student,Admin")]
    public IActionResult StudentSchedule() => Development("Weekly Timetable");

    [Authorize(Roles = "Student,Admin")]
    public IActionResult StudentResults() => Development("Academic Results & GPA");

    [Authorize(Roles = "Admin")]
    public IActionResult TeacherSections() => RedirectToAction("Index", "Teaching", new { area = "Admin" });

    [Authorize(Roles = "Admin")]
    public IActionResult TeacherAttendance() => RedirectToAction("Attendance", "Teaching", new { area = "Admin" });

    [Authorize(Roles = "Admin")]
    public IActionResult TeacherGrades() => RedirectToAction("Grades", "Teaching", new { area = "Admin" });

    [Authorize(Roles = "Admin")]
    public IActionResult AdminStudentSchedule() => Development("Weekly Timetable");

    [Authorize(Roles = "Admin")]
    public IActionResult AdminStudentResults() => Development("Academic Results & GPA");

    private IActionResult Development(string feature)
    {
        ViewData["Title"] = feature;
        ViewData["Subtitle"] = "This feature is being finished";
        return View("Index", feature);
    }
}
