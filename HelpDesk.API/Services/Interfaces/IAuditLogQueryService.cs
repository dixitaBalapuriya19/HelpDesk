using HelpDesk.API.DTOs.Audit;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>Reads the audit trail for Admin screens. Read-only.</summary>
public interface IAuditLogQueryService
{
    Task<AuditLogPageDto> GetPageAsync(AuditLogQueryDto query, CancellationToken cancellationToken = default);
}
