using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Data;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[RequirePermission("Phân bổ & Gán học phần", "Xem")]
public sealed class SectionsController(
    IClassSectionContext sections,
    ICourseContext courses,
    IEnrollmentContext enrollments,
    StudentService students,
    EnrollmentService enrollmentService,
    ClassSectionService classSectionService,
    IFacultyContext faculties,
    IAuditLogRepository auditLogs,
    IAuditLogService auditLogService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sectionCode, string? search, string? major, string? cohort, CancellationToken cancellationToken)
        => View(await BuildIndex(sectionCode, search, major, cohort, cancellationToken));

    private async Task<SectionAssignmentViewModel> BuildIndex(string? sectionCode, string? search, string? major, string? cohort, CancellationToken cancellationToken)
    {
        var allSections = (await sections.GetAll(cancellationToken)).OrderBy(x => x.SectionCode).ToList();
        var selected = allSections.FirstOrDefault(x => x.SectionCode.Equals(sectionCode ?? string.Empty, StringComparison.OrdinalIgnoreCase)) ?? allSections.FirstOrDefault();
        var allStudents = await students.GetAll(cancellationToken);
        var allCourses = await courses.GetAll(cancellationToken);
        var allFaculties = await faculties.GetAll(cancellationToken);
        var allEnrollments = await enrollments.GetAll(cancellationToken);
        var activeEnrollments = selected is null ? [] : allEnrollments.Where(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(selected.SectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var assignedCodes = activeEnrollments.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<MANAGERMENT_STUDENT_SIMS.Models.Student> filtered = allStudents;
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim(); filtered = filtered.Where(x => x.StudentCode.Contains(term, StringComparison.OrdinalIgnoreCase) || x.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) || x.Email.Contains(term, StringComparison.OrdinalIgnoreCase)); }
        if (!string.IsNullOrWhiteSpace(major)) filtered = filtered.Where(x => x.Major.Equals(major, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(cohort)) filtered = filtered.Where(x => x.Cohort.Equals(cohort, StringComparison.OrdinalIgnoreCase));

        var candidates = new List<StudentEligibilityViewModel>();
        if (selected is not null)
        {
            foreach (var student in filtered.OrderBy(x => x.FullName))
            {
                var results = assignedCodes.Contains(student.StudentCode)
                    ? new List<RuleResult> { RuleResult.Failure("Already registered for this class section.") }
                    : (await enrollmentService.CheckAssignmentEligibility(student.StudentCode, selected.SectionCode, false, cancellationToken)).ToList();
                var overflowResults = assignedCodes.Contains(student.StudentCode)
                    ? results
                    : (await enrollmentService.CheckAssignmentEligibility(student.StudentCode, selected.SectionCode, true, cancellationToken)).ToList();
                candidates.Add(new StudentEligibilityViewModel { Student = student, IsEligible = results.All(x => x.IsSuccess),
                    IsEligibleWithOverflow = overflowResults.All(x => x.IsSuccess),
                    Reasons = results.Where(x => !x.IsSuccess).Select(x => x.Message).Distinct().ToList() });
            }
        }

        var assigned = activeEnrollments.Select(enrollment => (Enrollment: enrollment, Student: allStudents.FirstOrDefault(x => x.StudentCode.Equals(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Student is not null)
            .Select(x => new AssignedStudentViewModel { Enrollment = x.Enrollment, Student = x.Student! })
            .OrderBy(x => x.Student.FullName).ToList();
        var allLogs = await auditLogs.GetAllAsync(cancellationToken);
        var logs = allLogs.Where(x => x.EntityType == "Enrollment").OrderByDescending(x => x.Timestamp).Take(3).ToList();
        return new SectionAssignmentViewModel
        {
            Sections = allSections, Courses = allCourses, Faculties = allFaculties, SelectedSection = selected,
            SelectedCourse = selected is null ? null : allCourses.FirstOrDefault(x => x.CourseCode.Equals(selected.CourseCode, StringComparison.OrdinalIgnoreCase)),
            SelectedFaculty = selected is null ? null : allFaculties.FirstOrDefault(x => x.FacultyCode.Equals(selected.FacultyCode, StringComparison.OrdinalIgnoreCase)),
            Candidates = candidates, AssignedStudents = assigned, RecentLogs = logs,
            BatchLogs = allLogs.Where(x => x.Action is "AssignBatch" or "ImportAssignmentBatch" or "ApproveOverflow")
                .OrderByDescending(x => x.Timestamp).Take(20).ToList(),
            Majors = allStudents.Select(x => x.Major).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            Cohorts = allStudents.Select(x => x.Cohort).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderDescending().ToList(),
            Search = search?.Trim() ?? string.Empty, Major = major ?? string.Empty, Cohort = cohort ?? string.Empty,
            CurrentEnrollment = activeEnrollments.Count
        };
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Phân bổ & Gán học phần", "Thêm mới")]
    public async Task<IActionResult> UpdateCapacity(string sectionCode, int maxCapacity, CancellationToken cancellationToken)
    {
        var section = await sections.GetByCode(sectionCode, cancellationToken);
        if (section is null) return NotFound();
        var result = await classSectionService.UpdateCapacity(sectionCode, section.MinCapacity, maxCapacity, cancellationToken);
        await AuditAsync(result.IsSuccess ? "AssignmentCapacityUpdated" : "AssignmentCapacityRejected", sectionCode,
            $"Maximum capacity {section.MaxCapacity} → {maxCapacity}: {result.Message}", cancellationToken,
            result.IsSuccess ? "INFO" : "WARNING");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Phân bổ & Gán học phần", "Thêm mới")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> ImportList(string sectionCode, IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0 || file.Length > 2_000_000 ||
            !Path.GetExtension(file.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Choose a CSV file up to 2 MB. Excel XLSX is not supported yet.";
            await AuditAsync("ImportAssignmentBatchRejected", sectionCode, "Invalid CSV file or larger than 2 MB.", cancellationToken, "WARNING");
            return RedirectToAction(nameof(Index), new { sectionCode });
        }
        List<(string StudentCode, string SectionCode)> requests;
        try { requests = await ReadAssignments(file, cancellationToken); }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            await AuditAsync("ImportAssignmentBatchRejected", sectionCode, $"Invalid CSV: {ex.Message}", cancellationToken, "WARNING");
            ViewData["ImportErrors"] = ex.Message.Split(" | ", StringSplitOptions.RemoveEmptyEntries);
            return View("Index", await BuildIndex(sectionCode, null, null, null, cancellationToken));
        }
        if (requests.Count == 0 || requests.Count > 500)
        {
            TempData["Error"] = "The list must have 1 to 500 data rows.";
            await AuditAsync("ImportAssignmentBatchRejected", sectionCode, $"Invalid number of CSV rows: {requests.Count}.", cancellationToken, "WARNING");
            return RedirectToAction(nameof(Index), new { sectionCode });
        }
        var result = await enrollmentService.RegisterBatch(requests, false, cancellationToken);
        await AuditAsync(result.IsSuccess ? "ImportAssignmentBatch" : "ImportAssignmentBatchRejected", sectionCode,
            $"Import CSV {requests.Count} rows into {sectionCode}: {result.Message}", cancellationToken, result.IsSuccess ? "INFO" : "WARNING");
        if (result.IsSuccess)
        {
            TempData["Success"] = result.Message;
            return RedirectToAction(nameof(Index), new { sectionCode });
        }
        ViewData["ImportErrors"] = result.Message.Split(" | ", StringSplitOptions.RemoveEmptyEntries);
        return View("Index", await BuildIndex(sectionCode, null, null, null, cancellationToken));
    }

    private static async Task<List<(string StudentCode, string SectionCode)>> ReadAssignments(IFormFile file, CancellationToken token)
    {
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(token);
        var records = CsvCodec.ParseRecords(text).Where(row => row.Any(value => !string.IsNullOrWhiteSpace(value))).ToList();
        var errors = new List<string>();
        if (records.Count == 0) throw new InvalidDataException("The CSV file has no data.");
        var header = records[0].Select(value => value.Trim().TrimStart('\uFEFF')).ToArray();
        if (header.Length != 2 || !(header[0].Equals("MSSV", StringComparison.OrdinalIgnoreCase) || header[0].Equals("StudentId", StringComparison.OrdinalIgnoreCase)) ||
            !(header[1].Equals("MãLớp", StringComparison.OrdinalIgnoreCase) || header[1].Equals("ClassCode", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The first row must be StudentId,ClassCode (or MSSV,MãLớp).");
        var requests = new List<(string StudentCode, string SectionCode)>();
        for (var index = 1; index < records.Count; index++)
        {
            var row = records[index];
            if (row.Count != 2 || string.IsNullOrWhiteSpace(row[0]) || string.IsNullOrWhiteSpace(row[1]))
                errors.Add($"Row {index + 1}: student ID and class code are required.");
            else requests.Add((row[0].Trim(), row[1].Trim()));
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join(" | ", errors));
        return requests;
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Phân bổ & Gán học phần", "Thêm mới")]
    public async Task<IActionResult> Assign(string sectionCode, string[] studentCodes, bool allowCapacityOverflow, CancellationToken cancellationToken)
    {
        if (studentCodes.Length == 0) { TempData["Error"] = "Select at least one student."; return RedirectToAction(nameof(Index), new { sectionCode }); }
        var requests = studentCodes.Select(code => (StudentCode: code.Trim(), SectionCode: sectionCode)).ToList();
        var result = await enrollmentService.RegisterBatch(requests, allowCapacityOverflow, cancellationToken);
        await AuditAsync(result.IsSuccess ? "AssignBatch" : "AssignBatchRejected", sectionCode,
            $"Assign {requests.Count} students into {sectionCode}: {result.Message}; MSSV: {string.Join(", ", requests.Select(x => x.StudentCode))}", cancellationToken,
            result.IsSuccess && allowCapacityOverflow ? "HIGH" : result.IsSuccess ? "INFO" : "WARNING");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? result.Message : "No students assigned. " + result.Message;
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Phân bổ & Gán học phần", "Xóa")]
    public async Task<IActionResult> Cancel(string sectionCode, string studentCode, CancellationToken cancellationToken)
    {
        var result = await enrollmentService.Cancel(studentCode, sectionCode, cancellationToken);
        await AuditAsync(result.IsSuccess ? "Cancel" : "CancelRejected", $"{studentCode}:{sectionCode}", $"Cancel {studentCode} from {sectionCode}: {result.Message}", cancellationToken,
            result.IsSuccess ? "INFO" : "WARNING");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? $"Unassigned {studentCode}." : result.Message;
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequirePermission("Phân bổ & Gán học phần", "Thêm mới")]
    public async Task<IActionResult> ApproveOverflow(string sectionCode, string studentCode, CancellationToken cancellationToken)
    {
        var result = await enrollmentService.ApproveOverflow(studentCode, sectionCode, cancellationToken);
        await AuditAsync(result.IsSuccess ? "ApproveOverflow" : "ApproveOverflowRejected", $"{studentCode}:{sectionCode}",
            result.Message, cancellationToken, result.IsSuccess ? "HIGH" : "WARNING");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { sectionCode });
    }

    private Task AuditAsync(string action, string entityId, string details, CancellationToken token, string severity = "INFO") => auditLogService.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin",
        Action = action, EntityType = "Enrollment", EntityId = entityId, Details = details, Severity = severity,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);
}
