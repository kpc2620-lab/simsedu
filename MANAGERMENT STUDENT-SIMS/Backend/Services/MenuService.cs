using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public interface IMenuService
{
    IReadOnlyList<AppMenuItem> GetVisible(ClaimsPrincipal user);
}

public sealed class MenuService : IMenuService
{
    private static string Icon(string paths) => $"<svg viewBox='0 0 24 24' fill='none' stroke='currentColor' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round' aria-hidden='true'>{paths}</svg>";
    private static readonly string DashboardIcon = Icon("<rect x='3' y='3' width='7' height='7' rx='1'/><rect x='14' y='3' width='7' height='7' rx='1'/><rect x='3' y='14' width='7' height='7' rx='1'/><rect x='14' y='14' width='7' height='7' rx='1'/>");
    private static readonly string UsersIcon = Icon("<path d='M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2'/><circle cx='9' cy='7' r='4'/><path d='M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75'/>");
    private static readonly string GridIcon = Icon("<rect x='3' y='3' width='7' height='7' rx='1'/><rect x='14' y='3' width='7' height='7' rx='1'/><rect x='3' y='14' width='7' height='7' rx='1'/><rect x='14' y='14' width='7' height='7' rx='1'/>");
    private static readonly string ClockIcon = Icon("<circle cx='12' cy='12' r='9'/><path d='M12 7v5l3 2'/>");
    private static readonly string BookIcon = Icon("<path d='M4 19.5A2.5 2.5 0 0 1 6.5 17H20M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2Z'/><path d='M8 7h8M8 11h8'/>");
    private static readonly string SwapIcon = Icon("<path d='M7 7h14m0 0-4-4m4 4-4 4M17 17H3m0 0 4-4m-4 4 4 4'/>");
    private static readonly string ChartIcon = Icon("<path d='M3 3v18h18M7 16v-4m5 4V8m5 8V5'/>");
    private static readonly string CheckIcon = Icon("<path d='m4 12 5 5L20 6'/>");
    private static readonly string EditIcon = Icon("<path d='M12 20h9M3 17.5V21h3.5L18.8 8.7l-3.5-3.5L3 17.5ZM14.9 5.6l2.5-2.5a2 2 0 0 1 2.8 0l.7.7a2 2 0 0 1 0 2.8l-2.5 2.5'/>");
    private static readonly string PlusIcon = Icon("<circle cx='12' cy='12' r='9'/><path d='M12 8v8M8 12h8'/>");
    private static readonly string CalendarIcon = Icon("<rect x='3' y='5' width='18' height='16' rx='2'/><path d='M7 3v4m10-4v4M3 10h18'/>");
    private static readonly string ProfileIcon = Icon("<circle cx='12' cy='8' r='4'/><path d='M4 21a8 8 0 0 1 16 0'/>");
    private static readonly string TranscriptIcon = Icon("<rect x='4' y='3' width='16' height='18' rx='2'/><path d='M8 8h8M8 12h8m-8 4h5'/>");
    private static readonly string CurriculumIcon = Icon("<path d='M3 5h8a3 3 0 0 1 3 3v13H6a3 3 0 0 0-3 1V5Zm18 0h-4a3 3 0 0 0-3 3v13h7V5Z'/>");
    private static readonly string WalletIcon = Icon("<rect x='3' y='6' width='18' height='15' rx='2'/><path d='M3 9V5a2 2 0 0 1 2-2h13M16 14h5'/>");

