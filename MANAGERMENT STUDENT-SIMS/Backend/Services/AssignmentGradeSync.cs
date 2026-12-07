using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>Progress of one grade component for one student, derived from the assignments linked to it.</summary>
public sealed record ComponentProgress(GradeComponent Component, int Graded, int Total, decimal? Value)
{
    public bool IsComplete => Total > 0 && Graded == Total;
}

/// <summary>One official component value that changed because of a sync (used for the audit log).</summary>
public sealed record GradeSyncChange(int EnrollmentId, string StudentCode, GradeComponent Component, decimal? Before, decimal? After);

public static class GradeComponents
{
    public static readonly GradeComponent[] All =
        [GradeComponent.Attendance, GradeComponent.Practical, GradeComponent.Midterm, GradeComponent.Final];

    public static string Code(GradeComponent component) => component switch
    {
        GradeComponent.Attendance => "CC", GradeComponent.Practical => "TH",
        GradeComponent.Midterm => "GK", GradeComponent.Final => "CK", _ => string.Empty
    };

    public static string Label(GradeComponent component) => component switch
    {
        GradeComponent.Attendance => "Attendance (CC)", GradeComponent.Practical => "Practice/Assignments (TH)",
        GradeComponent.Midterm => "Midterm", GradeComponent.Final => "Final", _ => "None"
    };

    public static decimal Weight(Course course, GradeComponent component) => component switch
    {
        GradeComponent.Attendance => course.WeightAttendance, GradeComponent.Practical => course.WeightPractical,
        GradeComponent.Midterm => course.WeightMidterm, GradeComponent.Final => course.WeightFinal, _ => 0m
    };

    public static decimal Get(GradeRecord grade, GradeComponent component) => component switch
    {
        GradeComponent.Attendance => grade.ScoreAttendance, GradeComponent.Practical => grade.ScorePractical,
        GradeComponent.Midterm => grade.ScoreMidterm, GradeComponent.Final => grade.ScoreFinal, _ => 0m
    };

    public static void Set(GradeRecord grade, GradeComponent component, decimal value)
    {
        switch (component)
        {
            case GradeComponent.Attendance: grade.ScoreAttendance = value; break;
            case GradeComponent.Practical: grade.ScorePractical = value; break;
            case GradeComponent.Midterm: grade.ScoreMidterm = value; break;
            case GradeComponent.Final: grade.ScoreFinal = value; break;
        }
    }

    public static bool IsPending(GradeRecord grade, GradeComponent component) =>
        grade.PendingComponents.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(Code(component), StringComparer.OrdinalIgnoreCase);

    public static void SetPending(GradeRecord grade, GradeComponent component, bool pending)
    {
        var codes = All.Where(c => c == component ? pending : IsPending(grade, c)).Select(Code);
        grade.PendingComponents = string.Join(',', codes);
    }

    /// <summary>The official value of a component, or null when there is no record or it is still pending.</summary>
    public static decimal? Official(GradeRecord? grade, GradeComponent component) =>
        grade is null || IsPending(grade, component) ? null : Get(grade, component);

    /// <summary>
    /// Aggregation rule: each graded score is normalised to the 10-point scale (Score / MaxScore × 10) and the
    /// component value is the plain average over ALL assignments linked to that component. A missing or ungraded
    /// submission is never treated as 0: the component is then incomplete and has no value. No rounding here —
    /// rounding happens only once, in IGradeCalculator.CalculateTotal.
    /// </summary>
    public static ComponentProgress Aggregate(GradeComponent component, IEnumerable<Assignment> linked,
        IEnumerable<Submission> studentSubmissions)
    {
        var assignments = linked.Where(a => a.GradeComponent == component).ToList();
        var subs = studentSubmissions.ToList();
        var normalized = new List<decimal>();
        foreach (var assignment in assignments)
        {
            var graded = subs.FirstOrDefault(s => s.AssignmentId == assignment.Id && s.Score is not null && s.GradedAt is not null);
            if (graded is not null && assignment.MaxScore > 0) normalized.Add(graded.Score!.Value / assignment.MaxScore * 10m);
        }
        var complete = assignments.Count > 0 && normalized.Count == assignments.Count;
        return new ComponentProgress(component, normalized.Count, assignments.Count, complete ? normalized.Average() : null);
    }

