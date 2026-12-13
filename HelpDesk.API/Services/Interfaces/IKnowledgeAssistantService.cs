using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Services.Helpers;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Orchestrates retrieval-grounded employee knowledge assistance with strict redaction and fallback handling.
/// </summary>
public interface IKnowledgeAssistantService
{
    Task<TicketOperationResult<KnowledgeAssistantResponseDto>> AskAsync(
        AskKnowledgeAssistantRequestDto request,
        CancellationToken cancellationToken = default);
}
