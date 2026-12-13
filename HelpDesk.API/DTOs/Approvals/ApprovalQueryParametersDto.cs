using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Approvals;

/// <summary>
/// Query parameters for paginating approval histories and pending approval queues.
/// </summary>
public sealed class ApprovalQueryParametersDto
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;
}
