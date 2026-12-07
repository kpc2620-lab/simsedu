using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class PermissionService(IRoleContext roles, IPermissionContext permissions)
{
    public static readonly string[] Modules = ["Sinh viên", "Môn học", "Phân bổ & Gán học phần", "Người dùng",
        "Ma trận Phân quyền", "Lớp học phần", "Điểm danh", "Nhập điểm", "Đăng ký học phần",
        "Thời khóa biểu", "Kết quả học tập & GPA"];
    public static readonly string[] Actions = ["Xem", "Thêm mới", "Sửa", "Xóa", "Xuất file", "Phê duyệt/Khóa"];

    // Keys stay as stored in CSV; these are the English labels shown in the UI.
    private static readonly Dictionary<string, string> DisplayNames = new()
    {
        ["Sinh viên"] = "Students", ["Môn học"] = "Courses", ["Phân bổ & Gán học phần"] = "Allocation & Course Assignment",
        ["Người dùng"] = "Users", ["Ma trận Phân quyền"] = "Permission Matrix", ["Lớp học phần"] = "Class Sections",
        ["Điểm danh"] = "Attendance", ["Nhập điểm"] = "Grade Entry", ["Đăng ký học phần"] = "Course Registration",
        ["Thời khóa biểu"] = "Timetable", ["Kết quả học tập & GPA"] = "Academic Results & GPA",
        ["Xem"] = "View", ["Thêm mới"] = "Create", ["Sửa"] = "Edit", ["Xóa"] = "Delete",
        ["Xuất file"] = "Export", ["Phê duyệt/Khóa"] = "Approve/Lock"
    };

    public static string Display(string key) => DisplayNames.TryGetValue(key, out var name) ? name : key;

    public async Task<IReadOnlyList<Role>> GetRoles(CancellationToken token = default)
    {
        var all = await roles.GetAll(token);
        var granted = await permissions.GetAll(token);
        foreach (var role in all) role.Permissions = granted.Where(x => x.RoleName.Equals(role.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        return all;
    }
    public Task<IReadOnlyList<Permission>> GetPermissions(CancellationToken token = default) => permissions.GetAll(token);
    public async Task<bool> HasPermission(string role, string module, string action, CancellationToken token = default) =>
        (await permissions.GetAll(token)).Any(x => x.RoleName.Equals(role, StringComparison.OrdinalIgnoreCase)
            && x.Module.Equals(module, StringComparison.OrdinalIgnoreCase)
            && x.Action.Equals(action, StringComparison.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<string>> Save(string role, IReadOnlyList<Permission> next, CancellationToken token = default)
    {
        if (!(await roles.GetAll(token)).Any(x => x.Name.Equals(role, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Invalid role.");
        if (next.Any(x => !x.RoleName.Equals(role, StringComparison.OrdinalIgnoreCase) ||
            !Modules.Contains(x.Module) || !Actions.Contains(x.Action)))
            throw new InvalidOperationException("Invalid permission.");
        if (next.GroupBy(x => (x.Module, x.Action)).Any(x => x.Count() > 1))
            throw new InvalidOperationException("Duplicate permission.");
        if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase) &&
            new[] { "Ma trận Phân quyền", "Người dùng" }.Any(module =>
                new[] { "Xem", "Sửa" }.Any(action => !next.Any(x => x.Module == module && x.Action == action))))
            throw new InvalidOperationException("Admin's View or Edit rights on Permission Matrix and Users cannot be removed.");
        var old = (await permissions.GetAll(token)).Where(x => x.RoleName.Equals(role, StringComparison.OrdinalIgnoreCase))
            .Select(x => (x.Module, x.Action)).ToHashSet();
        var now = next.Select(x => (x.Module, x.Action)).ToHashSet();
        var changes = old.Except(now).Select(x => $"Revoked {Display(x.Action)}: {Display(x.Module)}")
            .Concat(now.Except(old).Select(x => $"Granted {Display(x.Action)}: {Display(x.Module)}")).Order().ToList();
        if (changes.Count > 0) await permissions.ReplaceForRole(role, next, token);
        return changes;
    }

    public static IReadOnlyList<Permission> SeedPermissions()
    {
        var result = new List<Permission>();
        void Add(string role, string module, params string[] actions) => result.AddRange(actions.Select(action =>
            new Permission { RoleName = role, Module = module, Action = action }));
        foreach (var module in Modules) Add("Admin", module, Actions);
        Add("Teacher", "Lớp học phần", "Xem");
        Add("Teacher", "Điểm danh", "Xem", "Sửa", "Xuất file", "Phê duyệt/Khóa");
        Add("Teacher", "Nhập điểm", "Xem", "Sửa", "Xuất file", "Phê duyệt/Khóa");
        Add("Student", "Đăng ký học phần", "Xem", "Thêm mới", "Xóa");
        Add("Student", "Thời khóa biểu", "Xem");
        Add("Student", "Kết quả học tập & GPA", "Xem", "Xuất file");
        return result;
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePermissionAttribute(string module, string action) : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) { context.Result = new ChallengeResult(); return; }
        var role = new[] { "Admin", "Teacher", "Student" }.FirstOrDefault(user.IsInRole);
        if (role is null || !await context.HttpContext.RequestServices.GetRequiredService<PermissionService>()
            .HasPermission(role, module, action, context.HttpContext.RequestAborted))
            context.Result = new ForbidResult();
    }
}
