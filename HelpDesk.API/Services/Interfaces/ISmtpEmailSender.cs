using MimeKit;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Abstracts SMTP transport delivery for a constructed MIME message.
/// </summary>
public interface ISmtpEmailSender
{
    Task SendAsync(MimeMessage message, CancellationToken cancellationToken);
}
