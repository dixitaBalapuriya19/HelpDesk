using HelpDesk.API.Models.Enums;

using System.Text.Json.Serialization;

namespace HelpDesk.API.DTOs.Approvals;

/// <summary>
/// Safe approval request and decision projection returned to API callers.
/// </summary>
public sealed class ApprovalResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public string TicketNumber { get; init; } = string.Empty;

    public string TicketTitle { get; init; } = string.Empty;

    public TicketStatus TicketStatus { get; init; }

    public Guid RequestedByUserId { get; init; }

    public string RequestedByName { get; init; } = string.Empty;

    public Guid? DecidedByUserId { get; init; }

    public string? DecidedByName { get; init; }

    public ApprovalStatus ApprovalStatus { get; init; }

    public string? ApprovalRemarks { get; set; }

    public DateTimeOffset RequestedAtUtc { get; init; }

    public DateTimeOffset? DecidedAtUtc { get; init; }

    /// <summary>Whether the signed-in user may approve or reject this request now.</summary>
    public bool CanDecide { get; set; }

    /// <summary>Why an administrator may not decide a pending request, when there is a reason.</summary>
    public string? DecisionBlocker { get; set; }

    [JsonIgnore]
    public Guid TicketRequesterId { get; init; }

    [JsonIgnore]
    public Guid? TicketAssignedToId { get; init; }
}
