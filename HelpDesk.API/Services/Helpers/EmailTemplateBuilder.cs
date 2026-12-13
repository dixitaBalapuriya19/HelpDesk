using System.Net;
using HelpDesk.API.Constants;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Builds safe, HTML-encoded outbound email subject, plain-text, and HTML bodies using only non-sensitive metadata.
/// </summary>
public static class EmailTemplateBuilder
{
    private const int MaxSubjectLength = 255;

    public sealed record RenderedEmailTemplate(
        string EmailType,
        string Subject,
        string TextBody,
        string HtmlBody);

    public static RenderedEmailTemplate Build(
        string emailType,
        string? recipientDisplayName,
        string? ticketNumber = null,
        TicketStatus? newTicketStatus = null)
    {
        var safeName = NormalizeSingleLine(recipientDisplayName);
        var greetingText = string.IsNullOrEmpty(safeName) ? "Hello," : $"Hello {safeName},";
        var greetingHtml = WebUtility.HtmlEncode(greetingText);

        var safeTicketNumber = NormalizeSingleLine(ticketNumber);
        if (string.IsNullOrEmpty(safeTicketNumber) && IsTicketScopedType(emailType))
        {
            throw new ArgumentException("A valid TicketNumber is required for ticket-scoped email types.", nameof(ticketNumber));
        }

        var (subject, detailParagraph) = emailType switch
        {
            EmailTypes.TicketCreated => (
                $"HelpDesk Update: Ticket {safeTicketNumber} Created",
                $"A new support ticket {safeTicketNumber} has been created and is awaiting assignment."),
            EmailTypes.TicketAssigned => (
                $"HelpDesk Update: Ticket {safeTicketNumber} Assigned",
                $"Ticket {safeTicketNumber} has been assigned and is ready for review."),
            EmailTypes.TicketReassigned => (
                $"HelpDesk Update: Ticket {safeTicketNumber} Reassigned",
                $"Ticket {safeTicketNumber} has been reassigned."),
            EmailTypes.TicketUnassigned => (
                $"HelpDesk Update: Ticket {safeTicketNumber} Unassigned",
                $"Ticket {safeTicketNumber} has been unassigned."),
            EmailTypes.TicketStatusChanged => (
                $"HelpDesk Update: Ticket {safeTicketNumber} Status Updated",
                $"The status of ticket {safeTicketNumber} has changed to {FormatTicketStatus(newTicketStatus)}."),
            EmailTypes.PublicCommentAdded => (
                $"HelpDesk Update: New Comment on Ticket {safeTicketNumber}",
                $"A new public comment was added to ticket {safeTicketNumber}."),
            EmailTypes.ApprovalRequested => (
                $"HelpDesk Action: Approval Requested for Ticket {safeTicketNumber}",
                $"An approval request has been submitted for ticket {safeTicketNumber}."),
            EmailTypes.ApprovalApproved => (
                $"HelpDesk Update: Approval Approved for Ticket {safeTicketNumber}",
                $"The approval request for ticket {safeTicketNumber} has been approved."),
            EmailTypes.ApprovalRejected => (
                $"HelpDesk Update: Approval Rejected for Ticket {safeTicketNumber}",
                $"The approval request for ticket {safeTicketNumber} has been rejected."),
            EmailTypes.AccountCreated => (
                "HelpDesk Account Created",
                "Welcome to HelpDesk. Your employee account has been created. Please contact your administrator if you need assistance accessing your account."),
            EmailTypes.UserRolesChanged => (
                "HelpDesk Account Roles Updated",
                "Your HelpDesk account roles have been updated. Please sign in again if your active session was refreshed."),
            EmailTypes.AccountActivated => (
                "HelpDesk Account Activated",
                "Your HelpDesk account has been activated."),
            EmailTypes.AccountDeactivated => (
                "HelpDesk Account Deactivated",
                "Your HelpDesk account has been deactivated. Contact an administrator if you believe this is a mistake."),
            _ => throw new ArgumentOutOfRangeException(nameof(emailType), emailType, "Unsupported email type.")
        };

        var normalizedSubject = ClampSubject(NormalizeSingleLine(subject));
        var normalizedDetail = NormalizeSingleLine(detailParagraph);

        var textBody =
            $"{greetingText}{Environment.NewLine}{Environment.NewLine}" +
            $"{normalizedDetail}{Environment.NewLine}{Environment.NewLine}" +
            "Please sign in to the HelpDesk portal for details.";

        var encodedDetail = WebUtility.HtmlEncode(normalizedDetail);
        var encodedTitle = WebUtility.HtmlEncode(normalizedSubject);
        var htmlBody =
            "<!DOCTYPE html>" +
            "<html lang=\"en\"><head><meta charset=\"utf-8\">" +
            $"<title>{encodedTitle}</title></head>" +
            "<body style=\"font-family:Segoe UI,Arial,sans-serif;color:#1f2937;line-height:1.5;\">" +
            $"<p>{greetingHtml}</p>" +
            $"<p>{encodedDetail}</p>" +
            "<p style=\"color:#6b7280;font-size:13px;\">Please sign in to the HelpDesk portal for details.</p>" +
            "</body></html>";

        return new RenderedEmailTemplate(emailType, normalizedSubject, textBody, htmlBody);
    }

    private static bool IsTicketScopedType(string emailType) =>
        emailType is EmailTypes.TicketCreated
            or EmailTypes.TicketAssigned
            or EmailTypes.TicketReassigned
            or EmailTypes.TicketUnassigned
            or EmailTypes.TicketStatusChanged
            or EmailTypes.PublicCommentAdded
            or EmailTypes.ApprovalRequested
            or EmailTypes.ApprovalApproved
            or EmailTypes.ApprovalRejected;

    private static string FormatTicketStatus(TicketStatus? status)
    {
        if (!status.HasValue || !Enum.IsDefined(status.Value))
        {
            throw new ArgumentException("A valid TicketStatus is required for TicketStatusChanged emails.", nameof(status));
        }

        return status.Value.ToString();
    }

    private static string NormalizeSingleLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
    }

    private static string ClampSubject(string subject) =>
        subject.Length <= MaxSubjectLength ? subject : subject[..MaxSubjectLength];
}
