namespace HelpDesk.API.Models;

/// <summary>
/// Maps an assignee user to a ticket subcategory they handle.
/// </summary>
public class AssigneeCategoryMapping
{
    public Guid Id { get; set; }

    public Guid AssigneeId { get; set; }

    public Guid SubCategoryId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public ApplicationUser Assignee { get; set; } = null!;

    public SubCategory SubCategory { get; set; } = null!;
}
