using System.Net;
using System.Net.Mail;
using System.Text;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public interface IEmailSender
{
    /// <summary>Sends a plain-text e-mail. Throws <see cref="EmailDeliveryException"/> when it could not be sent.</summary>
    Task SendAsync(string to, string subject, string body, CancellationToken token = default);
}

/// <summary>Raised when an e-mail could not be delivered. Carries no SMTP details, so it is safe to surface.</summary>
public sealed class EmailDeliveryException() : Exception("Could not send the email.");

/// <summary>Settings from the "Smtp" section. Password and username belong in user-secrets, never in project files.</summary>
public sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "SIMS";
    public bool EnableSsl { get; set; } = true;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Username);
}

/// <summary>Sends e-mail through SMTP (STARTTLS when EnableSsl). Logs only the masked recipient and the outcome.</summary>
public sealed class SmtpEmailSender(Microsoft.Extensions.Options.IOptions<SmtpOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SmtpOptions settings = options.Value;

    public async Task SendAsync(string to, string subject, string body, CancellationToken token = default)
    {
        var masked = Mask(to);
        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(string.IsNullOrWhiteSpace(settings.FromAddress) ? settings.Username : settings.FromAddress, settings.FromName, Encoding.UTF8),
                Subject = subject, SubjectEncoding = Encoding.UTF8,
                Body = body, BodyEncoding = Encoding.UTF8, IsBodyHtml = false
            };
            message.To.Add(new MailAddress(to));
            // SmtpClient with EnableSsl uses STARTTLS on ports like 587 (implicit TLS on 465 is not supported by SmtpClient).
            using var client = new SmtpClient(settings.Host, settings.Port)
            {
                EnableSsl = settings.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(settings.Username, settings.Password),
                Timeout = 15_000
            };
            await client.SendMailAsync(message, token);
            logger.LogInformation("Email sent to {Recipient}.", masked);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException or OperationCanceledException)
        {
            // Generic log only: no SMTP settings, token or link.
            logger.LogError("Send email to {Recipient} failed ({ErrorType}).", masked, ex.GetType().Name);
            throw new EmailDeliveryException();
        }
    }

    // "nguyenvana@gmail.com" -> "n***@gmail.com"
    private static string Mask(string address)
    {
        var at = address.IndexOf('@');
        return at <= 0 ? "***" : $"{address[0]}***{address[at..]}";
    }
}

/// <summary>
/// Placeholder until an SMTP server is configured: writes the message to the application log instead of sending it.
/// The body may contain a password reset link, so this must not be used in production.
/// </summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body, CancellationToken token = default)
    {
        logger.LogWarning("[EMAIL NOT SENT - SMTP is not configured] To: {To} | Title: {Subject}\n{Body}", to, subject, body);
        return Task.CompletedTask;
    }
}
