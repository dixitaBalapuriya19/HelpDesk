using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Approvals;

/// <summary>
/// Admin query parameters for filtering approval requests by decision status and by request or decision date.
/// All dates are UTC and inclusive. A missing bound leaves that side of the range open.
/// </summary>
public sealed class ApprovalListQueryParametersDto : IValidatableObject
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public ApprovalStatus? Status { get; set; }

    public DateTimeOffset? RequestedFromUtc { get; set; }

    public DateTimeOffset? RequestedToUtc { get; set; }

    public DateTimeOffset? DecidedFromUtc { get; set; }

    public DateTimeOffset? DecidedToUtc { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Status.HasValue && !Enum.IsDefined(Status.Value))
        {
            yield return new ValidationResult(
                "Status must be a valid approval status.",
                [nameof(Status)]);
        }

        if (RequestedFromUtc.HasValue && RequestedToUtc.HasValue && RequestedFromUtc > RequestedToUtc)
        {
            yield return new ValidationResult(
                "RequestedFromUtc cannot be later than RequestedToUtc.",
                [nameof(RequestedFromUtc), nameof(RequestedToUtc)]);
        }

        if (DecidedFromUtc.HasValue && DecidedToUtc.HasValue && DecidedFromUtc > DecidedToUtc)
        {
            yield return new ValidationResult(
                "DecidedFromUtc cannot be later than DecidedToUtc.",
                [nameof(DecidedFromUtc), nameof(DecidedToUtc)]);
        }
    }
}
