using System.Globalization;
using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin", Policy = "Reports.View")]
public sealed class ReportsController(ReportService reports, IAuditLogService auditLogs) : Controller
{
    public async Task<IActionResult> Index(string? semester, string? department, string? courseCode, string? tab, int page, CancellationToken token)
    {
        ViewData["ReportTab"] = tab is "attendance" or "registrations" ? tab : "academic";
        return View(await reports.GetQualityReport(semester, department, courseCode, page, token));
    }

    [HttpGet, Authorize(Policy = "Reports.Export")]
    public async Task<IActionResult> Export(string? tab, string? semester, string? department, string? courseCode, int page, CancellationToken token)
    {
        if (tab is not (null or "academic" or "attendance" or "registrations")) return BadRequest();
        var data = await reports.GetQualityReport(semester, department, courseCode, page, token);
        static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
        static string Number(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "No data yet";
        var csv = new StringBuilder();
        switch (tab)
        {
            case "attendance":
                csv.AppendLine("Class Code,Course,Present,Late,Excused,Unexcused,Attendance Rate (%)");
                foreach (var row in data.AttendanceBySection) csv.AppendLine($"{Csv(row.SectionCode)},{Csv(row.CourseName)},{row.Present},{row.Late},{row.Excused},{row.Absent},{Number(row.Rate)}");
                break;
            case "registrations":
                csv.AppendLine("Class Code,Course,Registered,Max Capacity,Fill Rate (%)");
                foreach (var row in data.Registrations) csv.AppendLine($"{Csv(row.SectionCode)},{Csv(row.CourseName)},{row.Enrolled},{row.Capacity},{Number(row.FillRate)}");
                break;
            default:
                csv.AppendLine("Metric,Value");
                csv.AppendLine($"Average GPA,{Number(data.AverageGpa)}");
                csv.AppendLine($"On-time graduation (%),{Number(data.OnTimeGraduationRate)}");
                csv.AppendLine($"Credits completed (%),{Number(data.CreditCompletionRate)}");
                csv.AppendLine($"Academic warning,{data.AcademicWarnings}");
                csv.AppendLine();
                csv.AppendLine("GPA Range,Students");
                foreach (var bucket in data.GpaBuckets) csv.AppendLine($"{Csv(bucket.Label)},{bucket.Count}");
                csv.AppendLine();
                csv.AppendLine("Academic Status,Students,Rate (%)");
                foreach (var status in data.Statuses) csv.AppendLine($"{Csv(status.Label)},{status.Count},{Number(status.Percent)}");
                csv.AppendLine();
                csv.AppendLine("Faculty,Classes,Registered,Capacity,Fill Rate (%)");
                foreach (var fill in data.FillByDepartment) csv.AppendLine($"{Csv(fill.Department)},{fill.SectionCount},{fill.Enrolled},{fill.Capacity},{Number(fill.Rate)}");
                csv.AppendLine();
                csv.AppendLine("Faculty/Institute,Total Students,Avg GPA,On Track (%),Warning rate (%),Dropout rate (%),Overall assessment");
                foreach (var row in data.DepartmentsPage) csv.AppendLine($"{Csv(row.Name)},{row.StudentCount},{Number(row.AverageGpa)},{Number(row.StandardPercent)},{Number(row.WarningPercent)},{Number(row.DropoutPercent)},{Csv(row.Evaluation)}");
                break;
        }
        await auditLogs.AddAsync(new AuditLog
        {
            Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
            Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin", Action = "ExportReport",
            EntityType = "Report", EntityId = tab ?? "academic", Severity = "INFO",
            Details = $"Export report: tab={tab ?? "academic"}; semester={data.Semester}; faculty={data.Department}; course={data.CourseCode}; page={data.Page}.",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
        }, token);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"bao-cao-{tab ?? "academic"}-{DateTime.Now:yyyyMMdd}.csv");
    }
}
