using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;
public interface IGradeCalculator
{
    decimal CalculateTotal(GradeRecord grade, Course course);
    string ToLetter(decimal total);
    decimal ToGpa4(decimal total);
}
public sealed class WeightedGradeCalculator : IGradeCalculator
{
    public decimal CalculateTotal(GradeRecord g, Course c) => Math.Round(g.ScoreAttendance * c.WeightAttendance + g.ScorePractical * c.WeightPractical + g.ScoreMidterm * c.WeightMidterm + g.ScoreFinal * c.WeightFinal, 2);
    public string ToLetter(decimal total) => total switch
    {
        >= 8.5m => "A", >= 8m => "B+", >= 7m => "B", >= 6.5m => "C+",
        >= 5.5m => "C", >= 5m => "D+", >= 4m => "D", _ => "F"
    };
    public decimal ToGpa4(decimal total) => total switch
    {
        >= 8.5m => 4m, >= 8m => 3.5m, >= 7m => 3m, >= 6.5m => 2.5m,
        >= 5.5m => 2m, >= 5m => 1.5m, >= 4m => 1m, _ => 0m
    };
}
