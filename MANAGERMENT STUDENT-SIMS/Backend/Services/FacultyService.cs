using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class FacultyService(IFacultyContext faculties, IUserRepository users, IPasswordHasherService hasher,
    ClassSectionContextCsv sections)
{
    private static readonly SemaphoreSlim CreateGate = new(1, 1);
    public Task<IReadOnlyList<Faculty>> GetAll(CancellationToken token = default) => faculties.GetAll(token);
    public Task<Faculty?> GetByCode(string code, CancellationToken token = default) => faculties.GetByCode(code, token);

    public async Task<string> NextCode(CancellationToken token = default)
    {
        var existing = await faculties.GetAll(token);
        var width = Math.Max(3, existing.Select(x => x.FacultyCode.StartsWith("GV", StringComparison.OrdinalIgnoreCase)
            ? x.FacultyCode.Length - 2 : 0).DefaultIfEmpty().Max());
        var next = existing.Select(x => x.FacultyCode.StartsWith("GV", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(x.FacultyCode[2..], out var n) ? n : 0).DefaultIfEmpty().Max() + 1;
        return "GV" + next.ToString($"D{width}");
    }

    public async Task<Faculty> Create(Faculty faculty, string username, string password, CancellationToken token = default)
    {
        await CreateGate.WaitAsync(token);
        try
        {
        username = username.Trim();
        if (password.Length < 8) throw new InvalidOperationException("The initial password must be at least 8 characters.");
        var existing = await faculties.GetAll(token);
        var accounts = await users.GetAllAsync(token);
        var expectedCode = await NextCode(token);
        if (!faculty.FacultyCode.Equals(expectedCode, StringComparison.OrdinalIgnoreCase) ||
            existing.Any(x => x.FacultyCode.Equals(faculty.FacultyCode, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"The lecturer code has changed. Please reload to get {expectedCode}.");
        if (accounts.Any(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The username already exists.");
        if (accounts.Any(x => x.Email.Equals(faculty.Email, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The email is already used by another account.");
        var hash = hasher.Hash(password);
        faculty.Id = Math.Max(existing.Select(x => x.Id).DefaultIfEmpty().Max(), accounts.Select(x => x.Id).DefaultIfEmpty().Max()) + 1;
        faculty.Username = username;
        faculty.Role = "Teacher";
        faculty.RelatedEntityId = faculty.FacultyCode;
        faculty.Status = AccountStatus.Active;
        await faculties.AddFaculty(faculty, token);
        try
        {
            await users.AddAsync(new Faculty { Id = faculty.Id, FacultyCode = faculty.FacultyCode,
                Username = username, FullName = faculty.FullName, Email = faculty.Email,
                PasswordHash = hash, Role = "Teacher", DepartmentName = faculty.DepartmentName,
                RelatedEntityId = faculty.FacultyCode, Status = AccountStatus.Active }, token);
        }
        catch
        {
            await faculties.DeleteFaculty(faculty.Id, CancellationToken.None);
            throw;
        }
        return faculty;
        }
        finally { CreateGate.Release(); }
    }

    public async Task Update(Faculty changed, CancellationToken token = default)
    {
        var current = await faculties.GetByCode(changed.FacultyCode, token)
            ?? throw new KeyNotFoundException("Lecturer not found.");
        var account = (await users.GetAllAsync(token)).FirstOrDefault(x => x.Role == "Teacher" &&
            x.RelatedEntityId.Equals(current.FacultyCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The profile has no linked account.");
        var old = new Faculty { Id = current.Id, FacultyCode = current.FacultyCode, FullName = current.FullName,
            AcademicDegree = current.AcademicDegree, DepartmentName = current.DepartmentName, Email = current.Email,
            Phone = current.Phone, Username = current.Username, Role = current.Role, RelatedEntityId = current.RelatedEntityId,
            Status = current.Status };
        current.FullName = changed.FullName; current.AcademicDegree = changed.AcademicDegree;
        current.DepartmentName = changed.DepartmentName; current.Email = changed.Email; current.Phone = changed.Phone;
        await faculties.UpdateFaculty(current, token);
        try
        {
            account.FullName = current.FullName; account.DepartmentName = current.DepartmentName; account.Email = current.Email;
            await users.UpdateAsync(account, token);
        }
        catch { await faculties.UpdateFaculty(old, CancellationToken.None); throw; }
    }

    public async Task<RuleResult> Disable(string code, CancellationToken token = default)
    {
        var faculty = await faculties.GetByCode(code, token);
        if (faculty is null) return RuleResult.Failure("Lecturer not found.");
        if (faculty.Status == AccountStatus.Inactive) return RuleResult.Failure("The lecturer has been disabled.");
        var open = (await sections.GetAllAsync(token)).Where(x => x.FacultyCode.Equals(code, StringComparison.OrdinalIgnoreCase)
            && x.Status == SectionStatus.Open).Select(x => x.SectionCode).ToList();
        if (open.Count > 0) return RuleResult.Failure($"Lecturer has {open.Count} open classes: {string.Join(", ", open)}. Change the assigned lecturer first.");
        var user = (await users.GetAllAsync(token)).FirstOrDefault(x => x.Role == "Teacher" &&
            x.RelatedEntityId.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (user is null) return RuleResult.Failure("The profile has no linked account.");
        var previousStatus = user.Status;
        user.Status = AccountStatus.Inactive;
        await users.UpdateAsync(user, token);
        try
        {
            faculty.Status = AccountStatus.Inactive;
            await faculties.UpdateFaculty(faculty, token);
        }
        catch
        {
            user.Status = previousStatus;
            await users.UpdateAsync(user, CancellationToken.None);
            throw;
        }
        return RuleResult.Success("Lecturer account disabled.");
    }

    /// <summary>
    /// Deletes the lecturer profile and the linked login account. Refused while any class section, open or finished,
    /// still names this lecturer, so grades and attendance never lose their lecturer; disable the lecturer instead.
    /// </summary>
    public async Task<RuleResult> Delete(string code, CancellationToken token = default)
    {
        var faculty = await faculties.GetByCode(code, token);
        if (faculty is null) return RuleResult.Failure("Lecturer not found.");
        var assigned = (await sections.GetAllAsync(token))
            .Where(x => x.FacultyCode.Equals(code, StringComparison.OrdinalIgnoreCase)).Select(x => x.SectionCode).ToList();
        if (assigned.Count > 0)
            return RuleResult.Failure($"Cannot delete: lecturer is assigned to {assigned.Count} class section(s): {string.Join(", ", assigned.Take(5))}{(assigned.Count > 5 ? ", ..." : "")}. Reassign the classes or use Disable.");
        var accounts = (await users.GetAllAsync(token)).Where(x => x.Role == "Teacher" &&
            x.RelatedEntityId.Equals(code, StringComparison.OrdinalIgnoreCase)).ToList();
        var removed = new List<User>();
        try
        {
            foreach (var account in accounts) { await users.DeleteAsync(account.Id, token); removed.Add(account); }
            await faculties.DeleteFaculty(faculty.Id, token);
        }
        catch
        {
            // Put back any account already removed, so the profile and its login stay together.
            foreach (var account in removed) await users.AddAsync(account, CancellationToken.None);
            throw;
        }
        return RuleResult.Success($"Lecturer {faculty.FacultyCode} and the linked account were deleted.");
    }
}
