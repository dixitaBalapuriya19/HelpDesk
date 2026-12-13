using HelpDesk.API.DTOs.Assignments;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines Admin-only operations for managing assignee-to-subcategory mappings.
/// </summary>
public interface IAssigneeMappingService
{
    Task<TicketOperationResult<AssigneeMappingResponseDto>> CreateMappingAsync(
        CreateAssigneeMappingRequestDto request,
        CancellationToken cancellationToken = default);

    Task<AssigneeMappingListResponseDto> GetMappingsAsync(
        AssigneeMappingQueryParametersDto? queryParameters = null,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<bool>> DeleteMappingAsync(
        Guid mappingId,
        CancellationToken cancellationToken = default);
}
