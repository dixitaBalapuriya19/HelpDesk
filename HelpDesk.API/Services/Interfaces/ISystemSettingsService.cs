using HelpDesk.API.DTOs.SystemSettings;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines operations for reading and updating non-secret application settings stored in SystemSettings.
/// </summary>
public interface ISystemSettingsService
{
    Task<TicketOperationResult<ReimbursementThresholdResponseDto>> GetReimbursementThresholdAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ReimbursementThresholdResponseDto>> UpdateReimbursementThresholdAsync(
        UpdateReimbursementThresholdRequestDto request,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<decimal> GetEffectiveReimbursementThresholdAsync(CancellationToken cancellationToken = default);
}
