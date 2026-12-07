namespace MANAGERMENT_STUDENT_SIMS.Models;

/// <summary>
/// A one-time password reset link, stored in SQL Server (dbo.PasswordResetTokens). Only the SHA-256 hash of the token is kept;
/// the token itself exists only in the e-mailed link.
/// </summary>
public sealed class PasswordResetToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
