using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Reports;

/// <summary>
/// Optional UTC date-range filter parameters for Admin reporting endpoints.
/// </summary>
public sealed class ReportDateRangeQueryDto : IValidatableObject
{
    public DateTimeOffset? FromUtc { get; set; }

    public DateTimeOffset? ToUtc { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        AdminReportService.ValidateDateRange(this);
}
