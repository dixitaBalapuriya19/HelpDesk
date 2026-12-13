using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Tickets;

public enum TicketAssignmentStateFilter
{
    Assigned = 1,
    Unassigned = 2
}

/// <summary>
/// Query parameters for searching, filtering, and paginating visible tickets.
/// </summary>
public sealed class TicketQueryParametersDto : IValidatableObject
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 100;
    public const int MaxTicketNumberLength = 30;
    public const int MaxSearchTextLength = 200;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public string? TicketNumber { get; set; }

    public string? Search { get; set; }

    public TicketStatus? Status { get; set; }

    public TicketPriority? Priority { get; set; }

    public Guid? CategoryId { get; set; }

    public Guid? SubCategoryId { get; set; }

    public Guid? AssignedToId { get; set; }

    public TicketAssignmentStateFilter? AssignmentState { get; set; }

    public Guid? RequesterId { get; set; }

    public DateTimeOffset? CreatedFromUtc { get; set; }

    public DateTimeOffset? CreatedToUtc { get; set; }

    public DateTimeOffset? UpdatedFromUtc { get; set; }

    public DateTimeOffset? UpdatedToUtc { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TicketService.ValidateQueryParameters(this);
}
