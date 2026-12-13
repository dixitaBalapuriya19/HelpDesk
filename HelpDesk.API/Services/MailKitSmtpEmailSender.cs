using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HelpDesk.API.Services;

/// <summary>
/// Sends MIME emails over SMTP using a fresh MailKit SmtpClient per delivery attempt.
/// </summary>
public sealed class MailKitSmtpEmailSender : ISmtpEmailSender
{
    private readonly EmailOptions _options;

    public MailKitSmtpEmailSender(IOptions<EmailOptions> options)
    {
        _options = options.Value;
    }

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        using var client = new SmtpClient
        {
            Timeout = Math.Clamp(_options.TimeoutMs, 1_000, EmailOptions.MaxSupportedTimeoutMs)
        };

        try
        {
            await client.ConnectAsync(
                _options.Host.Trim(),
                _options.Port,
                _options.SecureSocketOptions,
                cancellationToken);

            if (!string.IsNullOrWhiteSpace(_options.Username))
            {
                await client.AuthenticateAsync(
                    _options.Username,
                    _options.Password,
                    cancellationToken);
            }

            await client.SendAsync(FormatOptions.Default, new SendRequest(message), cancellationToken);
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    await client.DisconnectAsync(quit: true, CancellationToken.None);
                }
                catch
                {
                    // Ignore disconnect cleanup errors after delivery attempt or cancellation.
                }
            }
        }
    }
}
