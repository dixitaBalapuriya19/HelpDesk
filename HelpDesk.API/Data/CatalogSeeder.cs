using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Data;

/// <summary>
/// Idempotently seeds the initial Finance & Payroll category and its standard subcategories once per database.
/// </summary>
public sealed class CatalogSeeder
{
    public const string SeedMarkerKey = "CatalogSeed.FinanceAndPayroll.Completed";
    public const string DefaultPrioritiesSyncMarkerKey = "CatalogSeed.FinanceAndPayroll.DefaultPrioritiesV1.Completed";
    private const string SeedMarkerCompletedValue = "true";

    private const string DefaultCategoryDescription =
        "Finance, payroll disbursement, statutory deductions, taxation, and employee reimbursement requests.";

    private sealed record SeedSubCategoryDefinition(string Name, string Description, TicketPriority DefaultPriority);

    private static readonly IReadOnlyList<SeedSubCategoryDefinition> FinancePayrollSubCategories =
    [
        new(
            "Salary Slip & Salary Discrepancy",
            "Payslip access, earnings or deduction mismatches, and monthly salary breakdown queries.",
            TicketPriority.High),
        new(
            "Salary Payment Delay",
            "Delayed, missing, or partial monthly salary credit and disbursement follow-ups.",
            TicketPriority.High),
        new(
            ReimbursementService.RequiredSubCategoryName,
            "Employee business expense reimbursement claims, receipts, and payout approvals.",
            TicketPriority.Medium),
        new(
            "Taxation & Tax Declaration",
            "Income tax deductions (TDS), investment declarations, tax regime choices, and Form 16 queries.",
            TicketPriority.Medium),
        new(
            "PF & Statutory Deductions",
            "Provident Fund (PF), ESIC, professional tax, and statutory contribution inquiries.",
            TicketPriority.Medium),
        new(
            "Bonus & Incentives",
            "Performance bonuses, variable pay, sales incentives, and special payout inquiries.",
            TicketPriority.Low),
        new(
            "Employee Loan & Salary Advance",
            "Salary advance requests, employee loan eligibility, and EMI recovery schedules.",
            TicketPriority.Medium),
        new(
            "Bank Account & Payment Details",
            "Payroll bank account updates, IFSC changes, and failed bank transfer resolution.",
            TicketPriority.High),
        new(
            "Final Settlement & Leave Encashment",
            "Full and final settlement processing, notice period recovery, and leave encashment payouts.",
            TicketPriority.High),
        new(
            "Other Payroll Queries",
            "General finance and payroll inquiries not covered by other subcategories.",
            TicketPriority.Low)
    ];

    private readonly HelpDeskDbContext _dbContext;
    private readonly ILogger<CatalogSeeder> _logger;