    /// <summary>Course weights must each be 0..1 and sum to 1 (100%) before any TOTAL is computed or locked.</summary>
    public static void ValidateWeights(Course course)
    {
        var weights = All.Select(c => Weight(course, c)).ToList();
        if (weights.Any(w => w is < 0 or > 1) || Math.Abs(weights.Sum() - 1m) > 0.0001m)
            throw new InvalidOperationException($"Course {course.CourseCode} has invalid grade weights (they must add up to 100%). Ask the admin to fix the course before computing totals.");
    }

    public static bool HasTotal(GradeRecord grade, Course course) =>
        All.Where(c => Weight(course, c) > 0).All(c => !IsPending(grade, c));

    /// <summary>TOTAL/letter/4-pt always come from IGradeCalculator with the course's real weights; "—" (empty) while a weighted component is pending.</summary>
    public static void ApplyTotals(GradeRecord grade, Course course, IGradeCalculator calculator)
    {
        ValidateWeights(course);
        if (!HasTotal(grade, course))
        {
            grade.ScoreTotal10 = 0; grade.LetterGrade = string.Empty; grade.ScoreGpa4 = 0;
            return;
        }
        grade.ScoreTotal10 = calculator.CalculateTotal(grade, course);
        grade.LetterGrade = calculator.ToLetter(grade.ScoreTotal10);
        grade.ScoreGpa4 = calculator.ToGpa4(grade.ScoreTotal10);
    }
}

