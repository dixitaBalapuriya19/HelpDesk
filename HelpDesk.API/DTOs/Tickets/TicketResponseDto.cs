using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Safe representation of a helpdesk ticket returned by ticket endpoints.
/// </summary>
public sealed class TicketResponseDto
{
    public Guid Id { get; init; }

    public string TicketNumber { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public Guid RequesterId { get; init; }

    public string RequesterName { get; init; } = string.Empty;

    public Guid SubCategoryId { get; init; }

    public string SubCategoryName { get; init; } = string.Empty;

    public string CategoryName { get; init; } = string.Empty;

    public TicketPriority Priority { get; init; }

    public TicketStatus Status { get; init; }

    public Guid? AssignedToId { get; init; }

    public string? AssigneeName { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset? UpdatedAtUtc { get; init; }

    public DateTimeOffset? ResolvedAtUtc { get; init; }
}
