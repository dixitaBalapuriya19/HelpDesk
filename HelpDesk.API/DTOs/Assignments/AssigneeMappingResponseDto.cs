namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Safe representation of an assignee-to-subcategory mapping.
/// </summary>
public sealed class AssigneeMappingResponseDto
{
    public Guid Id { get; init; }

    public Guid AssigneeId { get; init; }

    public string AssigneeName { get; init; } = string.Empty;

    public Guid SubCategoryId { get; init; }

    public string SubCategoryName { get; init; } = string.Empty;

    public string CategoryName { get; init; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; init; }
}
