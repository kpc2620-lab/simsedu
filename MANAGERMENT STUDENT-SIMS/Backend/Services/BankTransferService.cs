using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Hosting;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>Settings from the "BankTransfer" section.</summary>
public sealed class BankTransferOptions
{
    /// <summary>Path of the bank QR image under wwwroot. The image is personal and is git-ignored.</summary>
    public string QrImage { get; set; } = "/images/bank-qr.png";
    /// <summary>Demo only: seconds after the student opens the QR before the payment is treated as received.</summary>
    public int DemoConfirmSeconds { get; set; } = 15;
}

/// <summary>
/// Demo tuition payment by bank transfer. The student opens the QR, and the page asks the server every few seconds
/// whether the money has arrived. There is no bank connection, so after DemoConfirmSeconds the transfer is treated
/// as received and the outstanding balance of the semester is recorded as paid.
/// </summary>
public sealed class BankTransferService(Microsoft.Extensions.Options.IOptions<BankTransferOptions> options, IWebHostEnvironment environment)
{
    public const string Method = "Bank transfer (QR)";
    private const int MaxContentLength = 50;
    private readonly BankTransferOptions settings = options.Value;
    private readonly ConcurrentDictionary<string, DateTime> pending = new(StringComparer.OrdinalIgnoreCase);

    public string QrImage => settings.QrImage;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.QrImage)
        && environment.WebRootFileProvider.GetFileInfo(settings.QrImage.TrimStart('/')).Exists;

    /// <summary>Transfer content: HP + student code + name + semester, without accents, upper case, at most 50 characters.</summary>
    public static string TransferContent(string studentCode, string fullName, string semesterName)
    {
        var text = Plain($"HP {studentCode} {fullName} {semesterName.Replace("Học kỳ", "HK", StringComparison.OrdinalIgnoreCase)}");
        return text.Length <= MaxContentLength ? text : text[..MaxContentLength].TrimEnd();
    }

    /// <summary>Remembers when the student opened the QR for this semester.</summary>
    public void Start(string studentCode, string semesterName, DateTime now) => pending[Key(studentCode, semesterName)] = now;

    /// <summary>True when the demo waiting time has passed since the QR was opened; the waiting entry is then removed.</summary>
    public bool TryReceive(string studentCode, string semesterName, DateTime now)
    {
        var key = Key(studentCode, semesterName);
        if (!pending.TryGetValue(key, out var started) || now - started < TimeSpan.FromSeconds(Math.Max(0, settings.DemoConfirmSeconds))) return false;
        return pending.TryRemove(key, out _);
    }

    public bool IsWaiting(string studentCode, string semesterName) => pending.ContainsKey(Key(studentCode, semesterName));

    private static string Key(string studentCode, string semesterName) => $"{studentCode}|{semesterName}";

    // Banks accept only plain ASCII letters, digits, spaces and a few symbols in the transfer content.
    private static string Plain(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c : ' ');
        }
        return string.Join(' ', builder.ToString().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
