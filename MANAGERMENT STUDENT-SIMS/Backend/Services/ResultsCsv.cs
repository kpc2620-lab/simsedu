using System.Text;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public static class ResultsCsv
{
    public static byte[] Create(StudentResultsViewModel results)
    {
        static string Quote(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
        var csv = new StringBuilder("Semester,Class Code,Course Code,Course Name,Credits,CC,TH,GK,CK,Total (10-pt),Letter Grade,GPA (4-pt),Status\r\n");
        foreach (var semester in results.Semesters)
        foreach (var row in semester.Courses)
        {
            var grade = row.LockedGrade;
            csv.AppendLine(string.Join(',', new[] { Quote(semester.Name), Quote(row.SectionCode), Quote(row.CourseCode),
                Quote(row.CourseName), row.Credits.ToString(), grade?.ScoreAttendance.ToString("0.##") ?? "",
                grade?.ScorePractical.ToString("0.##") ?? "", grade?.ScoreMidterm.ToString("0.##") ?? "",
                grade?.ScoreFinal.ToString("0.##") ?? "", grade?.ScoreTotal10.ToString("0.##") ?? "",
                Quote(grade?.LetterGrade ?? ""), grade?.ScoreGpa4.ToString("0.##") ?? "",
                Quote(grade is null ? "No grade yet" : "Locked") }));
        }
        return CsvExport.Utf8WithBom(csv.ToString());
    }
}
