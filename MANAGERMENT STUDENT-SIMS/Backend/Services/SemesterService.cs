using System.Text.RegularExpressions;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public enum SemesterPhase { Upcoming, Ongoing, Ended }

/// <summary>
/// One row of the semester list. <see cref="Semester"/> is null when the name only appears in
/// classsections.csv / dbo.Payments and the Admin has not set its dates yet.
/// </summary>
public sealed record SemesterInfo(Semester? Semester, string Name, SemesterPhase? Phase, int SectionCount, int PaymentCount)
{
    public bool IsConfigured => Semester is not null;
    public bool IsReferenced => SectionCount > 0 || PaymentCount > 0;
    public string PhaseText => Phase is { } phase ? SemesterService.PhaseText(phase) : "No dates yet";
}

/// <summary>
/// Semesters live in semesters.csv with their own teaching dates. Registration windows
/// (registrationperiods.csv, read by RegistrationPeriodRule) are not read or changed here.
/// </summary>
public sealed partial class SemesterService(
    ISemesterContext semesters,
    ClassSectionContextCsv sections,
    IPaymentContext payments)
{
    public static string PhaseText(SemesterPhase phase) => phase switch
    {
        SemesterPhase.Upcoming => "Upcoming",
        SemesterPhase.Ongoing => "Ongoing",
        _ => "Ended"
    };

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public static SemesterPhase GetPhase(Semester semester, DateOnly today) =>
        today < semester.StartDate ? SemesterPhase.Upcoming : today > semester.EndDate ? SemesterPhase.Ended : SemesterPhase.Ongoing;

    /// <summary>Configured semesters (newest start first), then names that are used but have no dates yet.</summary>
    public async Task<IReadOnlyList<SemesterInfo>> GetAllAsync(CancellationToken token = default)
    {
        var today = Today;
        var sectionNames = (await sections.GetAllAsync(token)).Select(x => x.SemesterName).ToList();
        var paymentNames = (await payments.GetAll(token)).Select(x => x.SemesterName).ToList();
        int Count(List<string> names, string name) => names.Count(x => x.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

        var configured = (await semesters.GetAll(token)).OrderByDescending(x => x.StartDate).ToList();
        var configuredNames = configured.Select(x => x.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = configured.Select(x => new SemesterInfo(x, x.Name, GetPhase(x, today), Count(sectionNames, x.Name), Count(paymentNames, x.Name))).ToList();
        rows.AddRange(sectionNames.Concat(paymentNames)
            .Where(x => !string.IsNullOrWhiteSpace(x) && !configuredNames.Contains(x.Trim()))
            .Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(SortKey).ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase)
            .Select(x => new SemesterInfo(null, x, null, Count(sectionNames, x), Count(paymentNames, x))));
        return rows;
    }

    /// <summary>
    /// The semester running today; otherwise the most recently ended one; otherwise the next one to start.
    /// Only semesters with dates in semesters.csv are considered.
    /// </summary>
    public async Task<Semester?> GetCurrentAsync(CancellationToken token = default)
    {
        var today = Today;
        var all = await semesters.GetAll(token);
        return all.Where(x => GetPhase(x, today) == SemesterPhase.Ongoing).OrderByDescending(x => x.StartDate).FirstOrDefault()
            ?? all.Where(x => GetPhase(x, today) == SemesterPhase.Ended).OrderByDescending(x => x.EndDate).FirstOrDefault()
            ?? all.Where(x => GetPhase(x, today) == SemesterPhase.Upcoming).OrderBy(x => x.StartDate).FirstOrDefault();
    }

    /// <summary>
    /// Orders a subset of semester names (e.g. the semesters a lecturer teaches in) newest first:
    /// by start date from Semester Management, then by academic year and term for names without dates.
    /// Never plain string order: "Học kỳ 2 - 2023-2024" must not come before "Học kỳ 1 - 2024-2025".
    /// </summary>
    public async Task<IReadOnlyList<string>> OrderNamesAsync(IEnumerable<string> names, CancellationToken token = default)
    {
        var starts = (await semesters.GetAll(token)).GroupBy(x => x.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Max(s => s.StartDate), StringComparer.OrdinalIgnoreCase);
        return names.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => starts.TryGetValue(x, out var start) ? start : DateOnly.MinValue)
            .ThenByDescending(SortKey).ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Default semester to open when the user has not picked one, chosen only among <paramref name="names"/>
    /// (the semesters the page actually has data for): the one running today, else the most recently ended,
    /// else the next to start (same rule as <see cref="GetCurrentAsync"/>); names without dates fall back to
    /// the newest by academic year and term.
    /// </summary>
    public async Task<string?> PickDefaultAsync(IEnumerable<string> names, CancellationToken token = default)
    {
        var ordered = await OrderNamesAsync(names, token);
        if (ordered.Count == 0) return null;
        var today = Today;
        var dated = (await semesters.GetAll(token)).Where(x => ordered.Contains(x.Name.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
        var pick = dated.Where(x => GetPhase(x, today) == SemesterPhase.Ongoing).OrderByDescending(x => x.StartDate).FirstOrDefault()
            ?? dated.Where(x => GetPhase(x, today) == SemesterPhase.Ended).OrderByDescending(x => x.EndDate).FirstOrDefault()
            ?? dated.Where(x => GetPhase(x, today) == SemesterPhase.Upcoming).OrderBy(x => x.StartDate).FirstOrDefault();
        return pick?.Name.Trim() ?? ordered[0];
    }

    /// <summary>
    /// Names for the header selector: configured semesters (newest first), then names that only appear in
    /// classsections.csv, ordered by academic year and term instead of plain string order.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetSelectableNamesAsync(CancellationToken token = default)
    {
        var known = (await semesters.GetAll(token)).OrderByDescending(x => x.StartDate).Select(x => x.Name.Trim())
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var knownSet = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = (await sections.GetAllAsync(token)).Select(x => x.SemesterName)
            .Where(x => !string.IsNullOrWhiteSpace(x) && !knownSet.Contains(x.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(SortKey).ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase);
        return known.Concat(extra).ToList();
    }

    /// <summary>Creates a semester, or sets the dates of a name that is already used by classes/payments.</summary>
    public async Task<RuleResult> CreateAsync(string name, DateOnly start, DateOnly end, CancellationToken token = default)
    {
        name = (name ?? string.Empty).Trim();
        var all = await semesters.GetAll(token);
        var error = Validate(name, start, end, all, null);
        if (error is not null) return RuleResult.Failure(error);
        try { await semesters.Add(new Semester { Name = name, StartDate = start, EndDate = end }, token); }
        catch (InvalidOperationException ex) { return RuleResult.Failure(ex.Message); }
        return RuleResult.Success($"Semester saved {name} ({start:dd/MM/yyyy} – {end:dd/MM/yyyy}).");
    }

    public async Task<(RuleResult Result, Semester? Before, Semester? After)> UpdateAsync(
        int id, string name, DateOnly start, DateOnly end, CancellationToken token = default)
    {
        name = (name ?? string.Empty).Trim();
        var all = await semesters.GetAll(token);
        var current = all.FirstOrDefault(x => x.Id == id);
        if (current is null) return (RuleResult.Failure("Semester not found."), null, null);
        var before = new Semester { Id = current.Id, Name = current.Name, StartDate = current.StartDate, EndDate = current.EndDate };

        var datesChanged = start != current.StartDate || end != current.EndDate;
        var renamed = !name.Equals(current.Name.Trim(), StringComparison.Ordinal);
        if (GetPhase(current, Today) == SemesterPhase.Ended && datesChanged)
            return (RuleResult.Failure("The semester has ended; start/end dates cannot be changed."), before, null);
        if (renamed && await IsReferenced(current.Name, token))
            return (RuleResult.Failure($"Semester {current.Name} is used by class sections or tuition and cannot be renamed."), before, null);
        var error = Validate(name, start, end, all, id);
        if (error is not null) return (RuleResult.Failure(error), before, null);
        if (!renamed && !datesChanged) return (RuleResult.Success("No changes."), before, before);

        current.Name = name; current.StartDate = start; current.EndDate = end;
        await semesters.Update(current, token);
        return (RuleResult.Success($"Semester updated {name}."), before, current);
    }

    private static string? Validate(string name, DateOnly start, DateOnly end, IReadOnlyList<Semester> all, int? selfId)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The semester name cannot be empty.";
        if (name.Length > 100) return "The semester name is at most 100 characters.";
        if (end <= start) return "The end date must be after the start date.";
        var others = all.Where(x => x.Id != selfId).ToList();
        if (others.Any(x => x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"Semester name {name} already exists.";
        var overlap = others.FirstOrDefault(x => start <= x.EndDate && x.StartDate <= end);
        return overlap is null ? null
            : $"The dates overlap with semester {overlap.Name} ({overlap.StartDate:dd/MM/yyyy} – {overlap.EndDate:dd/MM/yyyy}).";
    }

    private async Task<bool> IsReferenced(string name, CancellationToken token) =>
        (await sections.GetAllAsync(token)).Any(x => x.SemesterName.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
        || (await payments.GetAll(token)).Any(x => x.SemesterName.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    // "Học kỳ 2 - 2023-2024" -> (2023, 2). Unparseable names sort last.
    private static (int Year, int Term) SortKey(string name)
    {
        var match = SemesterNamePattern().Match(name);
        return match.Success ? (int.Parse(match.Groups[2].Value), int.Parse(match.Groups[1].Value)) : (int.MinValue, 0);
    }

    [GeneratedRegex(@"(\d+)\D+(\d{4})\s*-\s*\d{4}")]
    private static partial Regex SemesterNamePattern();
}
