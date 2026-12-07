using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

// These thresholds describe the report only; they are not academic regulations.
public sealed class ClassReportService(IEnrollmentContext enrollments, IStudentContext students,
    AttendanceContextCsv attendance, IGradeContext grades, IAssignmentContext assignments,
    ISubmissionContext submissions, ICourseContext courses)
{
    public const decimal PassScore10 = 4.0m;
    public const decimal AbsenceWarningPercent = 20m;
    public const int MissingAssignmentWarningCount = 2;

    public async Task<ClassReportViewModel> Build(ClassSection section, CancellationToken token = default)
    {
        var registrations = (await enrollments.GetAll(token))
            .Where(x => x.Status == EnrollmentStatus.Registered &&
                (x.SectionId == section.Id || (x.SectionId == 0 &&
                    x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase))))
            .GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.OrderByDescending(e => e.RegisteredAt).First())
            .OrderBy(x => x.StudentCode).ToList();
        var codes = registrations.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var studentLookup = (await students.GetAll(token)).Where(x => codes.Contains(x.StudentCode))
            .GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var enrollmentIds = registrations.Select(x => x.Id).ToHashSet();
        var attendanceLookup = (await attendance.GetAllAsync(token))
            .Where(x => enrollmentIds.Contains(x.EnrollmentId))
            .GroupBy(x => (x.EnrollmentId, x.SessionNo))
            .Select(x => x.OrderBy(r => r.Id).Last())
            .GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.ToList());
        var gradeLookup = (await grades.GetBySection(section.SectionCode, token))
            .Where(x => enrollmentIds.Contains(x.EnrollmentId))
            .GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.OrderBy(g => g.Id).Last());
        var classAssignments = (await assignments.GetAll(token))
            .Where(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.DueAt).ThenBy(x => x.Id).ToList();
        var assignmentIds = classAssignments.Select(x => x.Id).ToHashSet();
        var classSubmissions = (await submissions.GetAll(token))
            .Where(x => assignmentIds.Contains(x.AssignmentId) && codes.Contains(x.StudentCode))
            .GroupBy(x => (x.AssignmentId, x.StudentCode.ToUpperInvariant()))
            .Select(x => x.OrderByDescending(s => s.SubmittedAt).ThenByDescending(s => s.Id).First()).ToList();

        var attendanceRows = new List<ClassAttendanceReportRow>();
        var gradeRows = new List<ClassGradeReportRow>();
        var attentionRows = new List<ClassAttentionReportRow>();
        foreach (var registration in registrations)
        {
            if (!studentLookup.TryGetValue(registration.StudentCode, out var student))
                student = new Student { StudentCode = registration.StudentCode, FullName = registration.StudentCode };
            var records = attendanceLookup.GetValueOrDefault(registration.Id) ?? [];
            var present = records.Count(x => x.Status == AttendanceStatus.Present);
            var late = records.Count(x => x.Status == AttendanceStatus.Late);
            var excused = records.Count(x => x.Status == AttendanceStatus.Excused);
            var absent = records.Count(x => x.Status == AttendanceStatus.Absent);
            var absenceRate = records.Count == 0 ? 0 : Math.Round((excused + absent) * 100m / records.Count, 1);
            attendanceRows.Add(new(student, present, late, excused, absent, records.Count, absenceRate));

            gradeLookup.TryGetValue(registration.Id, out var grade);
            gradeRows.Add(new(student, grade?.ScoreTotal10, grade?.LetterGrade ?? string.Empty,
                grade is null ? "No grade yet" : grade.IsLocked ? "Locked" : "Draft"));
            var reasons = new List<string>();
            if (absenceRate > AbsenceWarningPercent)
                reasons.Add($"Absent {absenceRate:0.#}% of {records.Count} sessions with records");
            if (grade is not null && grade.ScoreTotal10 < PassScore10)
                reasons.Add($"Total score {grade.ScoreTotal10:0.##} below {PassScore10:0.0}");
            var submittedIds = classSubmissions.Where(x => x.StudentCode.Equals(registration.StudentCode, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.AssignmentId).ToHashSet();
            var missingCount = classAssignments.Count(x => !submittedIds.Contains(x.Id));
            if (missingCount >= MissingAssignmentWarningCount)
                reasons.Add($"Not submitted {missingCount} assignments");
            if (reasons.Count > 0) attentionRows.Add(new(student, reasons));
        }

        var assignmentRows = classAssignments.Select(item =>
        {
            var own = classSubmissions.Where(x => x.AssignmentId == item.Id).ToList();
            var scored = own.Where(x => x.Score.HasValue).Select(x => x.Score!.Value).ToList();
            return new ClassAssignmentReportRow(item, own.Count, own.Count(x => x.IsLate),
                registrations.Count == 0 ? 0 : Math.Round(own.Count * 100m / registrations.Count, 1),
                scored.Count == 0 ? null : Math.Round(scored.Average(), 2));
        }).ToList();
        var enteredScores = gradeRows.Where(x => x.ScoreTotal10.HasValue).Select(x => x.ScoreTotal10!.Value).ToList();
        var distribution = new Dictionary<string, int>
        {
            ["0–<4"] = enteredScores.Count(x => x < 4),
            ["4–<5"] = enteredScores.Count(x => x >= 4 && x < 5),
            ["5–<7"] = enteredScores.Count(x => x >= 5 && x < 7),
            ["7–<8.5"] = enteredScores.Count(x => x >= 7 && x < 8.5m),
            ["8.5–10"] = enteredScores.Count(x => x >= 8.5m)
        };
        var maxBar = distribution.Values.DefaultIfEmpty().Max();
        var bars = distribution.Select(x =>
        {
            var height = maxBar == 0 ? 0 : Math.Round(x.Value * 100m / maxBar, 1);
            return new ClassGradeDistributionRow(x.Key, x.Value, 100m - height, height);
        }).ToList();
        var course = await courses.GetByCode(section.CourseCode, token);
        return new ClassReportViewModel
        {
            Section = section, CourseName = course?.NameVi ?? section.CourseCode,
            AttendanceRows = attendanceRows, GradeRows = gradeRows, AssignmentRows = assignmentRows,
            AttentionRows = attentionRows, EnteredGradeCount = enteredScores.Count,
            AverageGrade = enteredScores.Count == 0 ? null : Math.Round(enteredScores.Average(), 2),
            HighestGrade = enteredScores.Count == 0 ? null : enteredScores.Max(),
            LowestGrade = enteredScores.Count == 0 ? null : enteredScores.Min(),
            PassRate = enteredScores.Count == 0 ? null : Math.Round(enteredScores.Count(x => x >= PassScore10) * 100m / enteredScores.Count, 1),
            GradeDistribution = bars
        };
    }
}
