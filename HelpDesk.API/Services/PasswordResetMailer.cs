using System.Net;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HelpDesk.API.Services;

/// <summary>
/// Builds and sends the password reset email directly through the SMTP sender.
/// </summary>
public sealed class PasswordResetMailer : IPasswordResetMailer
{
    private readonly ISmtpEmailSender _smtpSender;
    private readonly EmailOptions _emailOptions;
    private readonly PublicAppOptions _publicAppOptions;
    private readonly ILogger<PasswordResetMailer> _logger;

    public PasswordResetMailer(
        ISmtpEmailSender smtpSender,
        IOptions<EmailOptions> emailOptions,
        IOptions<PublicAppOptions> publicAppOptions,
        ILogger<PasswordResetMailer> logger)
    {
        _smtpSender = smtpSender;
        _emailOptions = emailOptions.Value;
        _publicAppOptions = publicAppOptions.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task SendResetLinkAsync(
        string toEmail,
        string displayName,
        string resetToken,
        CancellationToken cancellationToken = default)
    {
        if (!_emailOptions.Enabled)
        {
            _logger.LogInformation("Password reset requested but email is disabled; no message sent.");
            return;
        }

        var baseUrl = _publicAppOptions.BaseUrl?.Trim().TrimEnd('/') ?? string.Empty;
        if (baseUrl.Length == 0)
        {
            _logger.LogWarning("Password reset requested but PublicApp:BaseUrl is not configured; no message sent.");
            return;
        }

        var link = $"{baseUrl}/account/reset-password?email={Uri.EscapeDataString(toEmail)}&token={Uri.EscapeDataString(resetToken)}";
        var safeName = string.IsNullOrWhiteSpace(displayName) ? "User" : displayName.Trim();
        var encodedName = WebUtility.HtmlEncode(safeName);
        var encodedLink = WebUtility.HtmlEncode(link);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_emailOptions.FromName, _emailOptions.FromAddress));
        message.To.Add(new MailboxAddress(safeName, toEmail));
        message.Subject = "Help Desk \u2013 Password Reset Request";

        var bodyBuilder = new BodyBuilder
        {
            TextBody =
                $"Hello {safeName},{Environment.NewLine}{Environment.NewLine}" +
                "We received a request to reset your Help Desk password. Open the link below to choose a new password. " +
                "This link expires in 30 minutes and can only be used once." + Environment.NewLine + Environment.NewLine +
                link + Environment.NewLine + Environment.NewLine +
                "If you did not request a password reset, you can safely ignore this email. Your password will not be changed.",
            HtmlBody =
                "<!DOCTYPE html>" +
                "<html lang=\"en\"><head><meta charset=\"utf-8\">" +
                "<title>Help Desk \u2013 Password Reset Request</title></head>" +
                "<body style=\"margin:0;padding:24px;background-color:#f5f7fa;font-family:Segoe UI,Arial,sans-serif;color:#263445;line-height:1.6;\">" +
                "<table role=\"presentation\" width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" style=\"max-width:560px;margin:0 auto;background-color:#ffffff;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden;\">" +
                "<tr><td style=\"background-color:#153b66;padding:20px 28px;color:#ffffff;font-size:18px;font-weight:600;\">Help Desk</td></tr>" +
                "<tr><td style=\"padding:28px;\">" +
                "<h1 style=\"margin:0 0 16px;font-size:20px;font-weight:600;color:#153b66;\">Password Reset Request</h1>" +
                $"<p style=\"margin:0 0 16px;\">Hello {encodedName},</p>" +
                "<p style=\"margin:0 0 20px;\">We received a request to reset the password for your Help Desk account. Click the button below to choose a new password.</p>" +
                "<p style=\"margin:0 0 24px;\">" +
                $"<a href=\"{encodedLink}\" style=\"display:inline-block;background-color:#2563eb;color:#ffffff;text-decoration:none;font-weight:600;padding:12px 24px;border-radius:8px;\">Reset Password</a>" +
                "</p>" +
                "<p style=\"margin:0 0 12px;font-size:13px;color:#64748b;\">This link expires in 30 minutes and can only be used once.</p>" +
                "<p style=\"margin:0 0 16px;font-size:13px;color:#64748b;\">If the button does not work, copy and paste this link into your browser:<br>" +
                $"<a href=\"{encodedLink}\" style=\"color:#2563eb;word-break:break-all;\">{encodedLink}</a></p>" +
                "<hr style=\"border:none;border-top:1px solid #e2e8f0;margin:20px 0;\">" +
                "<p style=\"margin:0;font-size:13px;color:#64748b;\">If you did not request a password reset, you can safely ignore this email. Your password will remain unchanged.</p>" +
                "</td></tr></table></body></html>"
        };
        message.Body = bodyBuilder.ToMessageBody();

        try
        {
            await _smtpSender.SendAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never log the link or token.
            _logger.LogWarning("Password reset email could not be sent ({ExceptionType}).", ex.GetType().Name);
        }
    }
}
