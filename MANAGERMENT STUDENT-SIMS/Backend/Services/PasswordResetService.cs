using System.Security.Cryptography;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>
/// "Forgot password": a random one-time token valid for 30 minutes, stored only as a SHA-256 hash and e-mailed as a link.
/// </summary>
public sealed class PasswordResetService(IUserRepository users, IPasswordResetContext resets, IPasswordHasherService hasher, IEmailSender email,
    IStudentContext students, FacultyContextCsv faculties)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private const int MaxRequestsPer15Minutes = 3;
    private const int MaxFailedVerifications = 5;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<DateTime>> FailedVerifications = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// "Forgot password" without e-mail: the user proves who they are with login code + e-mail on file + date of birth
    /// (student) or phone (faculty). On a match a one-time token (30 minutes, stored hashed) is issued for the reset page.
    /// At most 5 failed tries per login code and per IP in 15 minutes; failures give one generic message.
    /// </summary>
    public async Task<(bool Ok, string? RawToken, string? Error, User? User)> VerifyIdentityAsync(
        string? username, string? emailAddress, DateOnly? dateOfBirth, string? phone, string clientIp, CancellationToken token = default)
    {
        const string mismatch = "The details do not match the profile. Check again or contact the Academic Office.";
        username = (username ?? string.Empty).Trim();
        emailAddress = (emailAddress ?? string.Empty).Trim();
        var now = DateTime.Now;
        if (IsLocked(username, now) || IsLocked("ip:" + clientIp, now))
            return (false, null, "Too many wrong attempts. Please try again in 15 minutes.", null);

        var user = (await users.GetAllAsync(token)).FirstOrDefault(x => x.Status == AccountStatus.Active
            && x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)
            && x.Email.Trim().Equals(emailAddress, StringComparison.OrdinalIgnoreCase));
        var matched = false;
        if (user?.Role == "Student")
        {
            var student = await students.GetByCode(user.RelatedEntityId, token);
            matched = student is not null && dateOfBirth is { } dob && student.DateOfBirth == dob;
        }
        else if (user?.Role == "Teacher")
        {
            var faculty = await faculties.GetByCode(user.RelatedEntityId, token);
            matched = faculty is not null && Digits(phone).Length >= 8 && Digits(phone) == Digits(faculty.Phone);
        }
        if (!matched || user is null)
        {
            RecordFailure(username, now); RecordFailure("ip:" + clientIp, now);
            return (false, null, mismatch, user);
        }

        FailedVerifications.TryRemove(username, out _);
        var raw = Base64Url(RandomNumberGenerator.GetBytes(32));
        await resets.Add(new PasswordResetToken { UserId = user.Id, TokenHash = Hash(raw), CreatedAt = now, ExpiresAt = now.Add(Lifetime) }, token);
        return (true, raw, null, user);
    }

    private static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsDigit).ToArray());

    private static bool IsLocked(string key, DateTime now)
    {
        if (!FailedVerifications.TryGetValue(key, out var list)) return false;
        lock (list) { list.RemoveAll(x => x < now.AddMinutes(-15)); return list.Count >= MaxFailedVerifications; }
    }

    private static void RecordFailure(string key, DateTime now)
    {
        var list = FailedVerifications.GetOrAdd(key, _ => []);
        lock (list) list.Add(now);
    }

    /// <summary>
    /// Sends a reset link when the e-mail belongs to an active account. Returns the matched user id for auditing;
    /// callers must show the same message either way so the page does not reveal which e-mails exist.
    /// </summary>
    /// <summary>True while e-mails are only written to the log (no SMTP configured yet).</summary>
    public bool EmailIsLogOnly => email is LogEmailSender;

    public async Task<(int? UserId, string? Link, bool SendFailed)> RequestAsync(string emailAddress, Func<string, string> buildLink, CancellationToken token = default)
    {
        emailAddress = (emailAddress ?? string.Empty).Trim();
        if (emailAddress.Length == 0) return (null, null, false);
        var user = (await users.GetAllAsync(token)).FirstOrDefault(x =>
            x.Status == AccountStatus.Active && x.Email.Trim().Equals(emailAddress, StringComparison.OrdinalIgnoreCase));
        if (user is null) return (null, null, false);

        var now = DateTime.Now;
        var recent = (await resets.GetAll(token)).Count(x => x.UserId == user.Id && x.CreatedAt > now.AddMinutes(-15));
        if (recent >= MaxRequestsPer15Minutes) return (user.Id, null, false);

        var raw = Base64Url(RandomNumberGenerator.GetBytes(32));
        await resets.Add(new PasswordResetToken { UserId = user.Id, TokenHash = Hash(raw), CreatedAt = now, ExpiresAt = now.Add(Lifetime) }, token);
        var link = buildLink(raw);
        try
        {
            await email.SendAsync(user.Email, "SIMS password reset",
                $"Hello {user.FullName},\n\nYou (or someone) just requested a password reset for account {user.Username} on the SIMS system.\n\n" +
                $"Open the link below to set a new password. The link is valid for {Lifetime.TotalMinutes:0} minutes and can be used only once:\n{link}\n\n" +
                "If you did not request a password reset, ignore this email; your current password stays the same.\n\nAcademic Office - SIMS", token);
        }
        catch (EmailDeliveryException) { return (user.Id, link, true); }
        return (user.Id, link, false);
    }

    /// <summary>Whether the link is still usable (for showing the form); the real check happens again in <see cref="ResetAsync"/>.</summary>
    public async Task<bool> IsValidAsync(string? rawToken, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return false;
        var hash = Hash(rawToken);
        var now = DateTime.Now;
        return (await resets.GetAll(token)).Any(x => x.TokenHash == hash && x.UsedAt is null && x.ExpiresAt > now);
    }

    public async Task<(RuleResult Result, User? User)> ResetAsync(string? rawToken, string? newPassword, string? confirmPassword, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return (RuleResult.Failure("Invalid password reset link."), null);
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 8) return (RuleResult.Failure("The new password must be at least 8 characters."), null);
        if (newPassword != confirmPassword) return (RuleResult.Failure("The confirmation password does not match."), null);
        var userId = await resets.Consume(Hash(rawToken), DateTime.Now, token);
        if (userId is null) return (RuleResult.Failure("The password reset link is invalid, already used or expired. Please request a new one."), null);
        var user = (await users.GetAllAsync(token)).FirstOrDefault(x => x.Id == userId);
        if (user is null || user.Status != AccountStatus.Active) return (RuleResult.Failure("The account is no longer active."), null);
        user.PasswordHash = hasher.Hash(newPassword);
        await users.UpdateAsync(user, token);
        return (RuleResult.Success("Password reset. You can sign in with your new password."), user);
    }

    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
