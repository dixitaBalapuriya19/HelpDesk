namespace HelpDesk.API.DTOs.Audit;

/// <summary>One audit log line, as shown to Admins.</summary>
public sealed class AuditLogEntryDto
{
    public Guid Id { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public Guid? ActorUserId { get; init; }
    public string ActorEmail { get; init; } = string.Empty;
    public string Area { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string TargetId { get; init; } = string.Empty;
    public string? TargetLabel { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string? IpAddress { get; init; }
}

/// <summary>A page of audit log lines, newest first.</summary>
public sealed class AuditLogPageDto
{
    public IReadOnlyList<AuditLogEntryDto> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
}
