using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.TicketComments;

/// <summary>
/// Query parameters for paginating visible ticket comments.
/// </summary>
public sealed class TicketCommentQueryParametersDto
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;
}