    private static readonly IReadOnlyList<AppMenuItem> Items =
    [
        Item("1. OVERVIEW", "Dashboard", DashboardIcon, "Admin", "Home", "Index", "Admin"),
        Item("2. ADMINISTRATION & SYSTEM", "Permission Matrix", GridIcon, "Admin", "Permissions", "Index", "Admin"),
        Item("2. ADMINISTRATION & SYSTEM", "System Log (Audit Log)", ClockIcon, "Admin", "AuditLogs", "Index", "Admin"),

        Item("3. TRAINING & ACADEMICS", "Semester Management", CalendarIcon, "Admin", "Semesters", "Index", "Admin"),
        Item("3. TRAINING & ACADEMICS", "Course Catalog", BookIcon, "Admin", "Courses", "Index", "Admin"),
        Item("3. TRAINING & ACADEMICS", "Major Management", CurriculumIcon, "Admin", "Majors", "Index", "Admin"),
        Item("3. TRAINING & ACADEMICS", "Course Assignment", SwapIcon, "Admin", "Sections", "Index", "Admin"),
        Item("3. TRAINING & ACADEMICS", "Reports", ChartIcon, "Admin", "Reports", "Index", "Admin"),
        Item("3. TRAINING & ACADEMICS", "Tuition Management", WalletIcon, "Admin", "Tuition", "Index", "Admin"),
        Item("TEACHING", "Home", DashboardIcon, "Teacher", "Home", "Index", "Teacher"),
        Item("TEACHING", "Class section", BookIcon, "Teacher", "Sections", "Index", "Teacher"),
        Item("TEACHING", "Weekly Teaching Schedule", CalendarIcon, "Teacher", "Sections", "Schedule", "Teacher"),
        Item("TEACHING", "Attendance & Participation", CheckIcon, "Teacher", "Attendance", "Index", "Teacher"),
        Item("TEACHING", "Attendance Report", ChartIcon, "Teacher", "Attendance", "Report", "Teacher"),
        Item("TEACHING", "Grade Entry", EditIcon, "Teacher", "Grades", "Index", "Teacher"),
        Item("TEACHING", "Learning & Materials", BookIcon, "Teacher", "Materials", "Index", "Teacher"),
        Item("4. LECTURERS", "Lecturer List", UsersIcon, "Admin", "Faculties", "Index", "Admin"),
        Item("4. LECTURERS", "Class section", BookIcon, "Admin", "Teaching", "Index", "Admin"),
        Item("4. LECTURERS", "Attendance & Participation", CheckIcon, "Admin", "Teaching", "Attendance", "Admin"),
        Item("4. LECTURERS", "Grade Entry", EditIcon, "Admin", "Teaching", "Grades", "Admin"),
        Item("5. STUDENT PORTAL", "Course Registration", PlusIcon, "Student", "Home", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Weekly Timetable", CalendarIcon, "Student", "Schedule", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Academic Results & GPA", ChartIcon, "Student", "Results", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Full Transcript", TranscriptIcon, "Student", "Results", "Transcript", "Student"),
        Item("5. STUDENT PORTAL", "Training Program", CurriculumIcon, "Student", "Results", "Curriculum", "Student"),
        Item("5. STUDENT PORTAL", "Attendance & Participation", CheckIcon, "Student", "Attendance", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Learning & Materials", BookIcon, "Student", "Materials", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Tuition", WalletIcon, "Student", "Tuition", "Index", "Student"),
        Item("5. STUDENT PORTAL", "Student List", UsersIcon, "Admin", "Students", "Index", "Admin"),
        Item("5. STUDENT PORTAL", "Course Registration", PlusIcon, "Admin", "Registrations", "Index", "Admin"),
        Item("5. STUDENT PORTAL", "Weekly Timetable", CalendarIcon, "Admin", "Schedules", "Index", "Admin"),
        Item("5. STUDENT PORTAL", "Academic Results & GPA", ChartIcon, "Admin", "Results", "Index", "Admin"),
        Item("5. STUDENT PORTAL", "Full Transcript", TranscriptIcon, "Admin", "Results", "Transcript", "Admin"),
        Item("5. STUDENT PORTAL", "Training Program", CurriculumIcon, "Admin", "Results", "Curriculum", "Admin"),

        Item("ACCOUNT", "My Profile", ProfileIcon, "", "Account", "Profile", "Teacher", "Student")
    ];
    public IReadOnlyList<AppMenuItem> GetVisible(ClaimsPrincipal user) => Items
        .Where(item => item.Roles.Any(user.IsInRole))
        .Select(item => user.IsInRole("Admin") && item.Group == "5. STUDENT PORTAL"
            ? item with { Group = "5. STUDENTS" } : item).ToList();

    private static AppMenuItem Item(string group, string text, string icon, string area, string controller,
        string action, params string[] roles) => new(group, text, icon, area, controller, action,
            new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase));
}
