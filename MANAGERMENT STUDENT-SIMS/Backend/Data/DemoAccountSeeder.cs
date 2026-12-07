using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;

namespace MANAGERMENT_STUDENT_SIMS.Data;

/// <summary>
/// Demo hosting only (GitHub Codespaces): when DemoAccounts:Enabled is true and the database has no accounts yet,
/// creates one Admin plus a login for every sample lecturer and student, so a fresh copy can be tried at once.
/// It never runs on a database that already has accounts, and it is off unless the setting is turned on.
/// </summary>
public sealed class DemoAccountSeeder(IConfiguration configuration, IUserRepository users, StudentContextCsv students,
    FacultyContextCsv faculties, IPasswordHasherService hasher, ILogger<DemoAccountSeeder> logger)
{
    public async Task SeedAsync(CancellationToken token = default)
    {
        if (!configuration.GetValue<bool>("DemoAccounts:Enabled")) return;
        if ((await users.GetAllAsync(token)).Count > 0) return;

        var adminPassword = configuration["DemoAccounts:AdminPassword"] ?? "Admin@123456";
        var teacherHash = hasher.Hash(configuration["DemoAccounts:TeacherPassword"] ?? "Teacher@123456");
        var studentHash = hasher.Hash(configuration["DemoAccounts:StudentPassword"] ?? "Student@123456");
        var lecturers = await faculties.GetAll(token);
        var learners = await students.GetAll(token);
        var usedIds = lecturers.Select(x => x.Id).Concat(learners.Select(x => x.Id)).ToHashSet();
        var adminId = usedIds.Contains(1) ? usedIds.Max() + 1 : 1;

        await users.AddAsync(new Admin { Id = adminId, Username = "admin", FullName = "SIMS Administrator", Email = "admin@demo.sims",
            PasswordHash = hasher.Hash(adminPassword), Role = "Admin", DepartmentName = "Academic Office", Status = AccountStatus.Active }, token);
        foreach (var f in lecturers)
            await users.AddAsync(new Faculty { Id = f.Id, FacultyCode = f.FacultyCode, Username = f.FacultyCode, FullName = f.FullName,
                Email = f.Email, PasswordHash = teacherHash, Role = "Teacher", DepartmentName = f.DepartmentName,
                RelatedEntityId = f.FacultyCode, Status = AccountStatus.Active }, token);
        foreach (var s in learners)
            await users.AddAsync(new Student { Id = s.Id, StudentCode = s.StudentCode, Username = s.StudentCode, FullName = s.FullName,
                Email = s.Email, PasswordHash = studentHash, Role = "Student", DepartmentName = s.DepartmentName,
                RelatedEntityId = s.StudentCode, Status = AccountStatus.Active }, token);
        logger.LogInformation("Demo accounts created: admin, {Lecturers} lecturer(s), {Students} student(s).", lecturers.Count, learners.Count);
    }
}
