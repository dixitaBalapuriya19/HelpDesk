using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.SystemSettings;

/// <summary>
/// Request payload for updating the configurable reimbursement approval threshold.
/// </summary>
public sealed class UpdateReimbursementThresholdRequestDto : IValidatableObject
{
    [Required]
    public decimal? ThresholdAmount { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        SystemSettingsService.ValidateReimbursementThreshold(ThresholdAmount);
}
