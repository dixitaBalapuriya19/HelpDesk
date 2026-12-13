namespace HelpDesk.API.DTOs.EmailLogs;

/// <summary>
/// Paginated response containing email delivery log records and pagination metadata.
/// </summary>
public sealed class EmailLogListResponseDto
{
    public IReadOnlyList<EmailLogResponseDto> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }
}