/// <summary>
/// Keeps Grade Entry (graderecords.csv) in step with assignment scores (submissions.csv).
///
/// Sync rules:
/// - Submissions are the source of truth for a linked component; Grade Entry only stores the derived value.
/// - A sync patches ONLY the linked component(s) of the affected student's GradeRecord (other fields kept) and
///   recomputes TOTAL/letter/4-pt server-side.
/// - Locked records are never patched (the context refuses), so nothing changes after "Lock &amp; submit".
/// - All reads of submissions + writes of grade records go through one static gate, so two requests in THIS
///   process cannot interleave a stale read with a newer write. This does NOT make the two CSV files atomic:
///   callers write the submission first, then sync, and roll the submission back if the sync fails. If even the
///   rollback fails, the next Grade Entry save or lock re-syncs every linked component from submissions (recovery).
/// </summary>
public sealed class AssignmentGradeSync(
    IAssignmentContext assignments, ISubmissionContext submissions, IEnrollmentContext enrollments,
    IGradeContext grades, ClassSectionContextCsv sections, ICourseContext courses, IGradeCalculator calculator)
{
    private static readonly SemaphoreSlim SyncGate = new(1, 1);

    public sealed record SectionData(ClassSection Section, Course Course, IReadOnlyList<Enrollment> Registrations);

    public async Task<SectionData> GetSection(string sectionCode, CancellationToken token = default)
    {
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Class not found {sectionCode}.");
        var course = await courses.GetByCode(section.CourseCode, token) ?? throw new KeyNotFoundException($"Course not found {section.CourseCode}.");
        var registrations = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered &&
            (x.SectionId == section.Id || (x.SectionId == 0 && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))).ToList();
        return new SectionData(section, course, registrations);
    }

    /// <summary>True when any grade record of the class is locked: every write path that can touch grades stops.</summary>
    public async Task<bool> IsLocked(string sectionCode, CancellationToken token = default)
    {
        var data = await GetSection(sectionCode, token);
        var ids = data.Registrations.Select(x => x.Id).ToHashSet();
        return (await grades.GetAll(token)).Any(x => x.IsLocked && ids.Contains(x.EnrollmentId));
    }

    /// <summary>Per enrollment: progress of every component that has at least one linked assignment.</summary>
    public async Task<IReadOnlyDictionary<int, IReadOnlyDictionary<GradeComponent, ComponentProgress>>> GetProgress(
        SectionData data, CancellationToken token = default)
    {
        var linked = (await assignments.GetAll(token)).Where(a => a.GradeComponent != GradeComponent.None &&
            a.SectionCode.Equals(data.Section.SectionCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var ids = linked.Select(a => a.Id).ToHashSet();
        var subs = (await submissions.GetAll(token)).Where(s => ids.Contains(s.AssignmentId)).ToList();
        var components = linked.Select(a => a.GradeComponent).Distinct().ToList();
        var result = new Dictionary<int, IReadOnlyDictionary<GradeComponent, ComponentProgress>>();
        foreach (var enrollment in data.Registrations)
        {
            var mine = subs.Where(s => s.StudentCode.Equals(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase)).ToList();
            result[enrollment.Id] = components.ToDictionary(c => c, c => GradeComponents.Aggregate(c, linked, mine));
        }
        return result;
    }

    /// <summary>After grading / resubmission / explicit zero: recompute the linked components of one student.</summary>
    public async Task<IReadOnlyList<GradeSyncChange>> SyncStudent(string sectionCode, string studentCode, CancellationToken token = default)
    {
        await SyncGate.WaitAsync(CancellationToken.None);
        try { return await SyncCore(sectionCode, GradeComponents.All, studentCode, clearUnlinked: false, token); }
        finally { SyncGate.Release(); }
    }

    /// <summary>
    /// After an assignment is created / relinked / deleted: recompute the given components for the whole class.
    /// A component that no longer has any linked assignment loses its assignment-derived value (it becomes pending
    /// so the lecturer types it again) instead of keeping a stale score.
    /// </summary>
    public async Task<IReadOnlyList<GradeSyncChange>> SyncSection(string sectionCode, IEnumerable<GradeComponent> components,
        CancellationToken token = default)
    {
        var list = components.Where(c => c != GradeComponent.None).Distinct().ToList();
        if (list.Count == 0) return [];
        await SyncGate.WaitAsync(CancellationToken.None);
        try { return await SyncCore(sectionCode, list, null, clearUnlinked: true, token); }
        finally { SyncGate.Release(); }
    }

    /// <summary>Grade Entry "Save draft"/import: unlinked components come from the form, linked ones ONLY from assignments.</summary>
    public async Task<IReadOnlyList<GradeSyncChange>> SaveEntries(string sectionCode, IReadOnlyList<GradeEntryInput> entries,
        CancellationToken token = default)
    {
        await SyncGate.WaitAsync(CancellationToken.None);
        try
        {
            var data = await GetSection(sectionCode, token);
            GradeComponents.ValidateWeights(data.Course);
            var allowed = data.Registrations.Select(x => x.Id).ToHashSet();
            if (entries.Select(x => x.EnrollmentId).Distinct().Count() != entries.Count || entries.Any(x => !allowed.Contains(x.EnrollmentId)))
                throw new InvalidOperationException("The grade list does not belong to the selected class.");
            foreach (var entry in entries)
                if (GradeComponents.All.Select(c => Input(entry, c)).Any(v => v is < 0 or > 10))
                    throw new InvalidOperationException("Grades must be between 0 and 10.");
            var progress = await GetProgress(data, token);
            var byId = entries.ToDictionary(x => x.EnrollmentId);
            var changes = await grades.Patch(byId.Keys, (id, current) =>
            {
                var entry = byId[id];
                var linked = progress[id];
                var nothingTyped = GradeComponents.All.Where(c => !linked.ContainsKey(c)).All(c => Input(entry, c) is null)
                    && string.IsNullOrWhiteSpace(entry.Note);
                if (current is null && nothingTyped && !linked.Values.Any(p => p.IsComplete)) return null;
                var record = current ?? new GradeRecord();
                foreach (var component in GradeComponents.All)
                {
                    decimal? value = linked.TryGetValue(component, out var p) ? p.Value : Input(entry, component);
                    GradeComponents.Set(record, component, value ?? 0m);
                    GradeComponents.SetPending(record, component, value is null);
                }
                record.Note = entry.Note?.Trim() ?? string.Empty;
                GradeComponents.ApplyTotals(record, data.Course, calculator);
                return record;
            }, token);
            return ToChanges(changes, data, GradeComponents.All);
        }
        finally { SyncGate.Release(); }
    }

    /// <summary>
    /// Lock = the existing official publish step. Re-syncs linked components first (recovery for any earlier
    /// partial save), then refuses to lock while any weighted component is missing/incomplete or weights are invalid.
    /// </summary>
    public async Task<IReadOnlyList<GradeRecord>> LockSection(string sectionCode, bool allowIncomplete, CancellationToken token = default)
    {
        await SyncGate.WaitAsync(CancellationToken.None);
        try
        {
            var data = await GetSection(sectionCode, token);
            GradeComponents.ValidateWeights(data.Course);
            var ids = data.Registrations.Select(x => x.Id).ToHashSet();
            var current = (await grades.GetAll(token)).Where(x => ids.Contains(x.EnrollmentId)).ToList();
            if (current.Count > 0 && current.All(x => x.IsLocked)) throw new InvalidOperationException("Grade sheet locked.");
            if (current.Count == 0) throw new InvalidOperationException("The class has no grades to lock.");
            await SyncCore(sectionCode, GradeComponents.All, null, clearUnlinked: false, token);

            var records = (await grades.GetAll(token)).Where(x => ids.Contains(x.EnrollmentId)).ToList();
            if (!allowIncomplete)
            {
                var entered = records.Select(x => x.EnrollmentId).ToHashSet();
                var missing = data.Registrations.Where(x => !entered.Contains(x.Id)).Select(x => x.StudentCode).ToList();
                if (missing.Count > 0) throw new InvalidOperationException($"Grades are incomplete for: {string.Join(", ", missing)}.");
            }
            var progress = await GetProgress(data, token);
            var problems = new List<string>();
            foreach (var record in records.Where(x => !x.IsLocked))
            {
                var code = data.Registrations.First(x => x.Id == record.EnrollmentId).StudentCode;
                var pending = GradeComponents.All.Where(c => GradeComponents.Weight(data.Course, c) > 0 && GradeComponents.IsPending(record, c))
                    .Select(c => progress[record.EnrollmentId].TryGetValue(c, out var p)
                        ? $"{GradeComponents.Code(c)} {p.Graded}/{p.Total} graded" : $"{GradeComponents.Code(c)} missing").ToList();
                if (pending.Count > 0) problems.Add($"{code}: {string.Join(", ", pending)}");
                if (GradeComponents.All.Any(c => GradeComponents.Get(record, c) is < 0 or > 10)) problems.Add($"{code}: grades must be 0–10");
            }
            if (problems.Count > 0)
                throw new InvalidOperationException($"Cannot lock: components are incomplete — {string.Join("; ", problems.Take(10))}{(problems.Count > 10 ? "; …" : "")}.");
            foreach (var record in records)
            {
                GradeComponents.ApplyTotals(record, data.Course, calculator);
                record.IsLocked = true;
            }
            var lockedBefore = current.Where(x => x.IsLocked).Select(x => x.EnrollmentId).ToHashSet();
            await grades.SaveGrades(records.Where(x => !lockedBefore.Contains(x.EnrollmentId)).ToList(), token);
            return records;
        }
        finally { SyncGate.Release(); }
    }

    private async Task<IReadOnlyList<GradeSyncChange>> SyncCore(string sectionCode, IReadOnlyCollection<GradeComponent> components,
        string? onlyStudent, bool clearUnlinked, CancellationToken token)
    {
        var data = await GetSection(sectionCode, token);
        var progress = await GetProgress(data, token);
        var targets = data.Registrations.Where(x => onlyStudent is null || x.StudentCode.Equals(onlyStudent, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id).ToList();
        if (targets.Count == 0) return [];
        var changes = await grades.Patch(targets, (id, current) =>
        {
            var record = current ?? new GradeRecord { PendingComponents = string.Join(',', GradeComponents.All.Select(GradeComponents.Code)) };
            var touched = false;
            foreach (var component in components)
            {
                decimal? value;
                if (progress[id].TryGetValue(component, out var p)) value = p.Value;          // linked: derived value or incomplete
                else if (clearUnlinked && current is not null) value = null;                // link removed: drop stale value
                else continue;                                                                // unlinked: lecturer's own value, untouched
                if (GradeComponents.Official(record, component) == value) continue;
                GradeComponents.Set(record, component, value ?? 0m);
                GradeComponents.SetPending(record, component, value is null);
                touched = true;
            }
            if (!touched) return null;
            GradeComponents.ApplyTotals(record, data.Course, calculator);
            return record;
        }, token);
        return ToChanges(changes, data, components);
    }

    private static IReadOnlyList<GradeSyncChange> ToChanges(IReadOnlyList<(GradeRecord? Before, GradeRecord After)> changes,
        SectionData data, IReadOnlyCollection<GradeComponent> components)
    {
        var codes = data.Registrations.ToDictionary(x => x.Id, x => x.StudentCode);
        return changes.SelectMany(change => components
                .Select(c => new GradeSyncChange(change.After.EnrollmentId, codes.GetValueOrDefault(change.After.EnrollmentId, ""), c,
                    GradeComponents.Official(change.Before, c), GradeComponents.Official(change.After, c)))
                .Where(x => x.Before != x.After))
            .ToList();
    }

    private static decimal? Input(GradeEntryInput entry, GradeComponent component) => component switch
    {
        GradeComponent.Attendance => entry.ScoreAttendance, GradeComponent.Practical => entry.ScorePractical,
        GradeComponent.Midterm => entry.ScoreMidterm, GradeComponent.Final => entry.ScoreFinal, _ => null
    };
}
