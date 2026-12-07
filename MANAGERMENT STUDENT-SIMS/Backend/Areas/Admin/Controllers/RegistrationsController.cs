using System.Security.Claims;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Globalization;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class RegistrationsController(
    EnrollmentService enrollmentService,
    IEnrollmentContext enrollmentContext,
    IStudentContext studentContext,
    ICourseContext courseContext,
    ClassSectionContextCsv sectionContext,
    FacultyContextCsv facultyContext,
    IRegistrationPeriodContext registrationPeriods,
    INotificationContext notifications,
    IUserRepository users,
    ClassSectionService classSectionService,
    SemesterService semesterService,
    IAuditLogRepository auditLogs,
    IAuditLogService auditLogService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? day, string? studentCode, string? semester, CancellationToken token)
        => View(await BuildIndexModel(search, day, studentCode, token, semester));

    private async Task<AdminRegistrationViewModel> BuildIndexModel(string? search, int? day, string? studentCode, CancellationToken token, string? requestedSemester = null)
    {
        var sections = await sectionContext.GetAllAsync(token);
        var courses = await courseContext.GetAll(token);
        var faculties = await facultyContext.GetAllAsync(token);
        var students = await studentContext.GetAll(token);
        var enrollments = await enrollmentContext.GetAll(token);
        // Semester choices come from Semester Management (plus names already used by classes).
        var semesterOptions = await semesterService.GetSelectableNamesAsync(token);
        var semester = semesterOptions.FirstOrDefault(x => x.Equals(requestedSemester?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (await semesterService.GetCurrentAsync(token))?.Name
            ?? semesterOptions.FirstOrDefault()
            ?? string.Empty;
        var open = sections.Where(x => x.Status == SectionStatus.Open && x.SemesterName == semester);
        var rows = open.Select(section =>
        {
            var course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)) ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode };
            var registered = enrollments.Where(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
            return new AdminRegistrationRow
            {
                Section = section,
                Course = course,
                FacultyName = faculties.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? section.FacultyCode,
                Enrollments = registered.Select(e => new RegisteredStudentRow { Enrollment = e, Student = students.FirstOrDefault(s => s.StudentCode.Equals(e.StudentCode, StringComparison.OrdinalIgnoreCase)) ?? new MANAGERMENT_STUDENT_SIMS.Models.Student { StudentCode = e.StudentCode, FullName = e.StudentCode } }).OrderBy(x => x.Student.FullName).ToList()
            };
        }).Where(x => (!day.HasValue || x.Section.DayOfWeek == day) && (string.IsNullOrWhiteSpace(search) || x.Section.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase) || x.Course.CourseCode.Contains(search, StringComparison.OrdinalIgnoreCase) || x.Course.NameVi.Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();

        var selectedStudent = string.IsNullOrWhiteSpace(studentCode) ? null : students.FirstOrDefault(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase));
        var studentEnrollments = selectedStudent is null ? [] : enrollments.Where(x => x.Status == EnrollmentStatus.Registered && x.StudentCode.Equals(selectedStudent.StudentCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var selectedRows = open.Where(x => studentEnrollments.Any(e => e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)))
            .Select(section => new AdminRegistrationRow { Section = section, Course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)) ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode }, Enrollments = studentEnrollments.Where(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)).Select(x => new RegisteredStudentRow { Enrollment = x, Student = selectedStudent! }).ToList() }).ToList();
        var recent = (await auditLogs.GetAllAsync(token)).Where(x => x.EntityType == "Enrollment").OrderByDescending(x => x.Timestamp).Take(10).ToList();
        var period = (await registrationPeriods.GetAll(token)).FirstOrDefault(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase));
        return new AdminRegistrationViewModel
        {
            Semester = semester, Search = search ?? string.Empty, Day = day, StudentCode = studentCode ?? string.Empty,
            Sections = rows, AllSections = sections, SelectedStudent = selectedStudent, StudentRegistrations = selectedRows,
            TotalCredits = selectedRows.Select(x => x.Course.CourseCode).Distinct(StringComparer.OrdinalIgnoreCase).Sum(code => selectedRows.First(x => x.Course.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase)).Course.TotalCredits),
            RecentLogs = recent, Period = period, Faculties = faculties.OrderBy(x => x.FullName).ToList(), Courses = courses.OrderBy(x => x.NameVi).ToList(),
            Students = students, Rooms = sections.Select(x => x.Room).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            Semesters = semesterOptions,
            NextCodes = courses.ToDictionary(x => x.CourseCode, x => $"{x.CourseCode}.{(sections.Where(s => s.CourseCode.Equals(x.CourseCode, StringComparison.OrdinalIgnoreCase)).Select(s => int.TryParse(s.SectionCode.Split('.').LastOrDefault(), out var n) ? n : 0).DefaultIfEmpty().Max() + 1):D2}", StringComparer.OrdinalIgnoreCase),
            UnderCapacity = rows.Where(x => x.Enrollments.Count < x.Section.MinCapacity).OrderBy(x => x.Enrollments.Count).ToList()
        };
    }

    [HttpGet]
    public async Task<IActionResult> Live(string? search, int? day, string? semester, CancellationToken token)
    {
        var allSections = await sectionContext.GetAllAsync(token);
        // Same semester rule as Index (requested → current → first), so live refreshes never show another
        // semester's numbers (this used to be a hard-coded "Học kỳ 1 - 2024-2025").
        var options = await semesterService.GetSelectableNamesAsync(token);
        semester = options.FirstOrDefault(x => x.Equals(semester?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (await semesterService.GetCurrentAsync(token))?.Name
            ?? options.FirstOrDefault()
            ?? string.Empty;
        var courses = await courseContext.GetAll(token);
        var sections = allSections.Where(x => x.Status == SectionStatus.Open && x.SemesterName == semester && (!day.HasValue || x.DayOfWeek == day)
            && (string.IsNullOrWhiteSpace(search) || x.SectionCode.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.CourseCode.Contains(search, StringComparison.OrdinalIgnoreCase)
                || courses.Any(c => c.CourseCode.Equals(x.CourseCode, StringComparison.OrdinalIgnoreCase) && c.NameVi.Contains(search, StringComparison.OrdinalIgnoreCase)))).ToList();
        var enrollments = (await enrollmentContext.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var logs = (await auditLogs.GetAllAsync(token)).Where(x => x.EntityType == "Enrollment").OrderByDescending(x => x.Timestamp).Take(10).ToList();
        var students = await studentContext.GetAll(token);
        var under = sections.Select(x => new { section = x, count = enrollments.Count(e => e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)) })
            .Where(x => x.count < x.section.MinCapacity).ToList();
        return Json(new
        {
            openSections = sections.Count,
            registrations = enrollments.Count(e => sections.Any(s => s.SectionCode.Equals(e.SectionCode, StringComparison.OrdinalIgnoreCase))),
            underCapacity = under.Count,
            under = under.Select(x => new { code = x.section.SectionCode, name = courses.FirstOrDefault(c => c.CourseCode.Equals(x.section.CourseCode, StringComparison.OrdinalIgnoreCase))?.NameVi ?? x.section.CourseCode, count = x.count, minimum = x.section.MinCapacity }),
            capacities = sections.Select(x => new { code = x.SectionCode, count = enrollments.Count(e => e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase)), minimum = x.MinCapacity, maximum = x.MaxCapacity }),
            recent = logs.Select(x => new { action = ActionText(x.Action), description = EnrollmentDescription(x.EntityId, students, allSections, courses), time = RelativeTime(x.Timestamp), username = x.Username })
        });
    }

    public static string ActionText(string action) => action switch
    {
        "RegisterCourse" or "AdminRegister" => "registered",
        "Cancel" or "AdminCancelRegistration" => "cancel registration",
        "Assign" => "assigned to class",
        "ForceRegister" => "forced registration",
        _ => action
    };

    public static string RelativeTime(DateTime timestamp)
    {
        var age = DateTime.Now - timestamp;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} minutes ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} hours ago";
        if (age.TotalDays <= 30) return $"{(int)age.TotalDays} days ago";
        return timestamp.ToString("dd/MM/yyyy");
    }

    public static string EnrollmentDescription(string entityId, IReadOnlyList<MANAGERMENT_STUDENT_SIMS.Models.Student> students, IReadOnlyList<ClassSection> sections, IReadOnlyList<Course> courses)
    {
        var parts = (entityId ?? string.Empty).Split(':', 2);
        if (parts.Length != 2) return entityId ?? string.Empty;
        var student = students.FirstOrDefault(x => x.StudentCode.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
        var section = sections.FirstOrDefault(x => x.SectionCode.Equals(parts[1], StringComparison.OrdinalIgnoreCase));
        var course = section is null ? null : courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase));
        return $"{student?.FullName ?? parts[0]} ({parts[0]}) · {course?.NameVi ?? parts[1]} ({parts[1]})";
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSection(ClassSection section, CancellationToken token)
    {
        var result = await classSectionService.CreateSection(section, courseContext, token);
        await Audit(result.IsSuccess ? "CreateSection" : "CreateSectionRejected", section.SectionCode,
            $"{section.CourseCode}; {section.SemesterName}; {result.Message}", result.IsSuccess ? "INFO" : "WARNING", token, "ClassSection");
        // Open the semester of the new class so it is visible in the list right away.
        if (result.IsSuccess) { TempData["Success"] = result.Message; return RedirectToAction(nameof(Index), new { semester = section.SemesterName }); }
        var parts = result.Message.Split(':', 2);
        var field = parts[0] switch { "Class code" => nameof(section.SectionCode), "Course" => nameof(section.CourseCode), "Lecturer" => nameof(section.FacultyCode), "Semester" => nameof(section.SemesterName), "Room" => nameof(section.Room), "Day" => nameof(section.DayOfWeek), "Start period" => nameof(section.StartPeriod), "End period" => nameof(section.EndPeriod), "Minimum" => nameof(section.MinCapacity), "Maximum" => nameof(section.MaxCapacity), _ => string.Empty };
        ModelState.AddModelError(field, parts.Length == 2 ? parts[1].Trim() : result.Message);
        var model = await BuildIndexModel(null, null, null, token);
        model.SectionDraft = section;
        model.ShowCreate = true;
        return View(nameof(Index), model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSection(string sectionCode, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(sectionCode)) return BadRequest();
        var result = await classSectionService.DeleteSection(sectionCode, token);
        if (result.IsSuccess)
        {
            await Audit("DeleteSection", sectionCode, result.Message, "HIGH", token, "ClassSection");
            TempData["Success"] = result.Message;
        }
        else TempData["Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(string sectionCode, string studentCode, CancellationToken token)
    {
        var result = await enrollmentService.Register(studentCode, sectionCode, false, token);
        await Audit(result.IsSuccess ? "AdminRegister" : "AdminRegisterRejected", $"{studentCode}:{sectionCode}", result.Message,
            result.IsSuccess ? "INFO" : "WARNING", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveSection(string sectionCode, string? reason, CancellationToken token)
    {
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x =>
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return NotFound();
        var count = (await enrollmentContext.GetAll(token)).Count(x => x.Status == EnrollmentStatus.Registered &&
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var result = await classSectionService.ApproveSection(sectionCode, reason, token);
        if (result.IsSuccess)
        {
            var enrollments = (await enrollmentContext.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
            var allUsers = await users.GetAllAsync(token);
            var studentCodes = enrollments.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var recipients = allUsers.Where(x => (x.Role == "Student" && studentCodes.Contains(x.RelatedEntityId)) ||
                (x.Role == "Teacher" && x.RelatedEntityId.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase)));
            foreach (var recipient in recipients)
                await notifications.Add(new Notification
                {
                    UserId = recipient.Id,
                    Type = "ClassApproved",
                    Title = "The class section has been approved",
                    Message = $"Class {sectionCode} has been approved and launched.",
                    LinkUrl = recipient.Role == "Student" ? "/Student/Schedule" : "/Teacher/Sections"
                }, token);
            await Audit("ApproveSection", sectionCode,
                $"Approve class {sectionCode}: {count} students registered, minimum {section.MinCapacity}. Reason: {(string.IsNullOrWhiteSpace(reason) ? "Full" : reason.Trim())}.",
                count < section.MinCapacity ? "WARNING" : "INFO", token, "ClassSection");
            TempData["Success"] = $"Class approved {sectionCode}. {count} registered students will see the class on their timetable.";
        }
        else TempData["Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePeriod(int id, RegistrationPeriodStatus status, string startAt, string endAt, CancellationToken token)
    {
        var period = (await registrationPeriods.GetAll(token)).FirstOrDefault(x => x.Id == id);
        if (period is null) return NotFound();
        if (!DateTime.TryParseExact(startAt, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !DateTime.TryParseExact(endAt, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        { TempData["Error"] = "Date and time must be dd/MM/yyyy HH:mm (24 hours)."; return RedirectToAction(nameof(Index)); }
        if (end <= start) { TempData["Error"] = "The end time must be after the start time."; return RedirectToAction(nameof(Index)); }
        var oldStatus = period.Status; period.Status = status; period.StartAt = start; period.EndAt = end;
        await registrationPeriods.Update(period, token);
        await Audit("UpdateRegistrationPeriod", period.SemesterName, $"Status {oldStatus} → {status}; {start:dd/MM/yyyy HH:mm} - {end:dd/MM/yyyy HH:mm}.", status == RegistrationPeriodStatus.Open ? "INFO" : "WARNING", token, "RegistrationPeriod");
        TempData["Success"] = "School-wide registration period updated.";
        return RedirectToAction(nameof(Index), new { semester = period.SemesterName });
    }

    /// <summary>Creates the registration window for a semester that has none yet (one window per semester).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePeriod(string semesterName, RegistrationPeriodStatus status, string startAt, string endAt, CancellationToken token)
    {
        semesterName = (semesterName ?? string.Empty).Trim();
        if (!(await semesterService.GetSelectableNamesAsync(token)).Contains(semesterName, StringComparer.OrdinalIgnoreCase))
        { TempData["Error"] = "The semester is not in Semester Management."; return RedirectToAction(nameof(Index)); }
        if ((await registrationPeriods.GetAll(token)).Any(x => x.SemesterName.Trim().Equals(semesterName, StringComparison.OrdinalIgnoreCase)))
        { TempData["Error"] = $"Semester {semesterName} already has a registration period."; return RedirectToAction(nameof(Index), new { semester = semesterName }); }
        if (!DateTime.TryParseExact(startAt, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !DateTime.TryParseExact(endAt, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        { TempData["Error"] = "Date and time must be dd/MM/yyyy HH:mm (24 hours)."; return RedirectToAction(nameof(Index), new { semester = semesterName }); }
        if (end <= start) { TempData["Error"] = "The end time must be after the start time."; return RedirectToAction(nameof(Index), new { semester = semesterName }); }
        if (!Enum.IsDefined(status)) return BadRequest();
        try { await registrationPeriods.Add(new RegistrationPeriod { SemesterName = semesterName, StartAt = start, EndAt = end, Status = status }, token); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index), new { semester = semesterName }); }
        await Audit("CreateRegistrationPeriod", semesterName, $"Create registration period {semesterName}: {status}; {start:dd/MM/yyyy HH:mm} - {end:dd/MM/yyyy HH:mm}.", "INFO", token, "RegistrationPeriod");
        TempData["Success"] = status == RegistrationPeriodStatus.Open ? $"Registration period created and opened for {semesterName}." : $"Registration period created for {semesterName}.";
        return RedirectToAction(nameof(Index), new { semester = semesterName });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCapacity(string sectionCode, int minCapacity, int maxCapacity, bool returnToTeaching, CancellationToken token)
    {
        var result = await classSectionService.UpdateCapacity(sectionCode, minCapacity, maxCapacity, token);
        if (result.IsSuccess) await Audit("UpdateCapacity", sectionCode, $"Minimum enrollment {minCapacity}, maximum {maxCapacity}.", "INFO", token, "ClassSection");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return returnToTeaching ? RedirectToAction("Index", "Teaching", new { area = "Admin", sectionCode }) : RedirectToAction(nameof(Index));
    }

    /// <summary>Changes day, periods and room of a class; checks teacher/room clashes and warns about students' timetables.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSchedule(string sectionCode, int dayOfWeek, int startPeriod, int endPeriod, string room, bool confirmStudentConflict, CancellationToken token)
    {
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return NotFound();
        var before = $"Day {DayText(section.DayOfWeek)}, periods {section.StartPeriod}-{section.EndPeriod}, room {section.Room}";
        var result = await classSectionService.UpdateSchedule(sectionCode, dayOfWeek, startPeriod, endPeriod, room, confirmStudentConflict, token);
        if (result.IsSuccess)
            await Audit("UpdateSchedule", section.SectionCode, $"{before} → Day {DayText(dayOfWeek)}, periods {startPeriod}-{endPeriod}, room {room?.Trim()}. {result.Message}",
                confirmStudentConflict ? "WARNING" : "INFO", token, "ClassSection");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { semester = section.SemesterName });
    }

    private static string DayText(int day) => day == 8 ? "CN" : day.ToString(CultureInfo.InvariantCulture);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignFaculty(string sectionCode, string facultyCode, bool confirmConflict, bool returnToTeaching, CancellationToken token)
    {
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return NotFound();
        var oldFaculty = section.FacultyCode;
        var result = await classSectionService.AssignFaculty(sectionCode, facultyCode, confirmConflict, token);
        if (result.IsSuccess) await Audit("AssignFaculty", sectionCode, $"Change lecturer {oldFaculty} → {facultyCode}. {result.Message}", confirmConflict ? "WARNING" : "INFO", token, "ClassSection");
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return returnToTeaching ? RedirectToAction("Index", "Teaching", new { area = "Admin", sectionCode }) : RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string sectionCode, string studentCode, CancellationToken token)
    {
        var result = await enrollmentService.Cancel(studentCode, sectionCode, token);
        await Audit(result.IsSuccess ? "AdminCancelRegistration" : "AdminCancelRejected", $"{studentCode}:{sectionCode}", result.Message, result.IsSuccess ? "WARNING" : "INFO", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForceRegister(string sectionCode, string studentCode, string reason, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reason)) { TempData["Error"] = "A forced registration requires a reason."; return RedirectToAction(nameof(Index), new { studentCode }); }
        var checks = await enrollmentService.CheckEligibility(studentCode, sectionCode, false, token);
        var ignored = checks.Where(x => !x.IsSuccess).Select(x => x.Message).ToList();
        var result = await enrollmentService.ForceRegister(studentCode, sectionCode, token);
        var details = $"Reason: {reason.Trim()}; Skipped rules: {(ignored.Count == 0 ? "None" : string.Join(" | ", ignored))}; {result.Message}";
        await Audit(result.IsSuccess ? "ForceRegister" : "ForceRegisterRejected", $"{studentCode}:{sectionCode}", details, "HIGH", token);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? $"Forced registration done. Skipped: {(ignored.Count == 0 ? "no rule" : string.Join("; ", ignored))}." : result.Message;
        return RedirectToAction(nameof(Index), new { studentCode });
    }

    [HttpGet]
    public async Task<IActionResult> ExportSection(string sectionCode, string? format, CancellationToken token)
    {
        var enrollments = (await enrollmentContext.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var students = (await studentContext.GetAll(token)).ToDictionary(x => x.StudentCode, StringComparer.OrdinalIgnoreCase);
        static string Csv(string value) => value.ContainsAny([',', '"', '\n']) ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            var rows = new List<string[]> { new[] { "Student ID", "Full name", "Major", "Cohort", "Registered at" } };
            foreach (var enrollment in enrollments)
                if (students.TryGetValue(enrollment.StudentCode, out var student))
                    rows.Add([student.StudentCode, student.FullName, student.Major, student.Cohort, enrollment.RegisteredAt.ToString("dd/MM/yyyy HH:mm")]);
            return File(BuildExcel(rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"danh-sach-{sectionCode}.xlsx");
        }
        var csv = new StringBuilder("Student ID,Full Name,Major,Cohort,Registered At\r\n");
        foreach (var enrollment in enrollments) if (students.TryGetValue(enrollment.StudentCode, out var student)) csv.AppendLine(string.Join(',', Csv(student.StudentCode), Csv(student.FullName), Csv(student.Major), Csv(student.Cohort), Csv(enrollment.RegisteredAt.ToString("dd/MM/yyyy HH:mm"))));
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", $"danh-sach-{sectionCode}.csv");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult PdfUnsupported() { TempData["Error"] = "PDF export not supported yet."; return RedirectToAction(nameof(Index)); }

    private static byte[] BuildExcel(IReadOnlyList<string[]> rows)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            static void AddText(ZipArchive zip, string path, string value)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(value);
            }
            AddText(archive, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            AddText(archive, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            AddText(archive, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Student list\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            AddText(archive, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            const string spreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            using var xml = XmlWriter.Create(archive.CreateEntry("xl/worksheets/sheet1.xml").Open(), new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
            xml.WriteStartDocument();
            xml.WriteStartElement("worksheet", spreadsheetNamespace);
            xml.WriteStartElement("sheetData", spreadsheetNamespace);
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                xml.WriteStartElement("row", spreadsheetNamespace); xml.WriteAttributeString("r", (rowIndex + 1).ToString());
                for (var column = 0; column < rows[rowIndex].Length; column++)
                {
                    xml.WriteStartElement("c", spreadsheetNamespace); xml.WriteAttributeString("r", $"{(char)('A' + column)}{rowIndex + 1}"); xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteStartElement("is", spreadsheetNamespace); xml.WriteElementString("t", spreadsheetNamespace, rows[rowIndex][column]); xml.WriteEndElement(); xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndDocument();
        }
        return stream.ToArray();
    }

    private Task Audit(string action, string entityId, string details, string severity, CancellationToken token, string entityType = "Enrollment") => auditLogService.AddAsync(new AuditLog
    {
        Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
        Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin", Action = action,
        EntityType = entityType, EntityId = entityId, Details = details, Severity = severity, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
    }, token);

    public sealed class AdminRegistrationViewModel
    {
        public string Semester { get; init; } = string.Empty; public string Search { get; init; } = string.Empty; public int? Day { get; init; }
        public string StudentCode { get; init; } = string.Empty; public MANAGERMENT_STUDENT_SIMS.Models.Student? SelectedStudent { get; init; }
        public IReadOnlyList<AdminRegistrationRow> Sections { get; init; } = []; public IReadOnlyList<ClassSection> AllSections { get; init; } = []; public IReadOnlyList<AdminRegistrationRow> StudentRegistrations { get; init; } = [];
        public int TotalCredits { get; init; } public IReadOnlyList<AuditLog> RecentLogs { get; init; } = [];
        public RegistrationPeriod? Period { get; init; } public IReadOnlyList<Faculty> Faculties { get; init; } = []; public IReadOnlyList<Course> Courses { get; init; } = [];
        public IReadOnlyList<AdminRegistrationRow> UnderCapacity { get; init; } = [];
        public IReadOnlyList<MANAGERMENT_STUDENT_SIMS.Models.Student> Students { get; init; } = [];
        public IReadOnlyList<string> Rooms { get; init; } = []; public IReadOnlyList<string> Semesters { get; init; } = [];
        public IReadOnlyDictionary<string, string> NextCodes { get; init; } = new Dictionary<string, string>();
        public ClassSection SectionDraft { get; set; } = new(); public bool ShowCreate { get; set; }
    }
    public sealed class AdminRegistrationRow { public ClassSection Section { get; init; } = new(); public Course Course { get; init; } = new(); public string FacultyName { get; init; } = string.Empty; public IReadOnlyList<RegisteredStudentRow> Enrollments { get; init; } = []; }
    public sealed class RegisteredStudentRow { public Enrollment Enrollment { get; init; } = new(); public MANAGERMENT_STUDENT_SIMS.Models.Student Student { get; init; } = new(); }
}