    public CatalogSeeder(
        HelpDeskDbContext dbContext,
        ILogger<CatalogSeeder> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <summary>
    /// Seeds the default Finance & Payroll catalog once without overwriting Admin-managed records.
    /// </summary>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await EnsureDefaultSystemSettingsAsync(cancellationToken);

        var alreadyCompleted = await _dbContext.SystemSettings
            .AsNoTracking()
            .AnyAsync(
                s => s.Key == SeedMarkerKey &&
                     s.Value.Trim().ToLower() == SeedMarkerCompletedValue,
                cancellationToken);

        if (alreadyCompleted)
        {
            _logger.LogInformation(
                "Catalog seed marker '{MarkerKey}' is already completed; skipping initial catalog seeding.",
                SeedMarkerKey);
            await EnsureSeededDefaultPrioritiesSyncedAsync(cancellationToken);
            return;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var trackedEntities = new List<object>();

        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var existingMarker = await _dbContext.SystemSettings
                .FirstOrDefaultAsync(s => s.Key == SeedMarkerKey, cancellationToken);

            if (existingMarker is not null)
            {
                trackedEntities.Add(existingMarker);

                if (string.Equals(
                        existingMarker.Value.Trim(),
                        SeedMarkerCompletedValue,
                        StringComparison.OrdinalIgnoreCase))
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(
                        _dbContext,
                        trackedEntities.AsEnumerable().Reverse().ToArray());

                    _logger.LogInformation(
                        "Catalog seed marker '{MarkerKey}' is already completed; skipping initial catalog seeding.",
                        SeedMarkerKey);
                    await EnsureSeededDefaultPrioritiesSyncedAsync(cancellationToken);
                    return;
                }
            }

            var utcNow = DateTimeOffset.UtcNow;
            var lowerCategoryName = ReimbursementService.RequiredCategoryName.ToLowerInvariant();

            var existingCategory = await _dbContext.Categories
                .AsNoTracking()
                .Where(c => c.Name.Trim().ToLower() == lowerCategoryName)
                .Select(c => new { c.Id, c.Name })
                .FirstOrDefaultAsync(cancellationToken);

            Guid categoryId;
            var categoryCreated = false;

            if (existingCategory is not null)
            {
                categoryId = existingCategory.Id;
            }
            else
            {
                categoryId = Guid.NewGuid();
                var category = new Category
                {
                    Id = categoryId,
                    Name = ReimbursementService.RequiredCategoryName,
                    Description = DefaultCategoryDescription,
                    IsActive = true,
                    CreatedAtUtc = utcNow
                };

                _dbContext.Categories.Add(category);
                trackedEntities.Add(category);
                categoryCreated = true;
            }

            var existingSubCategoryNames = await _dbContext.SubCategories
                .AsNoTracking()
                .Where(sc => sc.CategoryId == categoryId)
                .Select(sc => sc.Name)
                .ToListAsync(cancellationToken);

            var existingNameSet = new HashSet<string>(
                existingSubCategoryNames.Select(name => name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            var subCategoriesAdded = 0;

            foreach (var definition in FinancePayrollSubCategories)
            {
                if (!existingNameSet.Add(definition.Name.Trim()))
                {
                    continue;
                }

                var subCategory = new SubCategory
                {
                    Id = Guid.NewGuid(),
                    CategoryId = categoryId,
                    Name = definition.Name,
                    Description = definition.Description,
                    DefaultPriority = definition.DefaultPriority,
                    IsActive = true,
                    CreatedAtUtc = utcNow
                };

                _dbContext.SubCategories.Add(subCategory);
                trackedEntities.Add(subCategory);
                subCategoriesAdded++;
            }

            if (existingMarker is null)
            {
                var marker = new SystemSetting
                {
                    Id = Guid.NewGuid(),
                    Key = SeedMarkerKey,
                    Value = SeedMarkerCompletedValue,
                    Description = "One-time completion marker for Finance & Payroll catalog seeding.",
                    UpdatedByUserId = null,
                    UpdatedAtUtc = utcNow
                };

                _dbContext.SystemSettings.Add(marker);
                trackedEntities.Add(marker);
            }
            else
            {
                existingMarker.Value = SeedMarkerCompletedValue;
                existingMarker.UpdatedAtUtc = utcNow;
            }

            var prioritySyncMarkerExists = await _dbContext.SystemSettings
                .AnyAsync(s => s.Key == DefaultPrioritiesSyncMarkerKey, cancellationToken);

            if (!prioritySyncMarkerExists)
            {
                var syncMarker = new SystemSetting
                {
                    Id = Guid.NewGuid(),
                    Key = DefaultPrioritiesSyncMarkerKey,
                    Value = SeedMarkerCompletedValue,
                    Description = "One-time completion marker for Finance & Payroll default priority alignment.",
                    UpdatedByUserId = null,
                    UpdatedAtUtc = utcNow
                };

                _dbContext.SystemSettings.Add(syncMarker);
                trackedEntities.Add(syncMarker);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Completed catalog seeding for '{CategoryName}' (CategoryId={CategoryId}, CategoryCreated={CategoryCreated}, SubCategoriesAdded={SubCategoriesAdded}, MarkerKey='{MarkerKey}').",
                ReimbursementService.RequiredCategoryName,
                categoryId,
                categoryCreated,
                subCategoriesAdded,
                SeedMarkerKey);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(
                _dbContext,
                trackedEntities.AsEnumerable().Reverse().ToArray());
            throw;
        }
    }

    /// <summary>
    /// One-time safe alignment of seeded Finance &amp; Payroll subcategory default priorities.
    /// Preserves any subcategory whose priority was intentionally customized away from Medium by an Admin.
    /// </summary>
    private async Task EnsureSeededDefaultPrioritiesSyncedAsync(CancellationToken cancellationToken)
    {
        var alreadySynced = await _dbContext.SystemSettings
            .AsNoTracking()
            .AnyAsync(
                s => s.Key == DefaultPrioritiesSyncMarkerKey &&
                     s.Value.Trim().ToLower() == SeedMarkerCompletedValue,
                cancellationToken);

        if (alreadySynced)
        {
            return;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var trackedEntities = new List<object>();

        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var existingSyncMarker = await _dbContext.SystemSettings
                .FirstOrDefaultAsync(s => s.Key == DefaultPrioritiesSyncMarkerKey, cancellationToken);

            if (existingSyncMarker is not null)
            {
                trackedEntities.Add(existingSyncMarker);

                if (string.Equals(
                        existingSyncMarker.Value.Trim(),
                        SeedMarkerCompletedValue,
                        StringComparison.OrdinalIgnoreCase))
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(
                        _dbContext,
                        trackedEntities.AsEnumerable().Reverse().ToArray());
                    return;
                }
            }

            var utcNow = DateTimeOffset.UtcNow;
            var lowerCategoryName = ReimbursementService.RequiredCategoryName.ToLowerInvariant();

            var categoryId = await _dbContext.Categories
                .AsNoTracking()
                .Where(c => c.Name.Trim().ToLower() == lowerCategoryName)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var updatedCount = 0;
            var preservedCustomizedCount = 0;

            if (categoryId.HasValue)
            {
                var subCategories = await _dbContext.SubCategories
                    .Where(sc => sc.CategoryId == categoryId.Value)
                    .ToListAsync(cancellationToken);

                var byName = subCategories.ToDictionary(
                    sc => sc.Name.Trim(),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var definition in FinancePayrollSubCategories)
                {
                    if (definition.DefaultPriority == TicketPriority.Medium)
                    {
                        continue;
                    }

                    if (!byName.TryGetValue(definition.Name.Trim(), out var existingSubCategory))
                    {
                        continue;
                    }

                    if (existingSubCategory.DefaultPriority == TicketPriority.Medium)
                    {
                        existingSubCategory.DefaultPriority = definition.DefaultPriority;
                        trackedEntities.Add(existingSubCategory);
                        updatedCount++;
                    }
                    else if (existingSubCategory.DefaultPriority != definition.DefaultPriority)
                    {
                        preservedCustomizedCount++;
                        _logger.LogInformation(
                            "Preserved customized DefaultPriority={CurrentPriority} for SubCategory '{SubCategoryName}' (expected default {ProposedPriority}).",
                            existingSubCategory.DefaultPriority,
                            existingSubCategory.Name,
                            definition.DefaultPriority);
                    }
                }
            }

            if (existingSyncMarker is null)
            {
                var syncMarker = new SystemSetting
                {
                    Id = Guid.NewGuid(),
                    Key = DefaultPrioritiesSyncMarkerKey,
                    Value = SeedMarkerCompletedValue,
                    Description = "One-time completion marker for Finance & Payroll default priority alignment.",
                    UpdatedByUserId = null,
                    UpdatedAtUtc = utcNow
                };

                _dbContext.SystemSettings.Add(syncMarker);
                trackedEntities.Add(syncMarker);
            }
            else
            {
                existingSyncMarker.Value = SeedMarkerCompletedValue;
                existingSyncMarker.UpdatedAtUtc = utcNow;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Completed one-time subcategory default priority alignment (UpdatedCount={UpdatedCount}, PreservedCustomizedCount={PreservedCustomizedCount}).",
                updatedCount,
                preservedCustomizedCount);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(
                _dbContext,
                trackedEntities.AsEnumerable().Reverse().ToArray());
            throw;
        }
    }

    private async Task EnsureDefaultSystemSettingsAsync(CancellationToken cancellationToken)
    {
        var thresholdExists = await _dbContext.SystemSettings
            .AsNoTracking()
            .AnyAsync(s => s.Key == SystemSettingKeys.ReimbursementApprovalThreshold, cancellationToken);

        if (thresholdExists)
        {
            return;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        SystemSetting? thresholdSetting = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var existsUnderLock = await _dbContext.SystemSettings
                .AsNoTracking()
                .AnyAsync(s => s.Key == SystemSettingKeys.ReimbursementApprovalThreshold, cancellationToken);

            if (existsUnderLock)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return;
            }

            thresholdSetting = new SystemSetting
            {
                Id = Guid.NewGuid(),
                Key = SystemSettingKeys.ReimbursementApprovalThreshold,
                Value = SystemSettingKeys.DefaultReimbursementApprovalThreshold.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                Description = "Default reimbursement approval threshold (INR).",
                UpdatedByUserId = null,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            _dbContext.SystemSettings.Add(thresholdSetting);
            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Seeded default SystemSetting '{Key}' with value {Value}.",
                thresholdSetting.Key,
                thresholdSetting.Value);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, thresholdSetting);
            throw;
        }
    }
}
