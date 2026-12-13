using HelpDesk.API.DTOs.Assignments;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines operations for viewing and updating assignee availability status.
/// </summary>
public interface IAssigneeAvailabilityService
{
    Task<TicketOperationResult<AssigneeAvailabilityResponseDto>> GetAvailabilityAsync(
        Guid assigneeId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<AssigneeAvailabilityResponseDto>> UpdateAvailabilityAsync(
        Guid assigneeId,
        bool isAvailable,
        CancellationToken cancellationToken = default);
}
