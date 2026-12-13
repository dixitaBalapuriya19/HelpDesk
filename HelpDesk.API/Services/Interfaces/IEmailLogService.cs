using HelpDesk.API.DTOs.EmailLogs;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines Admin-only read operations for inspecting and filtering outbound email delivery logs.
/// </summary>
public interface IEmailLogService
{
    Task<TicketOperationResult<EmailLogListResponseDto>> GetEmailLogsAsync(
        EmailLogQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<EmailLogResponseDto>> GetEmailLogByIdAsync(
        Guid emailLogId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
