using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.EmailLogs;

/// <summary>
/// Query parameters for filtering and paginating outbound email delivery logs.
/// </summary>
public sealed class EmailLogQueryParametersDto : IValidatableObject
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxRecipientEmailFilterLength = 320;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public EmailStatus? Status { get; set; }

    public string? EmailType { get; set; }

    public Guid? TicketId { get; set; }

    public string? RecipientEmail { get; set; }

    public DateTimeOffset? CreatedFromUtc { get; set; }

    public DateTimeOffset? CreatedToUtc { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        EmailLogService.ValidateQueryParameters(this);
}
