using System.Collections.Concurrent;
using System.Security.Cryptography;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class UserService(IUserRepository repository, IPasswordHasherService passwordHasher,
    IStudentContext students, FacultyContextCsv faculties)
{
    private sealed class PasswordAttempts
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public Queue<DateTimeOffset> Failures { get; } = new();
        public DateTimeOffset LockedUntil { get; set; }
    }

    private static readonly ConcurrentDictionary<int, PasswordAttempts> Attempts = new();
    private const string TemporaryPasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    public Task<IReadOnlyList<User>> GetUsers(CancellationToken token = default) => repository.GetAllAsync(token);
    public async Task<User?> GetById(int id, CancellationToken token = default) =>
        (await repository.GetAllAsync(token)).FirstOrDefault(x => x.Id == id);
    public async Task AddUser(User user, string password, CancellationToken token = default) { user.PasswordHash = passwordHasher.Hash(password); await repository.AddAsync(user, token); }
    public Task UpdateUser(User user, CancellationToken token = default) => repository.UpdateAsync(user, token);

    public async Task<RuleResult> ChangeRole(int id, string role, string? relatedEntityId, CancellationToken token = default)
    {
        var accounts = await repository.GetAllAsync(token);
        var user = accounts.FirstOrDefault(x => x.Id == id);
        if (user is null) return RuleResult.Failure("Account not found.");
        if (role is not ("Admin" or "Teacher" or "Student")) return RuleResult.Failure("Invalid role.");
        if (user.Role.Equals(role, StringComparison.OrdinalIgnoreCase)) return RuleResult.Success("The role is unchanged.");
        if (user.Role is "Teacher" or "Student")
            return RuleResult.Failure("Cannot change the role: the current Lecturer/Student profile would be orphaned.");
        relatedEntityId = relatedEntityId?.Trim() ?? "";
        if (role == "Teacher" && await faculties.GetByCode(relatedEntityId, token) is null)
            return RuleResult.Failure("The lecturer profile code does not exist. Create the profile in the Lecturer List first.");
        if (role == "Student" && await students.GetByCode(relatedEntityId, token) is null)
            return RuleResult.Failure("The student profile code does not exist. Create the profile in the Student List first.");
        if (accounts.Any(x => x.Id != id && x.Role.Equals(role, StringComparison.OrdinalIgnoreCase) &&
            x.RelatedEntityId.Equals(relatedEntityId, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("This profile is already linked to another account.");
        user.Role = role;
        user.RelatedEntityId = relatedEntityId;
        await repository.UpdateAsync(user, token);
        return RuleResult.Success("Role and profile link updated.");
    }

    public async Task<RuleResult> UpdateContact(int id, string email, string? phone, CancellationToken token = default)
    {
        var user = await GetById(id, token);
        if (user is null) return RuleResult.Failure("Account not found.");
        email = email.Trim();
        phone = phone?.Trim();

        if (user.Role == "Student")
        {
            var student = await students.GetByCode(user.RelatedEntityId, token);
            if (student is null) return RuleResult.Failure("Linked student profile not found.");
            var oldStudentEmail = student.Email;
            var oldPhone = student.Phone;
            student.Email = email;
            student.Phone = phone ?? string.Empty;
            await students.UpdateStudent(student.StudentCode, student, token);
            try { user.Email = email; await repository.UpdateAsync(user, token); }
            catch
            {
                student.Email = oldStudentEmail; student.Phone = oldPhone;
                try { await students.UpdateStudent(student.StudentCode, student, CancellationToken.None); } catch { }
                throw;
            }
        }
        else if (user.Role == "Teacher")
        {
            var faculty = (await faculties.GetAllAsync(token)).FirstOrDefault(x =>
                x.FacultyCode.Equals(user.RelatedEntityId, StringComparison.OrdinalIgnoreCase));
            if (faculty is not null)
            {
                var oldFacultyEmail = faculty.Email;
                var oldPhone = faculty.Phone;
                faculty.Email = email;
                faculty.Phone = phone ?? string.Empty;
                await faculties.UpdateAsync(faculty, token);
                try { user.Email = email; await repository.UpdateAsync(user, token); }
                catch
                {
                    faculty.Email = oldFacultyEmail; faculty.Phone = oldPhone;
                    try { await faculties.UpdateAsync(faculty, CancellationToken.None); } catch { }
                    throw;
                }
            }
            else { user.Email = email; await repository.UpdateAsync(user, token); }
        }
        else { user.Email = email; await repository.UpdateAsync(user, token); }
        return RuleResult.Success("Contact details updated.");
    }

    public async Task<RuleResult> ChangePassword(int id, string oldPassword, string newPassword, CancellationToken token = default)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8)
            return RuleResult.Failure("The new password must be at least 8 characters.");
        var state = Attempts.GetOrAdd(id, _ => new PasswordAttempts());
        await state.Gate.WaitAsync(token);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (state.LockedUntil > now)
                return RuleResult.Failure($"Password change is locked until {state.LockedUntil.ToLocalTime():HH:mm} after more than 5 wrong attempts in 15 minutes.");
            var user = await GetById(id, token);
            if (user is null) return RuleResult.Failure("Account not found.");
            if (!passwordHasher.Verify(oldPassword, user.PasswordHash))
            {
                while (state.Failures.TryPeek(out var first) && now - first >= TimeSpan.FromMinutes(15)) state.Failures.Dequeue();
                state.Failures.Enqueue(now);
                if (state.Failures.Count > 5)
                {
                    state.LockedUntil = now.AddMinutes(15);
                    state.Failures.Clear();
                    return RuleResult.Failure("Wrong more than 5 times. Password change is locked for 15 minutes.");
                }
                return RuleResult.Failure("Incorrect old password.");
            }
            if (passwordHasher.Verify(newPassword, user.PasswordHash))
                return RuleResult.Failure("The new password must differ from the old one.");
            user.PasswordHash = passwordHasher.Hash(newPassword);
            await repository.UpdateAsync(user, token);
            state.Failures.Clear();
            state.LockedUntil = default;
            return RuleResult.Success("Password changed.");
        }
        finally { state.Gate.Release(); }
    }

    /// <summary>Admin sets a new password for the login account linked to a student or faculty record.</summary>
    public async Task<(RuleResult Result, User? User)> SetPasswordForProfile(string role, string relatedCode, string? newPassword, CancellationToken token = default)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8) return (RuleResult.Failure("The new password must be at least 8 characters."), null);
        var user = (await repository.GetAllAsync(token)).FirstOrDefault(x =>
            x.Role.Equals(role, StringComparison.OrdinalIgnoreCase) && x.RelatedEntityId.Equals(relatedCode?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (user is null) return (RuleResult.Failure("This profile has no login account yet."), null);
        var state = Attempts.GetOrAdd(user.Id, _ => new PasswordAttempts());
        await state.Gate.WaitAsync(token);
        try
        {
            user.PasswordHash = passwordHasher.Hash(newPassword);
            await repository.UpdateAsync(user, token);
            state.Failures.Clear();
            state.LockedUntil = default;
        }
        finally { state.Gate.Release(); }
        return (RuleResult.Success($"New password set for account {user.Username}."), user);
    }

    public async Task<string> ResetPassword(int id, CancellationToken token = default)
    {
        var state = Attempts.GetOrAdd(id, _ => new PasswordAttempts());
        await state.Gate.WaitAsync(token);
        try
        {
            var user = await GetById(id, token) ?? throw new KeyNotFoundException("Account not found.");
            var password = new string(Enumerable.Range(0, 10)
                .Select(_ => TemporaryPasswordAlphabet[RandomNumberGenerator.GetInt32(TemporaryPasswordAlphabet.Length)]).ToArray());
            user.PasswordHash = passwordHasher.Hash(password);
            await repository.UpdateAsync(user, token);
            state.Failures.Clear();
            state.LockedUntil = default;
            return password;
        }
        finally { state.Gate.Release(); }
    }
}
