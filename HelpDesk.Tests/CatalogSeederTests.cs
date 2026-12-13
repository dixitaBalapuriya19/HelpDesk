using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.Tests.TestHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Tests;

public sealed class CatalogSeederTests
{
    [Fact]
    public async Task SeedAsync_FreshDatabase_SeedsApprovedDefaultPriorities()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var seeder = new CatalogSeeder(db, NullLogger<CatalogSeeder>.Instance);

        await seeder.SeedAsync();

        var subCategories = await db.SubCategories.AsNoTracking().ToListAsync();
        Assert.Equal(10, subCategories.Count);

        Assert.Equal(TicketPriority.High, subCategories.Single(s => s.Name == "Salary Payment Delay").DefaultPriority);
        Assert.Equal(TicketPriority.High, subCategories.Single(s => s.Name == "Salary Slip & Salary Discrepancy").DefaultPriority);
        Assert.Equal(TicketPriority.High, subCategories.Single(s => s.Name == "Final Settlement & Leave Encashment").DefaultPriority);
        Assert.Equal(TicketPriority.High, subCategories.Single(s => s.Name == "Bank Account & Payment Details").DefaultPriority);

        Assert.Equal(TicketPriority.Medium, subCategories.Single(s => s.Name == ReimbursementService.RequiredSubCategoryName).DefaultPriority);
        Assert.Equal(TicketPriority.Medium, subCategories.Single(s => s.Name == "PF & Statutory Deductions").DefaultPriority);
        Assert.Equal(TicketPriority.Medium, subCategories.Single(s => s.Name == "Taxation & Tax Declaration").DefaultPriority);
        Assert.Equal(TicketPriority.Medium, subCategories.Single(s => s.Name == "Employee Loan & Salary Advance").DefaultPriority);

        Assert.Equal(TicketPriority.Low, subCategories.Single(s => s.Name == "Bonus & Incentives").DefaultPriority);
        Assert.Equal(TicketPriority.Low, subCategories.Single(s => s.Name == "Other Payroll Queries").DefaultPriority);
    }

    [Fact]
    public async Task SeedAsync_ExistingDatabase_AlignsDefaultMediumButPreservesAdminCustomizations()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var now = DateTimeOffset.UtcNow;

        var category = new Category
        {
            Id = Guid.NewGuid(),
            Name = ReimbursementService.RequiredCategoryName,
            Description = "Finance",
            IsActive = true,
            CreatedAtUtc = now
        };
        db.Categories.Add(category);

        // Simulate an already-seeded DB where Salary Payment Delay was customized by Admin to Critical,
        // while Salary Slip & Salary Discrepancy and Bonus & Incentives still have placeholder Medium.
        db.SubCategories.AddRange(
            new SubCategory
            {
                Id = Guid.NewGuid(),
                CategoryId = category.Id,
                Name = "Salary Payment Delay",
                DefaultPriority = TicketPriority.Critical,
                IsActive = true,
                CreatedAtUtc = now
            },
            new SubCategory
            {
                Id = Guid.NewGuid(),
                CategoryId = category.Id,
                Name = "Salary Slip & Salary Discrepancy",
                DefaultPriority = TicketPriority.Medium,
                IsActive = true,
                CreatedAtUtc = now
            },
            new SubCategory
            {
                Id = Guid.NewGuid(),
                CategoryId = category.Id,
                Name = "Bonus & Incentives",
                DefaultPriority = TicketPriority.Medium,
                IsActive = true,
                CreatedAtUtc = now
            });

        db.SystemSettings.Add(new SystemSetting
        {
            Id = Guid.NewGuid(),
            Key = CatalogSeeder.SeedMarkerKey,
            Value = "true",
            UpdatedAtUtc = now
        });

        await db.SaveChangesAsync();

        var seeder = new CatalogSeeder(db, NullLogger<CatalogSeeder>.Instance);
        await seeder.SeedAsync();

        var subs = await db.SubCategories.AsNoTracking().ToListAsync();
        Assert.Equal(TicketPriority.Critical, subs.Single(s => s.Name == "Salary Payment Delay").DefaultPriority);
        Assert.Equal(TicketPriority.High, subs.Single(s => s.Name == "Salary Slip & Salary Discrepancy").DefaultPriority);
        Assert.Equal(TicketPriority.Low, subs.Single(s => s.Name == "Bonus & Incentives").DefaultPriority);
    }
}
