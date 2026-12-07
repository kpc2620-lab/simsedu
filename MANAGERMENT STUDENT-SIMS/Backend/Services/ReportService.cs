using System.Globalization;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class ReportService(IStudentContext students, ICourseContext courses, ClassSectionContextCsv sections,
    IEnrollmentContext enrollments, IRegistrationPeriodContext periods, IAuditLogRepository audits,
    IGradeContext grades, IFacultyContext faculties, AttendanceContextCsv attendance, IConfiguration configuration)
{
    public const int ProgramCredits = 135;

    public async Task<DashboardData> GetDashboard(string displayName, CancellationToken token = default)
    {
        var studentRows = await students.GetAll(token);
        var courseRows = await courses.GetAll(token);
        var sectionRows = await sections.GetAllAsync(token);
        var enrollmentRows = await enrollments.GetAll(token);
        var periodRows = await periods.GetAll(token);
        var open = sectionRows.Where(x => x.Status == SectionStatus.Open).ToList();
        var active = enrollmentRows.Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var openCodes = open.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var openRegistrations = active.Count(x => openCodes.Contains(x.SectionCode));
        var openCapacity = open.Sum(x => Math.Max(0, x.MaxCapacity));
        var studentByCode = studentRows.GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var sectionByCode = sectionRows.GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var courseByCode = courseRows.GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var majors = studentRows.Where(x => !string.IsNullOrWhiteSpace(x.Major))
            .GroupBy(x => x.Major).Select(x => new MajorRow(x.Key, x.Count(), Math.Round(x.Average(s => s.Cpa), 2),
                x.Sum(s => s.CumulativeCredits))).OrderByDescending(x => x.StudentCount).ToList();
        var recentEnrollments = enrollmentRows.OrderByDescending(x => x.RegisteredAt).Take(6).ToList();
        var recentLogs = new PriorityQueue<AuditLog, DateTime>();
        var registrationLogs = new Dictionary<int, AuditLog>();
        await foreach (var log in audits.StreamAsync(token))
        {
            if (recentLogs.Count < 5) recentLogs.Enqueue(log, log.Timestamp);
            else if (log.Timestamp > recentLogs.Peek().Timestamp) { recentLogs.Dequeue(); recentLogs.Enqueue(log, log.Timestamp); }
            if (!new[] { "RegisterCourse", "CancelCourseRegistration", "Assign", "Cancel" }.Contains(log.Action)) continue;
            foreach (var enrollment in recentEnrollments)
            {
                if (!log.EntityId.Contains(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase) &&
                    !log.Details.Contains(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase)) continue;
                if (!log.EntityId.Contains(enrollment.SectionCode, StringComparison.OrdinalIgnoreCase) &&
                    !log.Details.Contains(enrollment.SectionCode, StringComparison.OrdinalIgnoreCase)) continue;
                if (!registrationLogs.TryGetValue(enrollment.Id, out var old) || log.Timestamp > old.Timestamp)
                    registrationLogs[enrollment.Id] = log;
            }
        }
        var recent = recentEnrollments.Select(x =>
        {
            studentByCode.TryGetValue(x.StudentCode, out var student);
            sectionByCode.TryGetValue(x.SectionCode, out var section);
            var course = section is not null && courseByCode.TryGetValue(section.CourseCode, out var found) ? found : null;
            registrationLogs.TryGetValue(x.Id, out var log);
            return new RegistrationRow(student?.FullName ?? x.StudentCode, x.StudentCode, x.SectionCode,
                course?.NameVi ?? section?.CourseCode ?? x.SectionCode, course?.TotalCredits ?? 0,
                log?.Timestamp ?? x.RegisteredAt, log?.Username ?? x.StudentCode,
                EnrollmentService.StatusText(x.Status));
        }).OrderByDescending(x => x.Timestamp).ToList();
        return new DashboardData(displayName, studentRows.Count, open.Count,
            openCapacity == 0 ? 0 : Math.Round(openRegistrations * 100m / openCapacity, 1),
            studentRows.Count(x => x.AcademicStatus == AcademicStatus.AcademicWarning), majors, recent,
            periodRows.OrderBy(x => x.EndAt).ToList(),
            recentLogs.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.Timestamp).ToList());
    }

    public async Task<ReportData> GetReport(string? semester, CancellationToken token = default)
    {
        var studentRows = await students.GetAll(token);
        var sectionRows = await sections.GetAllAsync(token);
        var courseRows = await courses.GetAll(token);
        var enrollmentRows = await enrollments.GetAll(token);
        var semesters = sectionRows.Select(x => x.SemesterName).Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x).ToList();
        semester = semesters.Contains(semester ?? "", StringComparer.OrdinalIgnoreCase) ? semester! : semesters.FirstOrDefault() ?? "";
        var selected = sectionRows.Where(x => x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase)).ToList();
        var active = enrollmentRows.Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var courseByCode = courseRows.GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var capacity = selected.Select(section =>
        {
            courseByCode.TryGetValue(section.CourseCode, out var course);
            var count = active.Count(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase));
            return new CapacityRow(section.SectionCode, course?.NameVi ?? section.CourseCode, section.MaxCapacity, count,
                section.MaxCapacity <= 0 ? 0 : Math.Round(count * 100m / section.MaxCapacity, 1));
        }).OrderByDescending(x => x.FillRate).ToList();
        var majors = studentRows.Where(x => !string.IsNullOrWhiteSpace(x.Major)).GroupBy(x => x.Major)
            .Select(x => new MajorRow(x.Key, x.Count(), Math.Round(x.Average(s => s.Cpa), 2),
                x.Sum(s => s.CumulativeCredits))).OrderByDescending(x => x.StudentCount).ToList();
        var statuses = Enum.GetValues<AcademicStatus>().Select(status =>
            new StatusRow(StatusLabel(status), studentRows.Count(x => x.AcademicStatus == status))).ToList();
        var rawBuckets = new[] { new GpaBucket("Below 1.0", studentRows.Count(x => x.Cpa < 1m), 0),
            new GpaBucket("1.0–<2.0", studentRows.Count(x => x.Cpa >= 1m && x.Cpa < 2m), 0),
            new GpaBucket("2.0–<2.5", studentRows.Count(x => x.Cpa >= 2m && x.Cpa < 2.5m), 0),
            new GpaBucket("2.5–<3.2", studentRows.Count(x => x.Cpa >= 2.5m && x.Cpa < 3.2m), 0),
            new GpaBucket("3.2–<3.6", studentRows.Count(x => x.Cpa >= 3.2m && x.Cpa < 3.6m), 0),
            new GpaBucket("3.6 and above", studentRows.Count(x => x.Cpa >= 3.6m), 0) };
        var maxBucket = Math.Max(1, rawBuckets.Max(x => x.Count));
        var buckets = rawBuckets.Select(x => x with { HeightPercent = Math.Max(4, x.Count * 100m / maxBucket) }).ToList();
        var available = selected.Where(x => x.Status == SectionStatus.Open).ToList();
        var availableCodes = available.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = available.Sum(x => Math.Max(0, x.MaxCapacity));
        return new ReportData(semester, semesters,
            studentRows.Count == 0 ? 0 : Math.Round(studentRows.Average(x => x.Cpa), 2),
            studentRows.Count == 0 ? 0 : Math.Round(studentRows.Sum(x => x.CumulativeCredits) * 100m / (studentRows.Count * ProgramCredits), 1),
            studentRows.Count(x => x.AcademicStatus == AcademicStatus.AcademicWarning),
            places == 0 ? 0 : Math.Round(active.Count(x => availableCodes.Contains(x.SectionCode)) * 100m / places, 1),
            buckets, statuses, majors, capacity);
    }

    public async Task<QualityReportData> GetQualityReport(string? semester, string? department, string? courseCode, int page = 1, CancellationToken token = default)
    {
        var studentRows = await students.GetAll(token);
        var courseRows = await courses.GetAll(token);
        var sectionRows = await sections.GetAllAsync(token);
        var enrollmentRows = await enrollments.GetAll(token);
        var gradeRows = await grades.GetAll(token);
        var facultyRows = await faculties.GetAll(token);
        var attendanceRows = await attendance.GetAllAsync(token);
        var semesters = sectionRows.Select(x => x.SemesterName).Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x).ToList();
        var departments = studentRows.Select(x => string.IsNullOrWhiteSpace(x.DepartmentName) ? x.Major : x.DepartmentName)
            .Concat(facultyRows.Select(x => x.DepartmentName)).Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        semester = semester is null ? semesters.FirstOrDefault() ?? "" :
            semesters.Contains(semester, StringComparer.OrdinalIgnoreCase) ? semester : "";
        department = departments.Contains(department ?? "", StringComparer.OrdinalIgnoreCase) ? department! : "";
        courseCode = courseRows.Any(x => x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase)) ? courseCode! : "";
        var courseMap = courseRows.GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var facultyMap = facultyRows.GroupBy(x => x.FacultyCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var filteredSections = sectionRows.Where(x => (semester.Length == 0 || x.SemesterName.Equals(semester, StringComparison.OrdinalIgnoreCase))
            && (courseCode.Length == 0 || x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase))
            && (department.Length == 0 || facultyMap.TryGetValue(x.FacultyCode, out var faculty)
                && faculty.DepartmentName.Equals(department, StringComparison.OrdinalIgnoreCase))).ToList();
        var sectionCodes = filteredSections.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var academicEnrollments = enrollmentRows.Where(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.Completed) && sectionCodes.Contains(x.SectionCode)).ToList();
        var studentCodes = academicEnrollments.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var population = studentRows.Where(x => (department.Length == 0 || (string.IsNullOrWhiteSpace(x.DepartmentName) ? x.Major : x.DepartmentName)
                .Equals(department, StringComparison.OrdinalIgnoreCase))
            && ((semester.Length == 0 && courseCode.Length == 0) || studentCodes.Contains(x.StudentCode))).ToList();
        var gpaStudents = population.Where(x => x.Cpa is >= 0 and <= 4).ToList();
        var warningGpa = configuration.GetValue("Report:AcademicWarningGpa", 2.0m);
        var passScore = configuration.GetValue("Report:CoursePassScore10", 4.0m);
        var excellentGpa = configuration.GetValue("Report:ExcellentGpa", 3.2m);
        var goodGpa = configuration.GetValue("Report:GoodGpa", 2.5m);
        var warnings = population.Count(x => x.AcademicStatus == AcademicStatus.AcademicWarning || x.Cpa < warningGpa);
        var warningPercent = population.Count == 0 ? (decimal?)null : Math.Round(warnings * 100m / population.Count, 1);
        var averageGpa = gpaStudents.Count == 0 ? (decimal?)null : Math.Round(gpaStudents.Average(x => x.Cpa), 2);
        var sortedGpa = gpaStudents.Select(x => x.Cpa).Order().ToList();
        decimal? median = sortedGpa.Count == 0 ? null : sortedGpa.Count % 2 == 1
            ? sortedGpa[sortedGpa.Count / 2] : (sortedGpa[sortedGpa.Count / 2 - 1] + sortedGpa[sortedGpa.Count / 2]) / 2m;
        decimal? deviation = averageGpa is null ? null : Math.Round((decimal)Math.Sqrt((double)gpaStudents.Average(x => (x.Cpa - averageGpa.Value) * (x.Cpa - averageGpa.Value))), 2);
        var rawBuckets = new[] { new QualityGpaBucket("< 2.0", gpaStudents.Count(x => x.Cpa < 2m), 0),
            new QualityGpaBucket("2.0–2.49", gpaStudents.Count(x => x.Cpa >= 2m && x.Cpa < 2.5m), 0),
            new QualityGpaBucket("2.5–3.19", gpaStudents.Count(x => x.Cpa >= 2.5m && x.Cpa < 3.2m), 0),
            new QualityGpaBucket("3.2–3.59", gpaStudents.Count(x => x.Cpa >= 3.2m && x.Cpa < 3.6m), 0),
            new QualityGpaBucket("3.6–4.0", gpaStudents.Count(x => x.Cpa >= 3.6m && x.Cpa <= 4m), 0) };
        var maxBucket = Math.Max(1, rawBuckets.Max(x => x.Count));
        var buckets = rawBuckets.Select(x => x with { HeightPercent = x.Count * 100m / maxBucket }).ToList();
        var statusRows = new[] { AcademicStatus.Studying, AcademicStatus.Reserved, AcademicStatus.AcademicWarning,
            AcademicStatus.Suspended, AcademicStatus.Graduated }.Select(status => new QualityStatusRow(StatusLabel(status), population.Count(x => x.AcademicStatus == status),
                population.Count == 0 ? 0 : Math.Round(population.Count(x => x.AcademicStatus == status) * 100m / population.Count, 1))).ToList();
        var palette = new[] { "#1e3a8a", "#2563eb", "#f97316", "#94a3b8", "#10b981" };
        var position = 0m;
        var segments = new List<string>();
        for (var index = 0; index < statusRows.Count; index++)
        {
            var next = position + statusRows[index].Percent;
            segments.Add($"{palette[index]} {position.ToString(CultureInfo.InvariantCulture)}% {next.ToString(CultureInfo.InvariantCulture)}%");
            position = next;
        }
        var donutGradient = population.Count == 0 ? "conic-gradient(#e2e8f0 0% 100%)" :
            $"conic-gradient({string.Join(",", segments)})";
        var registered = enrollmentRows.Where(x => x.Status == EnrollmentStatus.Registered && sectionCodes.Contains(x.SectionCode)).ToList();
        var enrolledById = academicEnrollments.ToDictionary(x => x.Id);
        var locked = gradeRows.Where(x => x.IsLocked && enrolledById.ContainsKey(x.EnrollmentId)).ToList();
        var attemptedCredits = academicEnrollments.Sum(x => {
            var section = filteredSections.FirstOrDefault(s => s.SectionCode.Equals(x.SectionCode, StringComparison.OrdinalIgnoreCase));
            return section is not null && courseMap.TryGetValue(section.CourseCode, out var course) ? course.TotalCredits : 0;
        });
        var passedCredits = locked.Where(x => x.ScoreTotal10 >= passScore).Sum(x => {
            var enrollment = enrolledById[x.EnrollmentId];
            var section = filteredSections.FirstOrDefault(s => s.SectionCode.Equals(enrollment.SectionCode, StringComparison.OrdinalIgnoreCase));
            return section is not null && courseMap.TryGetValue(section.CourseCode, out var course) ? course.TotalCredits : 0;
        });
        decimal? creditCompletion = attemptedCredits == 0 || locked.Count == 0 ? null : Math.Round(passedCredits * 100m / attemptedCredits, 1);
        var facultyDepartments = filteredSections.GroupBy(x => facultyMap.TryGetValue(x.FacultyCode, out var faculty) ? faculty.DepartmentName : "Undetermined")
            .Select(group => { var max = group.Sum(x => Math.Max(0, x.MaxCapacity)); var codes = group.Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var count = registered.Count(x => codes.Contains(x.SectionCode));
                return new QualityFillRow(group.Key, group.Count(), count, max, max == 0 ? (decimal?)null : Math.Round(count * 100m / max, 1)); })
            .OrderByDescending(x => x.Rate ?? 0).ToList();
        var byDepartment = population.GroupBy(x => string.IsNullOrWhiteSpace(x.DepartmentName) ? x.Major : x.DepartmentName)
            .Select(group => { var valid = group.Where(x => x.Cpa is >= 0 and <= 4).ToList(); var count = group.Count();
                var avg = valid.Count == 0 ? (decimal?)null : Math.Round(valid.Average(x => x.Cpa), 2);
                var standard = valid.Count == 0 ? (decimal?)null : Math.Round(valid.Count(x => x.Cpa >= warningGpa) * 100m / valid.Count, 1);
                var warning = Math.Round(group.Count(x => x.AcademicStatus == AcademicStatus.AcademicWarning || x.Cpa < warningGpa) * 100m / count, 1);
                var evaluation = avg is null ? "No data yet" : avg >= excellentGpa ? "Excellent" : avg >= goodGpa ? "Good" : "Needs improvement";
                return new QualityDepartmentRow(group.Key, count, avg, standard, warning, null, evaluation); })
            .OrderBy(x => x.Name).ToList();
        var attendanceIds = registered.Select(x => x.Id).ToHashSet();
        var attendanceFiltered = attendanceRows.Where(x => attendanceIds.Contains(x.EnrollmentId)).ToList();
        var attendanceTotal = attendanceFiltered.Count;
        var attended = attendanceFiltered.Count(x => x.Status is AttendanceStatus.Present or AttendanceStatus.Late);
        var attendanceBySection = filteredSections.Select(section =>
        {
            var ids = registered.Where(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet();
            var records = attendanceFiltered.Where(x => ids.Contains(x.EnrollmentId)).ToList();
            var present = records.Count(x => x.Status == AttendanceStatus.Present);
            var late = records.Count(x => x.Status == AttendanceStatus.Late);
            return new QualityAttendanceRow(section.SectionCode, courseMap.TryGetValue(section.CourseCode, out var course) ? course.NameVi : section.CourseCode,
                present, late, records.Count(x => x.Status == AttendanceStatus.Excused), records.Count(x => x.Status == AttendanceStatus.Absent),
                records.Count == 0 ? null : Math.Round((present + late) * 100m / records.Count, 1));
        }).Where(x => x.Present + x.Late + x.Excused + x.Absent > 0).ToList();
        var registrationRows = filteredSections.Select(section => { var count = registered.Count(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase));
            return new QualityRegistrationRow(section.SectionCode, courseMap.TryGetValue(section.CourseCode, out var course) ? course.NameVi : section.CourseCode,
                count, section.MaxCapacity, section.MaxCapacity <= 0 ? null : Math.Round(count * 100m / section.MaxCapacity, 1)); }).ToList();
        page = Math.Clamp(page, 1, Math.Max(1, (byDepartment.Count + 7) / 8));
        return new QualityReportData(DateTime.Now, semester, department, courseCode, semesters, departments, courseRows,
            population.Count, averageGpa, null, creditCompletion, passedCredits, warnings, warningPercent, median, deviation,
            buckets, statusRows, facultyDepartments, byDepartment.Skip((page - 1) * 8).Take(8).ToList(), byDepartment.Count,
            page, attendanceTotal, attended, attendanceTotal == 0 ? null : Math.Round(attended * 100m / attendanceTotal, 1),
            registrationRows, attendanceBySection, warningGpa, passScore, excellentGpa, goodGpa, donutGradient,
            median is null ? null : median < 2m ? 10m : median < 2.5m ? 30m : median < 3.2m ? 50m : median < 3.6m ? 70m : 90m,
            averageGpa is null || deviation is null ? null : Math.Clamp((averageGpa.Value - deviation.Value) * 25m, 0m, 100m),
            deviation is null ? null : Math.Clamp(deviation.Value * 50m, 0m, 100m));
    }

    public sealed record QualityGpaBucket(string Label, int Count, decimal HeightPercent);
    public sealed record QualityStatusRow(string Label, int Count, decimal Percent);
    public sealed record QualityFillRow(string Department, int SectionCount, int Enrolled, int Capacity, decimal? Rate);
    public sealed record QualityDepartmentRow(string Name, int StudentCount, decimal? AverageGpa, decimal? StandardPercent,
        decimal WarningPercent, decimal? DropoutPercent, string Evaluation);
    public sealed record QualityRegistrationRow(string SectionCode, string CourseName, int Enrolled, int Capacity, decimal? FillRate);
    public sealed record QualityAttendanceRow(string SectionCode, string CourseName, int Present, int Late, int Excused, int Absent, decimal? Rate);
    public sealed record QualityReportData(DateTime SyncedAt, string Semester, string Department, string CourseCode,
        IReadOnlyList<string> Semesters, IReadOnlyList<string> Departments, IReadOnlyList<Course> Courses, int StudentCount,
        decimal? AverageGpa, decimal? OnTimeGraduationRate, decimal? CreditCompletionRate, int PassedCredits,
        int AcademicWarnings, decimal? AcademicWarningPercent, decimal? MedianGpa, decimal? StandardDeviation,
        IReadOnlyList<QualityGpaBucket> GpaBuckets, IReadOnlyList<QualityStatusRow> Statuses,
        IReadOnlyList<QualityFillRow> FillByDepartment, IReadOnlyList<QualityDepartmentRow> DepartmentsPage,
        int DepartmentTotal, int Page, int AttendanceTotal, int AttendancePresentOrLate, decimal? AttendanceRate,
        IReadOnlyList<QualityRegistrationRow> Registrations, IReadOnlyList<QualityAttendanceRow> AttendanceBySection,
        decimal WarningGpaThreshold, decimal PassScoreThreshold,
        decimal ExcellentGpaThreshold, decimal GoodGpaThreshold, string DonutGradient, decimal? MedianLeftPercent,
        decimal? DeviationStartPercent, decimal? DeviationWidthPercent);

    private static string StatusLabel(AcademicStatus status) => status switch
    {
        AcademicStatus.Studying => "Studying", AcademicStatus.AcademicWarning => "Academic warning",
        AcademicStatus.Reserved => "Reserved", AcademicStatus.Graduated => "Graduated",
        AcademicStatus.Suspended => "Suspended", _ => status.ToString()
    };

    public sealed record MajorRow(string Name, int StudentCount, decimal AverageCpa, int CumulativeCredits)
    { public decimal BarPercent => Math.Clamp(AverageCpa * 25m, 0, 100); }
    public sealed record RegistrationRow(string StudentName, string StudentCode, string SectionCode,
        string CourseName, int Credits, DateTime Timestamp, string Actor, string Status);
    public sealed record CapacityRow(string SectionCode, string CourseName, int MaxCapacity, int Enrolled, decimal FillRate)
    { public decimal BarPercent => Math.Clamp(FillRate, 0, 100); }
    public sealed record StatusRow(string Name, int Count);
    public sealed record GpaBucket(string Name, int Count, decimal HeightPercent);
    public sealed record DashboardData(string DisplayName, int StudentCount, int OpenSections, decimal FillRate,
        int AcademicWarnings, IReadOnlyList<MajorRow> Majors, IReadOnlyList<RegistrationRow> RecentRegistrations,
        IReadOnlyList<RegistrationPeriod> Periods, IReadOnlyList<AuditLog> RecentLogs);
    public sealed record ReportData(string Semester, IReadOnlyList<string> Semesters, decimal AverageCpa,
        decimal CreditCompletionRate, int AcademicWarnings, decimal FillRate, IReadOnlyList<GpaBucket> GpaDistribution,
        IReadOnlyList<StatusRow> StudyStatuses, IReadOnlyList<MajorRow> Majors, IReadOnlyList<CapacityRow> Sections);
}
