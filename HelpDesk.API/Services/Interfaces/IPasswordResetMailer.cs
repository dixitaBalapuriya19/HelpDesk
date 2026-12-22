namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Sends password reset links. Kept separate from the ticket email outbox so that the
/// single-use reset token is never written to a database table.
/// </summary>
public interface IPasswordResetMailer
{
    /// <summary>Sends a reset link to the user. Never throws; failures are logged without the token.</summary>
    Task SendResetLinkAsync(string toEmail, string displayName, string resetToken, CancellationToken cancellationToken = default);
}
