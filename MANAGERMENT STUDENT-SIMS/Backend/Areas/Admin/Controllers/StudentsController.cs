using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentModel = MANAGERMENT_STUDENT_SIMS.Models.Student;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[RequirePermission("Sinh viên", "Xem")]
public sealed class StudentsController(StudentService students, MajorService majors, IAuditLogService auditLogs, UserService users) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("Sinh viên", "Sửa")]
    public async Task<IActionResult> SetPassword(string studentCode, string? newPassword, string? confirmPassword, CancellationToken cancellationToken)
    {
        if (newPassword != confirmPassword) { TempData["Error"] = "The confirmation password does not match."; return RedirectToAction(nameof(Index)); }
        var (result, user) = await users.SetPasswordForProfile("Student", studentCode, newPassword, cancellationToken);
        // The password itself is never written to the audit log.
        if (result.IsSuccess) await AuditAsync("SetPassword", studentCode, $"Admin set a new password for account {user!.Username}", cancellationToken);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private const int DefaultPageSize = 10;

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? major, string? cohort, string? status, int page = 1, int pageSize = DefaultPageSize, CancellationToken cancellationToken = default)
    {
        var all = await GetAllStudents(cancellationToken);
        var filtered = ApplyFilters(all, search, major, cohort, status).ToList();
        pageSize = pageSize is 10 or 20 or 50 ? pageSize : DefaultPageSize;
        var totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        return View(new StudentListViewModel
        {
            Students = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            StudentCodes = all.Select(x => x.StudentCode).ToList(),
            Majors = await GetFormMajors(all, cancellationToken),
            Cohorts = all.Select(x => x.Cohort).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderDescending().ToList(),
            Statuses = all.Select(x => StatusText(x.AcademicStatus)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            Search = search?.Trim() ?? string.Empty,
            Major = major ?? string.Empty,
            Cohort = cohort ?? string.Empty,
            Status = status ?? string.Empty,
            Page = page,
            PageSize = pageSize,
            TotalItems = filtered.Count,
            TotalPages = totalPages,
            ActiveCount = all.Count(x => x.AcademicStatus == AcademicStatus.Studying),
            WarningCount = all.Count(x => x.AcademicStatus == AcademicStatus.AcademicWarning),
            PausedCount = all.Count(x => x.AcademicStatus is AcademicStatus.Reserved or AcademicStatus.Suspended),
            TotalCount = all.Count,
            AverageCpa = all.Count == 0 ? 0 : Math.Round(all.Average(x => x.Cpa), 2),
            FormMajors = await GetFormMajors(all, cancellationToken),
            FormCohorts = SuggestedCohorts(all)
        });
    }

    // Majors from Major Management, plus any major already written on a student record so old records stay editable.
    private async Task<IReadOnlyList<string>> GetFormMajors(IReadOnlyList<StudentModel> all, CancellationToken token) =>
        (await majors.GetMajorsAsync(token)).Select(x => x.Name.Trim())
            .Concat(all.Select(x => x.Major.Trim()))
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();

    // K(current-6) … K(current+1), plus cohorts already in use; newest first. Other values can still be typed.
    private static IReadOnlyList<string> SuggestedCohorts(IReadOnlyList<StudentModel> all)
    {
        var year = DateTime.Now.Year % 100;
        return Enumerable.Range(year - 6, 8).Where(x => x >= 0).Select(x => $"K{x:00}")
            .Concat(all.Select(x => x.Cohort.Trim().ToUpperInvariant()))
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderDescending().ToList();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("Sinh viên", "Thêm mới")]
    public async Task<IActionResult> Create(StudentFormViewModel model, CancellationToken cancellationToken)
    {
        var all = await GetAllStudents(cancellationToken);
        model.StudentCode = GenerateStudentCode(model.Cohort, all);
        // The login username is always the student ID the server just generated, so the account and the student record
        // can never drift apart (the browser's suggested code is only a preview and is ignored).
        model.Username = model.StudentCode;
        ModelState.Remove(nameof(model.Username));
        ModelState.Remove(nameof(model.StudentCode));
        await ValidateUniqueEmailAsync(model.Email, null, null, cancellationToken);
        if (string.IsNullOrEmpty(model.InitialPassword) || model.InitialPassword.Length < 8) ModelState.AddModelError(nameof(model.InitialPassword), "The initial password must be at least 8 characters.");
        var formMajors = await GetFormMajors(all, cancellationToken);
        if (formMajors.Count == 0)
            ModelState.AddModelError(nameof(model.Major), "No majors yet. Create one in Major Management first.");
        else if (!formMajors.Contains(model.Major?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(model.Major), "The major is not in the major list.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }

        var student = ToStudent(model);
        try { await students.AddStudentWithUser(student, model.Username, model.InitialPassword ?? string.Empty, cancellationToken); }
        catch (InvalidOperationException exception) { TempData["Error"] = exception.Message; return RedirectToAction(nameof(Index)); }
        await AuditAsync("Create", student.Id.ToString(), $"Add student {student.StudentCode} - {student.FullName}; create account {model.Username}", cancellationToken);
        TempData["Success"] = "Student added and account created.";
        TempData["CreatedAccountUsername"] = model.Username;
        TempData["CreatedAccountPassword"] = model.InitialPassword;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("Sinh viên", "Sửa")]
    public async Task<IActionResult> Edit(StudentFormViewModel model, CancellationToken cancellationToken)
    {
        if (!int.TryParse(model.Id, out var id)) return NotFound();
        var existing = (await GetAllStudents(cancellationToken)).FirstOrDefault(x => x.Id == id);
        if (existing is null) return NotFound();
        // Enrollments, payments, submissions and the login account all point at StudentCode.
        // Changing it would orphan them, so a code change is refused while any of them exist.
        if (!string.Equals(model.StudentCode?.Trim(), existing.StudentCode, StringComparison.OrdinalIgnoreCase))
        {
            var references = await students.GetCodeReferences(existing, cancellationToken);
            if (references.Count > 0)
            {
                TempData["Error"] = $"Cannot change the student ID {existing.StudentCode} because related data exists: {string.Join(", ", references)}.";
                return RedirectToAction(nameof(Index));
            }
        }
        await ValidateUniqueCodeAsync(model.StudentCode ?? string.Empty, model.Id, cancellationToken);
        await ValidateUniqueEmailAsync(model.Email, model.Id, existing.StudentCode, cancellationToken);
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }

        var student = ToStudent(model);
        student.Username = existing.Username;
        student.Role = existing.Role;
        student.ClassName = existing.ClassName; // No longer edited on the web; keep any old value in the CSV untouched.
        student.RelatedEntityId = existing.RelatedEntityId;
        student.CumulativeCredits = existing.CumulativeCredits;
        student.Cpa = existing.Cpa;
        await students.UpdateStudent(existing.StudentCode, student, cancellationToken);
        await AuditAsync("Update", student.Id.ToString(), $"Update student {student.StudentCode} - {student.FullName}", cancellationToken);
        TempData["Success"] = "Student updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("Sinh viên", "Xóa")]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var student = int.TryParse(id, out var numericId) ? (await GetAllStudents(cancellationToken)).FirstOrDefault(x => x.Id == numericId) : null;
        if (student is null) return NotFound();
        await students.DeleteStudent(student.StudentCode, cancellationToken);
        await AuditAsync("Delete", id, $"Delete student {student.StudentCode} - {student.FullName} and the linked login account", cancellationToken);
        TempData["Success"] = "Student and linked login account deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [RequirePermission("Sinh viên", "Xuất file")]
    public async Task<IActionResult> Export(string? search, string? major, string? cohort, string? status, CancellationToken cancellationToken)
    {
        var filtered = ApplyFilters(await GetAllStudents(cancellationToken), search, major, cohort, status).ToList();
        var csv = new StringBuilder("Student ID,Full Name,Date of Birth,Gender,Email,Phone,Major,Cohort,Status\r\n");
        foreach (var item in filtered)
        {
            csv.AppendLine(string.Join(',', new[] { item.StudentCode, item.FullName, item.DateOfBirth.ToString("yyyy-MM-dd"), item.Gender, item.Email, item.Phone, item.Major, item.Cohort, StatusText(item.AcademicStatus) }.Select(EscapeCsv)));
        }
        await AuditAsync("Export", string.Empty, $"Export CSV {filtered.Count} students in the current filter", cancellationToken);
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"danh-sach-sinh-vien-{DateTime.Now:yyyyMMdd-HHmm}.csv");
    }

    private async Task ValidateUniqueCodeAsync(string code, string? currentId, CancellationToken cancellationToken)
    {
        var duplicate = (await GetAllStudents(cancellationToken)).Any(x =>
            x.Id.ToString() != currentId && x.StudentCode.Equals(code?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (duplicate) ModelState.AddModelError(nameof(StudentFormViewModel.StudentCode), "The student ID already exists.");
    }

    /// <summary>
    /// Email must be unique across students and login accounts (same rule as Users). Google sign-in and password reset
    /// look accounts up by email, so two people sharing one address would sign in as each other.
    /// <paramref name="ownStudentCode"/> is the student being edited; its own row and linked account are ignored.
    /// </summary>
    private async Task ValidateUniqueEmailAsync(string? email, string? currentId, string? ownStudentCode, CancellationToken cancellationToken)
    {
        var value = email?.Trim();
        if (string.IsNullOrEmpty(value)) return;
        var takenByStudent = (await GetAllStudents(cancellationToken)).Any(x =>
            x.Id.ToString() != currentId && x.Email.Equals(value, StringComparison.OrdinalIgnoreCase));
        var takenByAccount = (await users.GetUsers(cancellationToken)).Any(x =>
            x.Email.Equals(value, StringComparison.OrdinalIgnoreCase)
            && !(ownStudentCode is not null && x.RelatedEntityId.Equals(ownStudentCode, StringComparison.OrdinalIgnoreCase)));
        if (takenByStudent || takenByAccount) ModelState.AddModelError(nameof(StudentFormViewModel.Email), "The email already exists.");
    }

    private Task<IReadOnlyList<StudentModel>> GetAllStudents(CancellationToken cancellationToken) =>
        students.GetStudents(1, int.MaxValue, cancellationToken);

    private static IEnumerable<StudentModel> ApplyFilters(IEnumerable<StudentModel> source, string? search, string? major, string? cohort, string? status)
    {
        var query = source;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.StudentCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Email.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Phone.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(major)) query = query.Where(x => x.Major.Equals(major, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(cohort)) query = query.Where(x => x.Cohort.Equals(cohort, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => StatusText(x.AcademicStatus).Equals(status, StringComparison.OrdinalIgnoreCase));
        return query.OrderBy(x => x.StudentCode);
    }

    private static StudentModel ToStudent(StudentFormViewModel model) => new()
    {
        Id = int.TryParse(model.Id, out var id) ? id : 0,
        StudentCode = model.StudentCode.Trim().ToUpperInvariant(),
        FullName = model.FullName.Trim(),
        DateOfBirth = model.DateOfBirth,
        Gender = model.Gender.Trim(),
        Email = model.Email.Trim().ToLowerInvariant(),
        Phone = model.Phone?.Trim() ?? string.Empty,
        Major = model.Major.Trim(),
        DepartmentName = model.Major.Trim(),
        Cohort = model.Cohort.Trim().ToUpperInvariant(),
        AcademicStatus = ParseAcademicStatus(model.Status)
    };

    private Task AuditAsync(string action, string entityId, string details, CancellationToken cancellationToken) => auditLogs.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
        Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin",
        Role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin",
        Action = action,
        EntityType = "Student",
        EntityId = entityId,
        Details = details,
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, cancellationToken);

    private static string EscapeCsv(string value) => value.ContainsAny([',', '"', '\r', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    public static string StatusText(AcademicStatus status) => status switch { AcademicStatus.Studying => "Studying", AcademicStatus.AcademicWarning => "Academic warning", AcademicStatus.Reserved => "Reserved", AcademicStatus.Graduated => "Graduated", _ => "Suspended" };
    private static AcademicStatus ParseAcademicStatus(string value) => value switch { "Studying" => AcademicStatus.Studying, "Academic warning" => AcademicStatus.AcademicWarning, "Reserved" => AcademicStatus.Reserved, "Graduated" => AcademicStatus.Graduated, _ => AcademicStatus.Suspended };

    private static string GenerateStudentCode(string cohort, IReadOnlyList<StudentModel> students)
    {
        var digits = new string((cohort ?? string.Empty).Where(char.IsDigit).ToArray());
        var year = digits.Length >= 4 ? digits[..4] : digits.Length == 2 ? $"20{digits}" : DateTime.Now.Year.ToString();
        var prefix = $"SV{year}";
        var next = students.Where(x => x.StudentCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => int.TryParse(x.StudentCode[prefix.Length..], out var number) ? number : 0)
            .DefaultIfEmpty().Max() + 1;
        return $"{prefix}{next:000}";
    }
}
