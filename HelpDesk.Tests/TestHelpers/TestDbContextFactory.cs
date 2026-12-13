using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HelpDesk.Tests.TestHelpers;

internal static class TestDbContextFactory
{
    public static HelpDeskDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseInMemoryDatabase($"HelpDeskTests_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new HelpDeskDbContext(options);
    }

    public static async Task<(ApplicationUser User, IdentityRole<Guid> Role)> SeedUserWithRoleAsync(
        HelpDeskDbContext db,
        string email,
        string roleName,
        bool isActive = true)
    {
        var normalizedRole = roleName.ToUpperInvariant();
        var role = await db.Roles.FirstOrDefaultAsync(r => r.NormalizedName == normalizedRole);
        if (role is null)
        {
            role = new IdentityRole<Guid>
            {
                Id = Guid.NewGuid(),
                Name = roleName,
                NormalizedName = normalizedRole
            };
            db.Roles.Add(role);
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FirstName = "Test",
            LastName = roleName,
            IsActive = isActive,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.Users.Add(user);

        db.UserRoles.Add(new IdentityUserRole<Guid>
        {
            UserId = user.Id,
            RoleId = role.Id
        });

        await db.SaveChangesAsync();
        return (user, role);
    }

    public static async Task<(Category Category, SubCategory SubCategory)> SeedCategoryAsync(
        HelpDeskDbContext db,
        string categoryName = "Finance & Payroll",
        string subCategoryName = "Salary Payment Delay",
        TicketPriority defaultPriority = TicketPriority.High)
    {
        var now = DateTimeOffset.UtcNow;
        var category = new Category
        {
            Id = Guid.NewGuid(),
            Name = categoryName,
            Description = "Test category",
            IsActive = true,
            CreatedAtUtc = now
        };
        var subCategory = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = subCategoryName,
            Description = "Test subcategory",
            DefaultPriority = defaultPriority,
            IsActive = true,
            CreatedAtUtc = now
        };

        db.Categories.Add(category);
        db.SubCategories.Add(subCategory);
        await db.SaveChangesAsync();
        return (category, subCategory);
    }

    public static async Task<Ticket> SeedTicketAsync(
        HelpDeskDbContext db,
        Guid requesterId,
        Guid subCategoryId,
        TicketStatus status = TicketStatus.New,
        TicketPriority priority = TicketPriority.Medium,
        Guid? assignedToId = null)
    {
        var now = DateTimeOffset.UtcNow;
        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            TicketNumber = $"TKT-TEST-{Random.Shared.Next(1000, 9999)}",
            Title = "Test ticket",
            Description = "Test ticket description",
            SubCategoryId = subCategoryId,
            RequesterId = requesterId,
            AssignedToId = assignedToId,
            Status = status,
            Priority = priority,
            CreatedAtUtc = now,
            ResolvedAtUtc = status == TicketStatus.Resolved ? now : null
        };

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();
        return ticket;
    }
}
