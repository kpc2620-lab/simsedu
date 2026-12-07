using System.Security.Claims;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Controllers;

public sealed class AccountController(
    IAccountAuthenticationService authenticationService,
    IAuditLogService auditLogs,
    UserService users,
    IStudentContext students,
    FacultyContextCsv faculties,
    PasswordResetService passwordResets,
    IConfiguration configuration,
    IEnrollmentContext enrollments,
    IClassSectionContext sections,
    ICourseContext courses,
    IWebHostEnvironment environment) : Controller
{
    public const string ExternalScheme = "SIMS.External";
    private const string GoogleScheme = "Google";

    private bool GoogleEnabled => !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientId"])
        && !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientSecret"]);

    /// <summary>Sends the user to Google. Only works when Google ClientId/ClientSecret are configured.</summary>
    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult GoogleLogin(string? returnUrl)
    {
        if (!GoogleEnabled) { TempData["LoginError"] = "Google sign-in is not configured."; return RedirectToAction(nameof(Login)); }
        var redirect = Url.Action(nameof(GoogleCallback), new { returnUrl });
        return Challenge(new AuthenticationProperties { RedirectUri = redirect }, GoogleScheme);
    }

    /// <summary>
    /// Google has confirmed the user owns the e-mail. The e-mail must match exactly one active account that the Admin
    /// created (Student List / Lecturer); otherwise access is refused.
    /// </summary>
    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> GoogleCallback(string? returnUrl, CancellationToken cancellationToken)
    {
        var external = await HttpContext.AuthenticateAsync(ExternalScheme);
        await HttpContext.SignOutAsync(ExternalScheme);
        var email = external.Principal?.FindFirstValue(ClaimTypes.Email)?.Trim();
        if (!external.Succeeded || string.IsNullOrWhiteSpace(email))
        {
            TempData["LoginError"] = "No email was received from Google. Please try again.";
            return RedirectToAction(nameof(Login));
        }
        var allowedDomain = configuration["Authentication:Google:AllowedDomain"]?.Trim().TrimStart('@');
        if (!string.IsNullOrEmpty(allowedDomain) && !email.EndsWith("@" + allowedDomain, StringComparison.OrdinalIgnoreCase))
        {
            await WriteAuditAsync(email, "Unknown", "GoogleLoginRejected", "Google email is outside the allowed domain", cancellationToken);
            TempData["LoginError"] = $"Only emails accepted @{allowedDomain}.";
            return RedirectToAction(nameof(Login));
        }
        var matches = (await users.GetUsers(cancellationToken)).Where(x => x.Email.Trim().Equals(email, StringComparison.OrdinalIgnoreCase)).ToList();
        var user = matches.Count == 1 ? matches[0] : null;
        if (user is null || user.Status != AccountStatus.Active)
        {
            await WriteAuditAsync(email, "Unknown", "GoogleLoginRejected",
                matches.Count > 1 ? "Google email matches multiple accounts" : user is null ? "Google email is not on the list" : "The account is inactive", cancellationToken);
            TempData["LoginError"] = matches.Count > 1
                ? "This email is linked to multiple accounts. Contact the Academic Office to check."
                : user is null ? $"Email {email} has not been given an account by the school. Send this email to the Academic Office."
                : "The account is locked or disabled.";
            return RedirectToAction(nameof(Login));
        }
        await SignInUserAsync(user);
        await WriteAuditAsync(user.Username, user.Role, "GoogleLoginSuccess", "Sign in with Google", cancellationToken);
        if (user.Role != "Teacher" && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return RedirectForRole(user.Role);
    }

    private Task SignInUserAsync(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role),
            new("username", user.Username)
        };
        if (!string.IsNullOrWhiteSpace(user.RelatedEntityId)) claims.Add(new("related_entity_id", user.RelatedEntityId));
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = false });
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult ForgotPassword() => View();

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(string? username, string? email, DateOnly? dateOfBirth, string? phone, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email))
        {
            ViewData["Error"] = "Enter your username and email.";
            return View();
        }
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var (ok, rawToken, error, user) = await passwordResets.VerifyIdentityAsync(username, email, dateOfBirth, phone, ip, cancellationToken);
        // Never log the date of birth, phone or token.
        await WriteAuditAsync(username ?? string.Empty, user?.Role ?? "Unknown", ok ? "PasswordResetVerified" : "PasswordResetVerifyFailed",
            ok ? "Forgot-password verification succeeded" : "Forgot-password verification failed", cancellationToken);
        if (!ok)
        {
            ViewData["Error"] = error;
            return View();
        }
        // Show the new-password form directly; the one-time token stays in a hidden field, not in the URL.
        ViewData["Token"] = rawToken;
        return View(nameof(ResetPassword));
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? token, CancellationToken cancellationToken)
    {
        var valid = await passwordResets.IsValidAsync(token, cancellationToken);
        ViewData["Token"] = valid ? token : string.Empty; // the form is hidden for a bad link
        if (!valid) ViewData["Error"] = "The password reset link is invalid, already used or expired. Please request a new one.";
        return View();
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(string? token, string? newPassword, string? confirmPassword, CancellationToken cancellationToken)
    {
        var (result, user) = await passwordResets.ResetAsync(token, newPassword, confirmPassword, cancellationToken);
        if (!result.IsSuccess)
        {
            ViewData["Token"] = token ?? string.Empty;
            ViewData["Error"] = result.Message;
            return View();
        }
        await WriteAuditAsync(user!.Username, user.Role, "PasswordResetCompleted", "Password reset via the forgot-password link", cancellationToken);
        TempData["LoginNotice"] = result.Message;
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectForRole(User.FindFirstValue(ClaimTypes.Role));
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await authenticationService.ValidateCredentialsAsync(model.Username, model.Password, cancellationToken);
        if (user is null)
        {
            await WriteAuditAsync(model.Username, "Unknown", "LoginFailed", "Sign-in failed", cancellationToken);
            ModelState.AddModelError(string.Empty, "Incorrect username or password.");
            return View(model);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role),
            new("username", user.Username)
        };
        if (!string.IsNullOrWhiteSpace(user.RelatedEntityId)) claims.Add(new("related_entity_id", user.RelatedEntityId));

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = false });

        await WriteAuditAsync(user.Username, user.Role, "LoginSuccess", "Signed in successfully", cancellationToken);

        if (user.Role != "Teacher" && Url.IsLocalUrl(model.ReturnUrl)) return LocalRedirect(model.ReturnUrl);
        return RedirectForRole(user.Role);
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [Authorize]
    [HttpGet]
    public IActionResult AccessDenied(string? returnUrl)
    {
        // Reached when a page or action is refused (e.g. a permission removed in the Permission Matrix):
        // say why on the page the user lands on, instead of silently bouncing them back.
        if (User.Identity?.IsAuthenticated != true) return RedirectToAction(nameof(Login));
        TempData["AccessDenied"] = "You do not have permission for that page or action. Ask an administrator if you need access.";
        var role = User.FindFirstValue(ClaimTypes.Role);
        // If the refused page is the role's own home (e.g. a student without "Đăng ký học phần → Xem"),
        // sending them home would be refused again and loop forever, so land on My Profile instead.
        var home = role is "Admin" or "Teacher" or "Student" ? "/" + role : null;
        var path = (returnUrl ?? string.Empty).Split('?')[0].TrimEnd('/');
        if (home is not null && (path.Equals(home, StringComparison.OrdinalIgnoreCase)
            || path.Equals(home + "/Home", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(home + "/Home/", StringComparison.OrdinalIgnoreCase)))
            return RedirectToAction(nameof(Profile));
        return RedirectForRole(role);
    }

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Profile(CancellationToken cancellationToken)
    {
        var id = CurrentUserId();
        var account = await users.GetById(id, cancellationToken);
        if (account is null) return NotFound();
        Student? student = null;
        Faculty? faculty = null;
        if (account.Role == "Student") student = await students.GetByCode(account.RelatedEntityId, cancellationToken);
        if (account.Role == "Teacher") faculty = (await faculties.GetAllAsync(cancellationToken))
            .FirstOrDefault(x => x.FacultyCode.Equals(account.RelatedEntityId, StringComparison.OrdinalIgnoreCase));
        // Read-only summary numbers shown on the profile page.
        int sectionCount = 0, studentCount = 0, registeredCredits = 0;
        if (student is not null || faculty is not null)
        {
            var allSections = await sections.GetAll(cancellationToken);
            var registered = (await enrollments.GetAll(cancellationToken)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
            if (faculty is not null)
            {
                var codes = allSections.Where(x => x.FacultyCode.Equals(faculty.FacultyCode, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
                sectionCount = codes.Count;
                studentCount = registered.Where(x => codes.Contains(x.SectionCode)).Select(x => x.StudentCode).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            }
            else
            {
                var mine = registered.Where(x => x.StudentCode.Equals(student!.StudentCode, StringComparison.OrdinalIgnoreCase)).ToList();
                sectionCount = mine.Count;
                var credits = (await courses.GetAll(cancellationToken)).ToDictionary(x => x.CourseCode, x => x.TotalCredits, StringComparer.OrdinalIgnoreCase);
                var courseBySection = allSections.ToDictionary(x => x.SectionCode, x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
                registeredCredits = mine.Sum(x => courseBySection.TryGetValue(x.SectionCode, out var c) && credits.TryGetValue(c, out var n) ? n : 0);
            }
        }
        return View(new ProfileViewModel
        {
            AccountStatus = account.Status, LastLogin = account.LastLogin, HasAvatar = FindAvatar(id) is not null,
            SectionCount = sectionCount, StudentCount = studentCount, RegisteredCredits = registeredCredits,
            FullName = account.FullName, Username = account.Username, Role = account.Role,
            // The student/faculty record is kept up to date by Admin; the account (dbo.Users) may hold an older department.
            DepartmentName = FirstNonEmpty(student?.DepartmentName, faculty?.DepartmentName, account.DepartmentName),
            Email = account.Email,
            Phone = student?.Phone ?? faculty?.Phone ?? string.Empty,
            HasPhone = student is not null || faculty is not null,
            RelatedCode = student?.StudentCode ?? faculty?.FacultyCode ?? account.RelatedEntityId,
            ClassName = student?.ClassName ?? string.Empty, Major = student?.Major ?? string.Empty,
            Cohort = student?.Cohort ?? string.Empty, DateOfBirth = student?.DateOfBirth,
            Gender = student?.Gender ?? string.Empty, AcademicStatus = student?.AcademicStatus,
            CumulativeCredits = student?.CumulativeCredits, Cpa = student?.Cpa,
            AcademicDegree = faculty?.AcademicDegree ?? string.Empty
        });
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? string.Empty;

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(ProfileContactInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ProfileError"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Profile));
        }
        var result = await users.UpdateContact(CurrentUserId(), input.Email, input.Phone, cancellationToken);
        if (!result.IsSuccess) TempData["ProfileError"] = result.Message;
        else
        {
            TempData["ProfileSuccess"] = result.Message;
            await WriteAuditAsync(User.FindFirstValue("username") ?? string.Empty,
                User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, "UpdateProfile", "Update contact details", cancellationToken);
        }
        return RedirectToAction(nameof(Profile));
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ProfileError"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Profile));
        }
        var result = await users.ChangePassword(CurrentUserId(), input.OldPassword, input.NewPassword, cancellationToken);
        TempData[result.IsSuccess ? "ProfileSuccess" : "ProfileError"] = result.Message;
        await WriteAuditAsync(User.FindFirstValue("username") ?? string.Empty,
            User.FindFirstValue(ClaimTypes.Role) ?? string.Empty,
            result.IsSuccess ? "ChangePassword" : "ChangePasswordFailed",
            result.IsSuccess ? "Password changed" : "Password change request rejected", cancellationToken);
        return RedirectToAction(nameof(Profile));
    }

    // ---- Profile picture: lưu ở App_Data/avatars/{userId}.{jpg|png|webp}, không cần đổi file CSV ----
    private const long MaxAvatarBytes = 2 * 1024 * 1024;
    private static readonly string[] AvatarExtensions = [".jpg", ".png", ".webp"];
    private string AvatarDirectory => Path.Combine(environment.ContentRootPath, "App_Data", "avatars");
    private string? FindAvatar(int userId) => userId <= 0 ? null : AvatarExtensions
        .Select(ext => Path.Combine(AvatarDirectory, $"{userId}{ext}")).FirstOrDefault(System.IO.File.Exists);

    /// <summary>Profile picture của người đang đăng nhập (dùng cho trang hồ sơ and thanh trên cùng).</summary>
    [Authorize]
    [HttpGet]
    public IActionResult Avatar()
    {
        var path = FindAvatar(CurrentUserId());
        if (path is null) return NotFound();
        Response.Headers.CacheControl = "private, no-cache";
        var type = Path.GetExtension(path) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return PhysicalFile(path, type);
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> UploadAvatar(IFormFile? avatar, CancellationToken cancellationToken)
    {
        var id = CurrentUserId();
        if (id <= 0) return Forbid();
        if (avatar is null || avatar.Length == 0) { TempData["ProfileError"] = "Choose an image."; return RedirectToAction(nameof(Profile)); }
        if (avatar.Length > MaxAvatarBytes) { TempData["ProfileError"] = "Image max 2 MB."; return RedirectToAction(nameof(Profile)); }

        // Check the real file content, not just the file name.
        var header = new byte[12];
        await using (var probe = avatar.OpenReadStream()) { _ = await probe.ReadAsync(header, cancellationToken); }
        var ext = header switch
        {
            [0xFF, 0xD8, 0xFF, ..] => ".jpg",
            [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
            [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50] => ".webp",
            _ => null
        };
        if (ext is null) { TempData["ProfileError"] = "Only JPG, PNG or WEBP images are accepted."; return RedirectToAction(nameof(Profile)); }

        Directory.CreateDirectory(AvatarDirectory);
        var target = Path.Combine(AvatarDirectory, $"{id}{ext}");
        var temp = target + ".tmp";
        await using (var output = System.IO.File.Create(temp)) { await avatar.CopyToAsync(output, cancellationToken); }
        foreach (var old in AvatarExtensions.Select(e => Path.Combine(AvatarDirectory, $"{id}{e}")).Where(p => p != target && System.IO.File.Exists(p)))
            System.IO.File.Delete(old);
        System.IO.File.Move(temp, target, overwrite: true);

        await WriteAuditAsync(User.FindFirstValue("username") ?? User.Identity?.Name ?? string.Empty,
            User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, "UpdateAvatar", "Update profile picture", cancellationToken);
        TempData["ProfileSuccess"] = "Profile picture updated.";
        return RedirectToAction(nameof(Profile));
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveAvatar(CancellationToken cancellationToken)
    {
        var path = FindAvatar(CurrentUserId());
        if (path is not null)
        {
            System.IO.File.Delete(path);
            await WriteAuditAsync(User.FindFirstValue("username") ?? User.Identity?.Name ?? string.Empty,
                User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, "RemoveAvatar", "Remove profile picture", cancellationToken);
            TempData["ProfileSuccess"] = "Profile picture removed.";
        }
        return RedirectToAction(nameof(Profile));
    }

    private int CurrentUserId() => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private IActionResult RedirectForRole(string? role) => role switch
    {
        "Admin" => RedirectToAction("Index", "Home", new { area = "Admin" }),
        "Teacher" => RedirectToAction("Index", "Home", new { area = "Teacher" }),
        "Student" => RedirectToAction("Index", "Home", new { area = "Student" }),
        // Unknown role: answer 403 instead of redirecting to AccessDenied, which would redirect back here forever.
        _ => StatusCode(StatusCodes.Status403Forbidden)
    };

    private Task WriteAuditAsync(string username, string role, string action, string details, CancellationToken cancellationToken) =>
        auditLogs.AddAsync(new AuditLog
        {
            Id = $"LOG{DateTime.UtcNow:yyyyMMddHHmmssfff}{Guid.NewGuid():N}"[..28],
            Timestamp = DateTime.Now,
            Username = username.Trim(),
            Role = role,
            Action = action,
            EntityType = "Authentication",
            Details = details,
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"
        }, cancellationToken);
}
