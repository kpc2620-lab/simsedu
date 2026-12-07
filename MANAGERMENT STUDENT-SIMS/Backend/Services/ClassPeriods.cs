namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>
/// Start and end time of each teaching period (periods 1–15). Single source for attendance and teacher class cards.
/// Periods 1–12 are the existing timetable. Periods 13–15 (evening) are project-defined values
/// (50 minutes each, 10-minute break after period 12, 5 minutes between periods), not an official schedule.
/// </summary>
public static class ClassPeriods
{
    private static readonly (TimeOnly Start, TimeOnly End)[] Periods =
    [
        (new(7, 0), new(7, 50)), (new(7, 55), new(8, 45)), (new(8, 50), new(9, 40)),
        (new(9, 50), new(10, 40)), (new(10, 45), new(11, 35)), (new(11, 40), new(12, 30)),
        (new(13, 0), new(13, 50)), (new(13, 55), new(14, 45)), (new(14, 50), new(15, 40)),
        (new(15, 50), new(16, 40)), (new(16, 45), new(17, 35)), (new(17, 40), new(18, 30)),
        (new(18, 40), new(19, 30)), (new(19, 35), new(20, 25)), (new(20, 30), new(21, 20))
    ];

    public static int Count => Periods.Length;

    public static bool IsValid(int period) => period >= 1 && period <= Periods.Length;

    public static TimeOnly? StartOf(int period) => IsValid(period) ? Periods[period - 1].Start : null;

    public static TimeOnly? EndOf(int period) => IsValid(period) ? Periods[period - 1].End : null;

    /// <summary>"07:00–09:40" for periods 1–3; empty when either period is outside 1–15 or the range is reversed.</summary>
    public static string Range(int startPeriod, int endPeriod) =>
        IsValid(startPeriod) && IsValid(endPeriod) && endPeriod >= startPeriod
            ? $"{Periods[startPeriod - 1].Start:HH\\:mm}–{Periods[endPeriod - 1].End:HH\\:mm}"
            : string.Empty;
}
