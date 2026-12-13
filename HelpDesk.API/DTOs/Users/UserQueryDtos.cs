using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Users;

public sealed class UserQueryParametersDto
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public string? Search { get; set; }

    public string? Role { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class UserListResponseDto
{
    public IReadOnlyList<UserResponseDto> Items { get; set; } = [];

    public int Page { get; set; }

    public int PageSize { get; set; }

    public int TotalCount { get; set; }

    public int TotalPages { get; set; }
}
