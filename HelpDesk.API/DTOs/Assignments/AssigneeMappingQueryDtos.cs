using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Assignments;

public sealed class AssigneeMappingQueryParametersDto
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public Guid? AssigneeId { get; set; }

    public Guid? SubCategoryId { get; set; }
}

public sealed class AssigneeMappingListResponseDto
{
    public IReadOnlyList<AssigneeMappingResponseDto> Items { get; set; } = [];

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalCount { get; set; }

    public int TotalPages { get; set; }
}
