using System.Text.RegularExpressions;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>A row in the major list. <see cref="Major"/> is null for a Student.Major name that has no major record yet.</summary>
public sealed record MajorRow(Major? Major, string Name, int StudentCount, int CourseCount);

public sealed record CurriculumRow(CurriculumCourse Entry, Course? Course, IReadOnlyList<string> Prerequisites);

public sealed record MajorPrerequisite(string MajorCode, string MajorName, IReadOnlyList<string> Prerequisites);

public sealed record MajorDetail(Major Major, int StudentCount, IReadOnlyList<CurriculumRow> Courses, IReadOnlyList<Course> AvailableCourses);

/// <summary>
/// Majors (majors.csv) and their curriculum (curriculum.csv). Prerequisites set here only name courses of the
/// same major and apply to students whose Student.Major equals the major name; other students keep using the
/// catalog prerequisites in courses.csv.
/// </summary>
public sealed partial class MajorService(
    IMajorContext majors,
    ICurriculumContext curriculum,
    ICourseContext courses,
    IStudentContext students)
{
    public async Task<IReadOnlyList<MajorRow>> GetOverviewAsync(CancellationToken token = default)
    {
        var all = await majors.GetAll(token);
        var studentMajors = (await students.GetAll(token)).Select(x => x.Major.Trim()).Where(x => x.Length > 0).ToList();
        var rows = await curriculum.GetAll(token);
        var result = all.OrderBy(x => x.Code).Select(x => new MajorRow(x, x.Name,
            studentMajors.Count(name => name.Equals(x.Name.Trim(), StringComparison.OrdinalIgnoreCase)),
            rows.Count(r => r.MajorCode.Equals(x.Code, StringComparison.OrdinalIgnoreCase)))).ToList();
        var known = all.Select(x => x.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        result.AddRange(studentMajors.Where(x => !known.Contains(x)).Distinct(StringComparer.OrdinalIgnoreCase).Order()
            .Select(name => new MajorRow(null, name, studentMajors.Count(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)), 0)));
        return result;
    }

    public async Task<MajorDetail?> GetDetailAsync(string majorCode, CancellationToken token = default)
    {
        var major = (await majors.GetAll(token)).FirstOrDefault(x => x.Code.Equals(majorCode, StringComparison.OrdinalIgnoreCase));
        if (major is null) return null;
        var catalog = await courses.GetAll(token);
        var entries = await curriculum.GetByMajor(major.Code, token);
        var inMajor = entries.Select(x => x.CourseCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = entries
            .Select(x => new CurriculumRow(x, catalog.FirstOrDefault(c => c.CourseCode.Equals(x.CourseCode, StringComparison.OrdinalIgnoreCase)),
                CourseService.SplitPrerequisites(x.PrerequisiteCodes).ToList()))
            .OrderBy(x => Level(x.Entry.CourseCode)).ThenBy(x => x.Entry.CourseCode).ToList();
        var studentCount = (await students.GetAll(token)).Count(x => x.Major.Trim().Equals(major.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        return new MajorDetail(major, studentCount, rows, catalog.Where(x => !inMajor.Contains(x.CourseCode)).OrderBy(x => x.CourseCode).ToList());
    }

    public async Task<RuleResult> CreateMajorAsync(string code, string name, CancellationToken token = default)
    {
        code = (code ?? string.Empty).Trim().ToUpperInvariant();
        name = (name ?? string.Empty).Trim();
        if (!CodePattern().IsMatch(code)) return RuleResult.Failure("Major code is 2–10 uppercase letters or digits, e.g. IT.");
        if (name.Length is 0 or > 100) return RuleResult.Failure("The major name must be 1 to 100 characters.");
        try { await majors.Add(new Major { Code = code, Name = name }, token); }
        catch (InvalidOperationException ex) { return RuleResult.Failure(ex.Message); }
        return RuleResult.Success($"Major created {code} - {name}.");
    }

    /// <summary>
    /// Changes a major's code and/or name. A new code is carried to its curriculum rows; a new name is carried to
    /// Student.Major of the students in the major, so nobody is detached.
    /// </summary>
    public async Task<(RuleResult Result, string Details)> UpdateMajorAsync(string originalCode, string code, string name, CancellationToken token = default)
    {
        code = (code ?? string.Empty).Trim().ToUpperInvariant();
        name = (name ?? string.Empty).Trim();
        var all = await majors.GetAll(token);
        var major = all.FirstOrDefault(x => x.Code.Equals(originalCode, StringComparison.OrdinalIgnoreCase));
        if (major is null) return (RuleResult.Failure("Major not found."), "");
        if (!CodePattern().IsMatch(code)) return (RuleResult.Failure("Major code is 2–10 uppercase letters or digits, e.g. IT."), "");
        if (name.Length is 0 or > 100) return (RuleResult.Failure("The major name must be 1 to 100 characters."), "");
        if (all.Any(x => x.Id != major.Id && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            return (RuleResult.Failure($"Major code {code} already exists."), "");
        if (all.Any(x => x.Id != major.Id && x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            return (RuleResult.Failure($"Major name {name} already exists."), "");
        var codeChanged = !code.Equals(major.Code, StringComparison.Ordinal);
        var nameChanged = !name.Equals(major.Name, StringComparison.Ordinal);
        if (!codeChanged && !nameChanged) return (RuleResult.Success("No changes."), "");

        var before = new Major { Id = major.Id, Code = major.Code, Name = major.Name };
        var linked = (await students.GetAll(token)).Where(x => x.Major.Trim().Equals(before.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (codeChanged) await curriculum.RenameMajor(before.Code, code, token);
        try
        {
            major.Code = code; major.Name = name;
            await majors.Update(major, token);
        }
        catch
        {
            if (codeChanged) await curriculum.RenameMajor(code, before.Code, CancellationToken.None);
            throw;
        }
        var moved = 0;
        if (nameChanged)
            foreach (var student in linked)
            {
                student.Major = name;
                await students.UpdateStudent(student.StudentCode, student, token);
                moved++;
            }
        var details = $"{before.Code} - {before.Name} → {code} - {name}" + (moved > 0 ? $"; update the major for {moved} students" : "");
        return (RuleResult.Success($"Major updated {code} - {name}" + (moved > 0 ? $" and the major of {moved} students." : ".")), details);
    }

    /// <summary>Deletes a major and its curriculum. Students keep their Student.Major text and fall back to catalog prerequisites.</summary>
    public async Task<(RuleResult Result, string Details)> DeleteMajorAsync(string code, CancellationToken token = default)
    {
        var major = (await majors.GetAll(token)).FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (major is null) return (RuleResult.Failure("Major not found."), "");
        var courseCount = (await curriculum.GetByMajor(major.Code, token)).Count;
        await curriculum.DeleteByMajor(major.Code, token);
        await majors.Delete(major.Id, token);
        return (RuleResult.Success($"Major deleted {major.Code} - {major.Name} and {courseCount} courses in the program."),
            $"Delete {major.Code} - {major.Name}; deleting {courseCount} program rows");
    }

    public async Task<IReadOnlyList<Major>> GetMajorsAsync(CancellationToken token = default) =>
        (await majors.GetAll(token)).OrderBy(x => x.Code).ToList();

    /// <summary>Course code → codes of the majors whose curriculum contains it.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetMajorCodesByCourseAsync(CancellationToken token = default) =>
        (await curriculum.GetAll(token)).GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.MajorCode).ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes the course belong to exactly the given majors: adds it to new ones and removes it from unticked ones.
    /// Nothing is changed when a removal is blocked because another course of that major still requires it.
    /// </summary>
    public async Task<(RuleResult Result, IReadOnlyList<string> Added, IReadOnlyList<string> Removed)> SetCourseMajorsAsync(
        string courseCode, IEnumerable<string>? majorCodes, CancellationToken token = default)
    {
        var all = (await majors.GetAll(token)).ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        var requested = (majorCodes ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var unknown = requested.Where(x => !all.ContainsKey(x)).ToList();
        if (unknown.Count > 0) return (RuleResult.Failure($"The major does not exist: {string.Join(", ", unknown)}."), [], []);

        var rows = await curriculum.GetAll(token);
        var current = rows.Where(x => x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase)).ToList();
        var toAdd = requested.Where(code => !current.Any(x => x.MajorCode.Equals(code, StringComparison.OrdinalIgnoreCase))).ToList();
        var toRemove = current.Where(x => !requested.Contains(x.MajorCode, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var entry in toRemove)
        {
            var dependents = rows.Where(x => x.MajorCode.Equals(entry.MajorCode, StringComparison.OrdinalIgnoreCase)
                && CourseService.SplitPrerequisites(x.PrerequisiteCodes).Contains(courseCode, StringComparer.OrdinalIgnoreCase))
                .Select(x => x.CourseCode).ToList();
            if (dependents.Count > 0)
                return (RuleResult.Failure($"Cannot remove {courseCode} from the major {entry.MajorCode} because it is a prerequisite of {string.Join(", ", dependents)}."), [], []);
        }
        if (toAdd.Count > 0)
            await curriculum.AddMany(toAdd.Select(code => new CurriculumCourse { MajorCode = all[code].Code, CourseCode = courseCode }).ToList(), token);
        foreach (var entry in toRemove) await curriculum.Delete(entry.Id, token);
        return (RuleResult.Success("Course majors updated."), toAdd.Select(x => all[x].Code).ToList(), toRemove.Select(x => x.MajorCode).ToList());
    }

    /// <summary>Removes a course from a major, unless another course of the same major still requires it.</summary>
    public async Task<RuleResult> RemoveCourseAsync(string majorCode, string courseCode, CancellationToken token = default)
    {
        var entries = await curriculum.GetByMajor(majorCode, token);
        var entry = entries.FirstOrDefault(x => x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return RuleResult.Failure("The course is not in this major.");
        var dependents = entries.Where(x => CourseService.SplitPrerequisites(x.PrerequisiteCodes).Contains(entry.CourseCode, StringComparer.OrdinalIgnoreCase))
            .Select(x => x.CourseCode).ToList();
        if (dependents.Count > 0)
            return RuleResult.Failure($"Cannot remove {entry.CourseCode} because it is a prerequisite of {string.Join(", ", dependents)}. Remove that prerequisite first.");
        await curriculum.Delete(entry.Id, token);
        return RuleResult.Success($"Removed {entry.CourseCode} from the major {entry.MajorCode}.");
    }

    /// <summary>Course code → the majors containing it and the prerequisites set in each major.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<MajorPrerequisite>>> GetPrerequisitesByCourseAsync(CancellationToken token = default)
    {
        var all = (await majors.GetAll(token)).ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        return (await curriculum.GetAll(token))
            .Where(x => all.ContainsKey(x.MajorCode))
            .GroupBy(x => x.CourseCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<MajorPrerequisite>)g
                .Select(x => new MajorPrerequisite(all[x.MajorCode].Code, all[x.MajorCode].Name, CourseService.SplitPrerequisites(x.PrerequisiteCodes).ToList()))
                .OrderBy(x => x.MajorCode).ToList(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Adds one or more catalog courses to a major in a single save.</summary>
    public async Task<(RuleResult Result, IReadOnlyList<string> Added)> AddCoursesAsync(string majorCode, IEnumerable<string>? courseCodes, CancellationToken token = default)
    {
        var major = (await majors.GetAll(token)).FirstOrDefault(x => x.Code.Equals(majorCode, StringComparison.OrdinalIgnoreCase));
        if (major is null) return (RuleResult.Failure("Major not found."), []);
        var requested = (courseCodes ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (requested.Count == 0) return (RuleResult.Failure("Select at least one course."), []);
        var catalog = (await courses.GetAll(token)).ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
        var unknown = requested.Where(x => !catalog.ContainsKey(x)).ToList();
        if (unknown.Count > 0) return (RuleResult.Failure($"The course does not exist in the catalog: {string.Join(", ", unknown)}."), []);
        var rows = requested.Select(code => new CurriculumCourse { MajorCode = major.Code, CourseCode = catalog[code].CourseCode }).ToList();
        try { await curriculum.AddMany(rows, token); }
        catch (InvalidOperationException ex) { return (RuleResult.Failure(ex.Message), []); }
        var added = rows.Select(x => x.CourseCode).ToList();
        return (RuleResult.Success($"Added {added.Count} courses to the major {major.Code}: {string.Join(", ", added)}."), added);
    }

    public async Task<(RuleResult Result, string Before, string After)> SetPrerequisitesAsync(
        string majorCode, string courseCode, IEnumerable<string>? prerequisiteCodes, CancellationToken token = default)
    {
        var entries = await curriculum.GetByMajor(majorCode, token);
        var entry = entries.FirstOrDefault(x => x.CourseCode.Equals(courseCode, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return (RuleResult.Failure("The course is not in this major."), "", "");
        var selected = (prerequisiteCodes ?? []).Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).ToList();
        var duplicates = selected.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
        if (duplicates.Count > 0) return (RuleResult.Failure($"Duplicate prerequisite: {string.Join(", ", duplicates)}."), "", "");
        if (selected.Contains(entry.CourseCode, StringComparer.OrdinalIgnoreCase))
            return (RuleResult.Failure("A course cannot be its own prerequisite."), "", "");
        var outside = selected.Where(code => !entries.Any(x => x.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase))).ToList();
        if (outside.Count > 0) return (RuleResult.Failure($"Prerequisites must belong to the same major: {string.Join(", ", outside)} not in the program yet."), "", "");

        var graph = entries.ToDictionary(x => x.CourseCode, x => CourseService.SplitPrerequisites(x.PrerequisiteCodes).ToList(), StringComparer.OrdinalIgnoreCase);
        graph[entry.CourseCode] = selected;
        var cycle = CourseService.FindCycle(entry.CourseCode, code => graph.TryGetValue(code, out var next) ? next : []);
        if (cycle is not null) return (RuleResult.Failure($"Cannot select: creates a prerequisite cycle {string.Join(" → ", cycle)}."), "", "");

        var before = entry.PrerequisiteCodes;
        entry.PrerequisiteCodes = string.Join(';', selected);
        if (before == entry.PrerequisiteCodes) return (RuleResult.Success("No changes."), before, before);
        await curriculum.Update(entry, token);
        return (RuleResult.Success($"Prerequisites saved for {entry.CourseCode}: {(selected.Count == 0 ? "none" : string.Join(", ", selected))}."), before, entry.PrerequisiteCodes);
    }

    // "IT3030" -> 3. Used only to list courses from lower to higher level.
    private static int Level(string code) => LevelPattern().Match(code) is { Success: true } m ? m.Groups[1].Value[0] - '0' : 9;

    [GeneratedRegex("^[A-Z0-9]{2,10}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[A-Za-z]+(\d)")]
    private static partial Regex LevelPattern();
}
