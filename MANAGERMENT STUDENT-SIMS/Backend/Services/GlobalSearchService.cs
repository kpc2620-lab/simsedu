using System.Globalization;
using System.Security.Claims;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>
/// Tìm nhanh cho Admin (ô search kiếm trên header): trang chức năng trong menu + students, giảng viên,
/// môn học, lớp học phần, majors. Chỉ đọc dữ liệu qua các context có sẵn, không ghi gì.
/// So khớp không phân biệt hoa/thường and dấu tiếng Việt; mọi from trong câu search phải có mặt.
/// </summary>
public sealed class GlobalSearchService(
    IMenuService menu,
    IStudentContext students,
    FacultyContextCsv faculties,
    ICourseContext courses,
    IClassSectionContext sections,
    IMajorContext majors)
{
    private const int MaxPerGroup = 8;

    // Từ khóa phụ cho trang chức năng, để "lịch", "points", "học phí"... cũng search ra trang đúng.
    private static readonly Dictionary<string, string> PageKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Students"] = "sinh vien ho so danh sach sv mssv",
        ["Faculties"] = "giang vien giao vien danh sach gv",
        ["Courses"] = "mon hoc hoc phan danh muc tin chi",
        ["Majors"] = "chuyen nganh nganh chuong trinh dao tao",
        ["Sections"] = "phan bo gan lop hoc phan",
        ["Semesters"] = "hoc ky",
        ["Registrations"] = "dang ky hoc phan",
        ["Schedules"] = "lich hoc thoi khoa bieu lich day",
        ["Tuition"] = "hoc phi cong no thanh toan",
        ["Reports"] = "bao cao thong ke",
        ["AuditLogs"] = "nhat ky audit log",
        ["Permissions"] = "phan quyen vai tro",
        ["Teaching"] = "giang day diem danh nhap diem lop",
        ["Results"] = "ket qua bang diem chuong trinh"
    };

    public async Task<GlobalSearchResult> SearchAsync(string? query, ClaimsPrincipal user, CancellationToken token)
    {
        var text = query?.Trim() ?? string.Empty;
        var result = new GlobalSearchResult { Query = text };
        var terms = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return result;
        bool Match(params string?[] fields)
        {
            var haystack = Normalize(string.Join(' ', fields.Where(x => !string.IsNullOrWhiteSpace(x))));
            return terms.All(haystack.Contains);
        }

        result.Pages = menu.GetVisible(user)
            .Where(x => x.Area == "Admin" && Match(x.Text, x.Group, PageKeywords.GetValueOrDefault(x.Controller)))
            .DistinctBy(x => (x.Controller, x.Action))
            .Select(x => new GlobalSearchHit(x.Text, x.Group.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.', ' '), "Admin", x.Controller, x.Action, null))
            .ToList();

        result.Students = (await students.GetAll(token))
            .Where(x => Match(x.StudentCode, x.FullName, x.Email, x.Phone, x.Major, x.Cohort))
            .Take(MaxPerGroup)
            .Select(x => new GlobalSearchHit(x.FullName, $"{x.StudentCode} · {x.Major} · {x.Email}", "Admin", "Students", "Index", x.StudentCode))
            .ToList();

        result.Faculties = (await faculties.GetAllAsync(token))
            .Where(x => Match(x.FacultyCode, x.FullName, x.Email, x.Phone, x.DepartmentName, x.AcademicDegree))
            .Take(MaxPerGroup)
            .Select(x => new GlobalSearchHit(x.FullName, $"{x.FacultyCode} · {x.DepartmentName} · {x.Email}", "Admin", "Faculties", "Index", x.FacultyCode))
            .ToList();

        var allCourses = await courses.GetAll(token);
        result.Courses = allCourses
            .Where(x => Match(x.CourseCode, x.NameVi, x.NameEn))
            .Take(MaxPerGroup)
            .Select(x => new GlobalSearchHit($"{x.CourseCode} · {x.NameVi}", $"{x.TotalCredits} credits", "Admin", "Courses", "Index", x.CourseCode))
            .ToList();

        var courseNames = allCourses.ToDictionary(x => x.CourseCode, x => x.NameVi, StringComparer.OrdinalIgnoreCase);
        result.Sections = (await sections.GetAll(token))
            .Where(x => Match(x.SectionCode, x.CourseCode, courseNames.GetValueOrDefault(x.CourseCode), x.FacultyCode, x.Room, x.SemesterName))
            .Take(MaxPerGroup)
            .Select(x => new GlobalSearchHit($"{x.SectionCode} · {courseNames.GetValueOrDefault(x.CourseCode) ?? x.CourseCode}",
                $"GV {x.FacultyCode} · Room {x.Room} · {x.SemesterName}", "Admin", "Teaching", "Index", x.SectionCode))
            .ToList();

        result.Majors = (await majors.GetAll(token))
            .Where(x => Match(x.Code, x.Name))
            .Take(MaxPerGroup)
            .Select(x => new GlobalSearchHit(x.Name, x.Code, "Admin", "Majors", "Index", x.Code))
            .ToList();

        return result;
    }

    /// <summary>Letter thường, remove dấu tiếng Việt (kể cả đ → d), gom khoảng trắng.</summary>
    public static string Normalize(string value)
    {
        var decomposed = value.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.IsLetterOrDigit(ch) || ch == '@' || ch == '.' ? ch : ' ');
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>Một kết quả: tiêu đề, dòng phụ, trang đích and from khóa truyền sang trang đích (nếu có).</summary>
public sealed record GlobalSearchHit(string Title, string Subtitle, string Area, string Controller, string Action, string? Key);

public sealed class GlobalSearchResult
{
    public string Query { get; init; } = string.Empty;
    public IReadOnlyList<GlobalSearchHit> Pages { get; set; } = [];
    public IReadOnlyList<GlobalSearchHit> Students { get; set; } = [];
    public IReadOnlyList<GlobalSearchHit> Faculties { get; set; } = [];
    public IReadOnlyList<GlobalSearchHit> Courses { get; set; } = [];
    public IReadOnlyList<GlobalSearchHit> Sections { get; set; } = [];
    public IReadOnlyList<GlobalSearchHit> Majors { get; set; } = [];
    public int DataCount => Students.Count + Faculties.Count + Courses.Count + Sections.Count + Majors.Count;
    public int TotalCount => Pages.Count + DataCount;
}
