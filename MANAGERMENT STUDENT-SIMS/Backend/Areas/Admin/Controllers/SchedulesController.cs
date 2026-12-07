using System.Globalization;
using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudentModel = MANAGERMENT_STUDENT_SIMS.Models.Student;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin")]
public sealed class SchedulesController(
    ClassSectionContextCsv sectionContext, ICourseContext courseContext, FacultyContextCsv facultyContext,
    IStudentContext studentContext, IEnrollmentContext enrollmentContext,
    ClassSectionService sectionService, IAuditLogService auditLogs, SemesterService semesterService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? kind, string? code, string? room, string? semester, DateTime? week, CancellationToken token)
    {
        var allSections = await sectionContext.GetAllAsync(token);
        var courses = await courseContext.GetAll(token);
        var faculties = await facultyContext.GetAllAsync(token);
        var students = await studentContext.GetAll(token);
        var registrations = (await enrollmentContext.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var semesters = await semesterService.OrderNamesAsync(allSections.Select(x => x.SemesterName), token);
        semester = semesters.Contains(semester ?? string.Empty, StringComparer.OrdinalIgnoreCase) ? semester
            : await semesterService.PickDefaultAsync(semesters, token) ?? string.Empty;
        var semesterSections = allSections.Where(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)).ToList();
        var matches = FindMatches(search, semesterSections, students, faculties);
        if (string.IsNullOrWhiteSpace(code) && matches.Count == 1) { kind = matches[0].kind; code = matches[0].code; }
        kind = (kind ?? string.Empty).ToLowerInvariant();
        var chosen = kind switch
        {
            "class" => semesterSections.Where(x => x.SectionCode.Equals(code, StringComparison.OrdinalIgnoreCase)),
            "student" => semesterSections.Where(x => registrations.Any(e => e.StudentCode.Equals(code, StringComparison.OrdinalIgnoreCase) && e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase))),
            "faculty" => semesterSections.Where(x => x.FacultyCode.Equals(code, StringComparison.OrdinalIgnoreCase)),
            _ => semesterSections.AsEnumerable()
        };
        if (!string.IsNullOrWhiteSpace(room)) chosen = chosen.Where(x => x.Room.Equals(room, StringComparison.OrdinalIgnoreCase));
        var day = (week ?? DateTime.Today).Date;
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        // The grid is one dated week: show only classes that meet that week, so clashes are real ones too.
        var sections = chosen.Where(x => x.Status != SectionStatus.Cancelled && x.RunsInWeek(monday))
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod).ToList();
        var items = sections.Select(section => new ScheduleController.ScheduleItem
        {
            Section = section,
            Course = courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)) ?? new Course { CourseCode = section.CourseCode, NameVi = section.CourseCode },
            FacultyName = faculties.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase))?.FullName ?? section.FacultyCode,
            RegisteredCount = registrations.Count(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase))
        }).ToList();
        var registeredBySection = sections.ToDictionary(
            x => x.SectionCode,
            x => registrations.Where(e => e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<(string Type, string FirstSection, string SecondSection, int DayOfWeek, int StartPeriod, int EndPeriod)>();
        for (var i = 0; i < items.Count; i++)
        for (var j = i + 1; j < items.Count; j++)
        {
            var first = items[i].Section;
            var second = items[j].Section;
            if (first.DayOfWeek != second.DayOfWeek || first.StartPeriod > second.EndPeriod || second.StartPeriod > first.EndPeriod) continue;
            var start = Math.Max(first.StartPeriod, second.StartPeriod);
            var end = Math.Min(first.EndPeriod, second.EndPeriod);
            void Add(string type) => conflicts.Add((type, first.SectionCode, second.SectionCode, first.DayOfWeek, start, end));
            if (first.FacultyCode.Equals(second.FacultyCode, StringComparison.OrdinalIgnoreCase)) Add("Lecturer clash");
            if (first.Room.Equals(second.Room, StringComparison.OrdinalIgnoreCase)) Add("Room clash");
            var sharedStudents = registeredBySection[first.SectionCode].Intersect(registeredBySection[second.SectionCode], StringComparer.OrdinalIgnoreCase).Order().ToList();
            if (sharedStudents.Count > 0) Add($"Student clash: {string.Join(", ", sharedStudents)}");
        }
        foreach (var item in items)
            item.IsConflict = conflicts.Any(x => x.FirstSection.Equals(item.Section.SectionCode, StringComparison.OrdinalIgnoreCase)
                || x.SecondSection.Equals(item.Section.SectionCode, StringComparison.OrdinalIgnoreCase));
        var mostUsedRoom = sections.GroupBy(x => x.Room, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).FirstOrDefault()?.Key ?? "—";
        return View(new AdminScheduleViewModel
        {
            Search = search ?? string.Empty, Kind = kind, Code = code ?? string.Empty, Room = room ?? string.Empty,
            Semester = semester ?? string.Empty, Semesters = semesters, Rooms = semesterSections.Select(x => x.Room).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            WeekStart = monday, Items = items, Matches = matches.Select(x => (x.kind, x.code, x.label)).ToList(),
            MostUsedRoom = mostUsedRoom, ConflictCount = conflicts.Count, Conflicts = conflicts,
            TotalPeriods = items.Sum(x => Math.Max(0, x.Section.EndPeriod - x.Section.StartPeriod + 1)),
            StudentsBySection = sections.ToDictionary(x => x.SectionCode, x => (IReadOnlyList<StudentModel>)students.Where(s => registrations.Any(e => e.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase) && e.StudentCode.Equals(s.StudentCode, StringComparison.OrdinalIgnoreCase))).OrderBy(s => s.StudentCode).ToList(), StringComparer.OrdinalIgnoreCase),
            RoomSections = semesterSections.Where(x => !string.IsNullOrWhiteSpace(room) && x.Room.Equals(room, StringComparison.OrdinalIgnoreCase)).ToList()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Suggest(string query, string? semester, CancellationToken token)
    {
        var sections = (await sectionContext.GetAllAsync(token)).Where(x => string.IsNullOrWhiteSpace(semester) || x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)).ToList();
        var matches = FindMatches(query, sections, await studentContext.GetAll(token), await facultyContext.GetAllAsync(token));
        return Json(matches.Take(12).Select(x => new { kind = x.kind, code = x.code, label = x.label }));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Change(string sectionCode, int dayOfWeek, int startPeriod, int endPeriod, string room, bool confirmStudentConflict, CancellationToken token)
    {
        var old = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (old is null) return NotFound();
        var before = $"day {old.DayOfWeek}, periods {old.StartPeriod}-{old.EndPeriod}, room {old.Room}";
        var result = await sectionService.UpdateSchedule(sectionCode, dayOfWeek, startPeriod, endPeriod, room, confirmStudentConflict, token);
        var severity = result.IsSuccess ? (result.Message.Contains("students have clashes", StringComparison.OrdinalIgnoreCase) ? "HIGH" : "INFO") : "WARNING";
        await auditLogs.AddAsync(new AuditLog
        {
            Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28], Timestamp = DateTime.Now,
            Username = User.FindFirstValue("username") ?? User.Identity?.Name ?? "admin", Role = "Admin",
            Action = result.IsSuccess ? "ChangeSchedule" : "ChangeScheduleRejected", EntityType = "ClassSection", EntityId = sectionCode,
            Details = $"{sectionCode}: {before} → day {dayOfWeek}, periods {startPeriod}-{endPeriod}, room {room}. {result.Message}", Severity = severity,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
        }, token);
        if (!result.IsSuccess && result.Message.StartsWith("WARNING:", StringComparison.Ordinal))
            return Json(new { warning = result.Message });
        if (!result.IsSuccess) return BadRequest(new { error = result.Message });
        return Json(new { success = result.Message });
    }

    [HttpGet]
    public async Task<IActionResult> Export(string? search, string? kind, string? code, string? room, string? semester, CancellationToken token)
    {
        var result = await Index(search, kind, code, room, semester, null, token) as ViewResult;
        if (result?.Model is not AdminScheduleViewModel model) return BadRequest();
        static string Cell(string value)
        {
            value ??= string.Empty;
            if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        var csv = new StringBuilder("Class Code,Course Code,Course Name,Lecturer,Day,Start Period,End Period,Room,Enrollment,Semester\r\n");
        foreach (var item in model.Items)
            csv.AppendLine(string.Join(',', Cell(item.Section.SectionCode), Cell(item.Course.CourseCode), Cell(item.Course.NameVi), Cell(item.FacultyName),
                item.Section.DayOfWeek, item.Section.StartPeriod, item.Section.EndPeriod, Cell(item.Section.Room), item.RegisteredCount, Cell(item.Section.SemesterName)));
        return File(CsvExport.Utf8WithBom(csv.ToString()), "text/csv; charset=utf-8", "thoi-khoa-bieu-admin.csv");
    }

    private static List<(string kind, string code, string label)> FindMatches(string? query, IEnumerable<ClassSection> sections, IEnumerable<StudentModel> students, IEnumerable<Faculty> faculties)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var needle = Normalize(query.Trim());
        var found = sections.Where(x => Normalize(x.SectionCode).Contains(needle)).Select(x => (kind: "class", code: x.SectionCode, label: $"Class · {x.SectionCode}"))
            .Concat(students.Where(x => Normalize(x.StudentCode).Contains(needle) || Normalize(x.FullName).Contains(needle)).Select(x => (kind: "student", code: x.StudentCode, label: $"Student · {x.StudentCode} · {x.FullName}")))
            .Concat(faculties.Where(x => Normalize(x.FacultyCode).Contains(needle) || Normalize(x.FullName).Contains(needle)).Select(x => (kind: "faculty", code: x.FacultyCode, label: $"Lecturer · {x.FacultyCode} · {x.FullName}")));
        return found.DistinctBy(x => (x.kind, x.code)).Take(20).ToList();
    }

    private static string Normalize(string value) => new string(value.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).Replace('đ', 'd').Replace('Đ', 'D').ToUpperInvariant();

    public sealed class AdminScheduleViewModel
    {
        public string Search { get; init; } = "";
        public string Kind { get; init; } = "";
        public string Code { get; init; } = "";
        public string Room { get; init; } = "";
        public string Semester { get; init; } = "";
        public IReadOnlyList<string> Semesters { get; init; } = [];
        public IReadOnlyList<string> Rooms { get; init; } = [];
        public DateTime WeekStart { get; init; }
        public IReadOnlyList<ScheduleController.ScheduleItem> Items { get; init; } = [];
        public IReadOnlyList<(string kind, string code, string label)> Matches { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<StudentModel>> StudentsBySection { get; init; } = new Dictionary<string, IReadOnlyList<StudentModel>>();
        public IReadOnlyList<ClassSection> RoomSections { get; init; } = [];
        public string MostUsedRoom { get; init; } = "—";
        public int ConflictCount { get; init; }
        public IReadOnlyList<(string Type, string FirstSection, string SecondSection, int DayOfWeek, int StartPeriod, int EndPeriod)> Conflicts { get; init; } = [];
        public int TotalPeriods { get; init; }
    }
}
