using System.ComponentModel.DataAnnotations;
using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Categories;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements category and subcategory management, active catalog retrieval, and duplicate prevention.
/// </summary>
public sealed class CategoryService : ICategoryService
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;

    private readonly HelpDeskDbContext _dbContext;
    private readonly IAuditService _auditService;
    private readonly ILogger<CategoryService> _logger;

    public CategoryService(
        HelpDeskDbContext dbContext,
        IAuditService auditService,
        ILogger<CategoryService> logger)
    {
        _dbContext = dbContext;
        _auditService = auditService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<CategoryResponseDto>>> GetCategoriesAsync(
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<CategoryResponseDto>>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<CategoryResponseDto>>.Forbidden(
                "User account is inactive or does not exist.");
        }

        var showInactive = roles.Contains(AppRoles.Admin) && includeInactive;

        var query = _dbContext.Categories.AsNoTracking();
        if (!showInactive)
        {
            query = query.Where(c => c.IsActive);
        }

        var items = await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Select(c => new CategoryResponseDto
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                IsActive = c.IsActive,
                CreatedAtUtc = c.CreatedAtUtc,
                SubCategories = c.SubCategories
                    .Where(sc => showInactive || sc.IsActive)
                    .OrderBy(sc => sc.Name)
                    .ThenBy(sc => sc.Id)
                    .Select(sc => new SubCategoryResponseDto
                    {
                        Id = sc.Id,
                        CategoryId = sc.CategoryId,
                        CategoryName = c.Name,
                        CategoryIsActive = c.IsActive,
                        Name = sc.Name,
                        Description = sc.Description,
                        DefaultPriority = sc.DefaultPriority,
                        IsActive = sc.IsActive,
                        CreatedAtUtc = sc.CreatedAtUtc
                    })
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        return TicketOperationResult<IReadOnlyList<CategoryResponseDto>>.Success(items);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<CategoryResponseDto>> GetCategoryByIdAsync(
        Guid categoryId,
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<CategoryResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<CategoryResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        if (categoryId == Guid.Empty)
        {
            return TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.");
        }

        var showInactive = roles.Contains(AppRoles.Admin) && includeInactive;
        var dto = await LoadCategoryDtoAsync(categoryId, showInactive, cancellationToken);

        return dto is null
            ? TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.")
            : TicketOperationResult<CategoryResponseDto>.Success(dto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<CategoryResponseDto>> CreateCategoryAsync(
        CreateCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeNameAndDescription(
                request.Name,
                request.Description,
                out var normalizedName,
                out var normalizedDescription,
                out var validationError))
        {
            return TicketOperationResult<CategoryResponseDto>.BadRequest(validationError!);
        }

        var adminError = await ValidateAdminAccessAsync<CategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Category? category = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var lowerName = normalizedName.ToLowerInvariant();
            var duplicateExists = await _dbContext.Categories
                .AsNoTracking()
                .AnyAsync(c => c.Name.ToLower() == lowerName, cancellationToken);

            if (duplicateExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<CategoryResponseDto>.BadRequest(
                    $"A category named '{normalizedName}' already exists.");
            }

            category = new Category
            {
                Id = Guid.NewGuid(),
                Name = normalizedName,
                Description = normalizedDescription,
                IsActive = true,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            _dbContext.Categories.Add(category);
            _auditService.Record("Categories", "Created", category.Id.ToString(), normalizedName, "Category created.");

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
                return TicketOperationResult<CategoryResponseDto>.BadRequest(
                    $"A category named '{normalizedName}' already exists.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Created category {CategoryId} ('{CategoryName}') by admin {AdminUserId}.",
                category.Id,
                category.Name,
                currentUserId);

            var createdDto = await LoadCategoryDtoAsync(category.Id, includeInactive: true, cancellationToken);
            return createdDto is null
                ? TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.")
                : TicketOperationResult<CategoryResponseDto>.Success(createdDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<CategoryResponseDto>> UpdateCategoryAsync(
        Guid categoryId,
        UpdateCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeNameAndDescription(
                request.Name,
                request.Description,
                out var normalizedName,
                out var normalizedDescription,
                out var validationError))
        {
            return TicketOperationResult<CategoryResponseDto>.BadRequest(validationError!);
        }

        var adminError = await ValidateAdminAccessAsync<CategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        if (categoryId == Guid.Empty)
        {
            return TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Category? category = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            category = await _dbContext.Categories
                .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);

            if (category is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.");
            }

            if (string.Equals(category.Name.Trim(), ReimbursementService.RequiredCategoryName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(normalizedName, ReimbursementService.RequiredCategoryName, StringComparison.OrdinalIgnoreCase))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
                return TicketOperationResult<CategoryResponseDto>.BadRequest(
                    $"The canonical category name '{ReimbursementService.RequiredCategoryName}' cannot be changed.");
            }

            var lowerName = normalizedName.ToLowerInvariant();
            var duplicateExists = await _dbContext.Categories
                .AsNoTracking()
                .AnyAsync(c => c.Id != category.Id && c.Name.ToLower() == lowerName, cancellationToken);

            if (duplicateExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
                return TicketOperationResult<CategoryResponseDto>.BadRequest(
                    $"A category named '{normalizedName}' already exists.");
            }

            category.Name = normalizedName;
            category.Description = normalizedDescription;
            _auditService.Record("Categories", "Updated", category.Id.ToString(), normalizedName, "Category name or description updated.");

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
                return TicketOperationResult<CategoryResponseDto>.BadRequest(
                    $"A category named '{normalizedName}' already exists.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated category {CategoryId} ('{CategoryName}') by admin {AdminUserId}.",
                category.Id,
                category.Name,
                currentUserId);

            var updatedDto = await LoadCategoryDtoAsync(category.Id, includeInactive: true, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.")
                : TicketOperationResult<CategoryResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<CategoryResponseDto>> UpdateCategoryStatusAsync(
        Guid categoryId,
        bool isActive,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var adminError = await ValidateAdminAccessAsync<CategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        if (categoryId == Guid.Empty)
        {
            return TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Category? category = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            category = await _dbContext.Categories
                .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);

            if (category is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.");
            }

            if (category.IsActive != isActive)
            {
                category.IsActive = isActive;
                _auditService.Record(
                    "Categories",
                    "StatusChanged",
                    category.Id.ToString(),
                    category.Name,
                    isActive ? "Category activated." : "Category deactivated.");
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated category {CategoryId} active status to {IsActive} by admin {AdminUserId}.",
                category.Id,
                category.IsActive,
                currentUserId);

            var updatedDto = await LoadCategoryDtoAsync(category.Id, includeInactive: true, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<CategoryResponseDto>.NotFound("Category was not found.")
                : TicketOperationResult<CategoryResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, category);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>> GetSubCategoriesAsync(
        Guid currentUserId,
        Guid? categoryId = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>.Forbidden(
                "User account is inactive or does not exist.");
        }

        if (categoryId.HasValue && categoryId.Value == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>.NotFound("Category was not found.");
        }

        var showInactive = roles.Contains(AppRoles.Admin) && includeInactive;

        if (categoryId.HasValue)
        {
            var categoryVisible = await _dbContext.Categories
                .AsNoTracking()
                .AnyAsync(
                    c => c.Id == categoryId.Value && (showInactive || c.IsActive),
                    cancellationToken);

            if (!categoryVisible)
            {
                return TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>.NotFound("Category was not found.");
            }
        }

        var query = _dbContext.SubCategories.AsNoTracking();
        if (categoryId.HasValue)
        {
            query = query.Where(sc => sc.CategoryId == categoryId.Value);
        }

        if (!showInactive)
        {
            query = query.Where(sc => sc.IsActive && sc.Category.IsActive);
        }

        var items = await query
            .OrderBy(sc => sc.Category.Name)
            .ThenBy(sc => sc.Name)
            .ThenBy(sc => sc.Id)
            .Select(sc => new SubCategoryResponseDto
            {
                Id = sc.Id,
                CategoryId = sc.CategoryId,
                CategoryName = sc.Category.Name,
                CategoryIsActive = sc.Category.IsActive,
                Name = sc.Name,
                Description = sc.Description,
                DefaultPriority = sc.DefaultPriority,
                IsActive = sc.IsActive,
                CreatedAtUtc = sc.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        return TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>.Success(items);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<SubCategoryResponseDto>> GetSubCategoryByIdAsync(
        Guid subCategoryId,
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<SubCategoryResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<SubCategoryResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        if (subCategoryId == Guid.Empty)
        {
            return TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.");
        }

        var showInactive = roles.Contains(AppRoles.Admin) && includeInactive;
        var dto = await LoadSubCategoryDtoAsync(subCategoryId, showInactive, cancellationToken);

        return dto is null
            ? TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.")
            : TicketOperationResult<SubCategoryResponseDto>.Success(dto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<SubCategoryResponseDto>> CreateSubCategoryAsync(
        CreateSubCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.CategoryId.HasValue || request.CategoryId.Value == Guid.Empty)
        {
            return TicketOperationResult<SubCategoryResponseDto>.BadRequest("A valid CategoryId is required.");
        }

        if (!TryNormalizeNameAndDescription(
                request.Name,
                request.Description,
                out var normalizedName,
                out var normalizedDescription,
                out var validationError))
        {
            return TicketOperationResult<SubCategoryResponseDto>.BadRequest(validationError!);
        }

        if (!request.DefaultPriority.HasValue || !Enum.IsDefined(request.DefaultPriority.Value))
        {
            return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                "A valid DefaultPriority (Low, Medium, High, Critical) is required.");
        }

        var adminError = await ValidateAdminAccessAsync<SubCategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        SubCategory? subCategory = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var parentCategory = await _dbContext.Categories
                .AsNoTracking()
                .Where(c => c.Id == request.CategoryId.Value)
                .Select(c => new { c.Id, c.IsActive })
                .FirstOrDefaultAsync(cancellationToken);

            if (parentCategory is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<SubCategoryResponseDto>.NotFound("Parent category was not found.");
            }

            if (!parentCategory.IsActive)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    "Cannot create a subcategory under an inactive category.");
            }

            var lowerName = normalizedName.ToLowerInvariant();
            var duplicateExists = await _dbContext.SubCategories
                .AsNoTracking()
                .AnyAsync(
                    sc => sc.CategoryId == parentCategory.Id && sc.Name.ToLower() == lowerName,
                    cancellationToken);

            if (duplicateExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    $"A subcategory named '{normalizedName}' already exists in this category.");
            }

            subCategory = new SubCategory
            {
                Id = Guid.NewGuid(),
                CategoryId = parentCategory.Id,
                Name = normalizedName,
                Description = normalizedDescription,
                DefaultPriority = request.DefaultPriority.Value,
                IsActive = true,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            _dbContext.SubCategories.Add(subCategory);
            _auditService.Record(
                "SubCategories",
                "Created",
                subCategory.Id.ToString(),
                normalizedName,
                $"Sub-category created with default priority {subCategory.DefaultPriority}.");

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    $"A subcategory named '{normalizedName}' already exists in this category.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Created subcategory {SubCategoryId} ('{SubCategoryName}') under category {CategoryId} by admin {AdminUserId}.",
                subCategory.Id,
                subCategory.Name,
                subCategory.CategoryId,
                currentUserId);

            var createdDto = await LoadSubCategoryDtoAsync(subCategory.Id, includeInactive: true, cancellationToken);
            return createdDto is null
                ? TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.")
                : TicketOperationResult<SubCategoryResponseDto>.Success(createdDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<SubCategoryResponseDto>> UpdateSubCategoryAsync(
        Guid subCategoryId,
        UpdateSubCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeNameAndDescription(
                request.Name,
                request.Description,
                out var normalizedName,
                out var normalizedDescription,
                out var validationError))
        {
            return TicketOperationResult<SubCategoryResponseDto>.BadRequest(validationError!);
        }

        if (!request.DefaultPriority.HasValue || !Enum.IsDefined(request.DefaultPriority.Value))
        {
            return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                "A valid DefaultPriority (Low, Medium, High, Critical) is required.");
        }

        var adminError = await ValidateAdminAccessAsync<SubCategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        if (subCategoryId == Guid.Empty)
        {
            return TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        SubCategory? subCategory = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            subCategory = await _dbContext.SubCategories
                .FirstOrDefaultAsync(sc => sc.Id == subCategoryId, cancellationToken);

            if (subCategory is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.");
            }

            var parentCategoryName = await _dbContext.Categories
                .AsNoTracking()
                .Where(c => c.Id == subCategory.CategoryId)
                .Select(c => c.Name)
                .FirstOrDefaultAsync(cancellationToken);

            if (parentCategoryName is not null &&
                ReimbursementService.IsExpenseReimbursementCategory(parentCategoryName, subCategory.Name) &&
                !string.Equals(normalizedName, ReimbursementService.RequiredSubCategoryName, StringComparison.OrdinalIgnoreCase))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    $"The canonical subcategory name '{ReimbursementService.RequiredSubCategoryName}' under '{ReimbursementService.RequiredCategoryName}' cannot be changed.");
            }

            var lowerName = normalizedName.ToLowerInvariant();
            var duplicateExists = await _dbContext.SubCategories
                .AsNoTracking()
                .AnyAsync(
                    sc => sc.CategoryId == subCategory.CategoryId &&
                          sc.Id != subCategory.Id &&
                          sc.Name.ToLower() == lowerName,
                    cancellationToken);

            if (duplicateExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    $"A subcategory named '{normalizedName}' already exists in this category.");
            }

            subCategory.Name = normalizedName;
            subCategory.Description = normalizedDescription;
            subCategory.DefaultPriority = request.DefaultPriority.Value;
            _auditService.Record(
                "SubCategories",
                "Updated",
                subCategory.Id.ToString(),
                normalizedName,
                $"Sub-category updated; default priority {subCategory.DefaultPriority}.");

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
                return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                    $"A subcategory named '{normalizedName}' already exists in this category.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated subcategory {SubCategoryId} ('{SubCategoryName}', DefaultPriority={DefaultPriority}) by admin {AdminUserId}.",
                subCategory.Id,
                subCategory.Name,
                subCategory.DefaultPriority,
                currentUserId);

            var updatedDto = await LoadSubCategoryDtoAsync(subCategory.Id, includeInactive: true, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.")
                : TicketOperationResult<SubCategoryResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<SubCategoryResponseDto>> UpdateSubCategoryStatusAsync(
        Guid subCategoryId,
        bool isActive,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var adminError = await ValidateAdminAccessAsync<SubCategoryResponseDto>(currentUserId, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        if (subCategoryId == Guid.Empty)
        {
            return TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        SubCategory? subCategory = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            subCategory = await _dbContext.SubCategories
                .FirstOrDefaultAsync(sc => sc.Id == subCategoryId, cancellationToken);

            if (subCategory is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.");
            }

            if (isActive)
            {
                var parentIsActive = await _dbContext.Categories
                    .AsNoTracking()
                    .Where(c => c.Id == subCategory.CategoryId)
                    .Select(c => c.IsActive)
                    .FirstOrDefaultAsync(cancellationToken);

                if (!parentIsActive)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
                    return TicketOperationResult<SubCategoryResponseDto>.BadRequest(
                        "Cannot activate a subcategory while its parent category is inactive.");
                }
            }

            if (subCategory.IsActive != isActive)
            {
                subCategory.IsActive = isActive;
                _auditService.Record(
                    "SubCategories",
                    "StatusChanged",
                    subCategory.Id.ToString(),
                    subCategory.Name,
                    isActive ? "Sub-category activated." : "Sub-category deactivated.");
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated subcategory {SubCategoryId} active status to {IsActive} by admin {AdminUserId}.",
                subCategory.Id,
                subCategory.IsActive,
                currentUserId);

            var updatedDto = await LoadSubCategoryDtoAsync(subCategory.Id, includeInactive: true, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<SubCategoryResponseDto>.NotFound("Subcategory was not found.")
                : TicketOperationResult<SubCategoryResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, subCategory);
            throw;
        }
    }

    internal static IEnumerable<ValidationResult> ValidateNameAndDescription(string? rawName, string? rawDescription)
    {
        var trimmedName = rawName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            yield return new ValidationResult("Name is required.", ["Name"]);
        }
        else if (trimmedName.Length > MaxNameLength)
        {
            yield return new ValidationResult(
                $"Name must not exceed {MaxNameLength} characters.",
                ["Name"]);
        }

        if (rawDescription is not null && rawDescription.Trim().Length > MaxDescriptionLength)
        {
            yield return new ValidationResult(
                $"Description must not exceed {MaxDescriptionLength} characters.",
                ["Description"]);
        }
    }

    private static bool TryNormalizeNameAndDescription(
        string? rawName,
        string? rawDescription,
        out string normalizedName,
        out string? normalizedDescription,
        out string? errorMessage)
    {
        normalizedName = rawName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            normalizedDescription = null;
            errorMessage = "Name is required.";
            return false;
        }

        if (normalizedName.Length > MaxNameLength)
        {
            normalizedDescription = null;
            errorMessage = $"Name must not exceed {MaxNameLength} characters.";
            return false;
        }

        normalizedDescription = string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription.Trim();
        if (normalizedDescription is not null && normalizedDescription.Length > MaxDescriptionLength)
        {
            errorMessage = $"Description must not exceed {MaxDescriptionLength} characters.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private async Task<TicketOperationResult<T>?> ValidateAdminAccessAsync<T>(
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<T>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<T>.Forbidden("Only active administrators can manage catalog items.");
        }

        return null;
    }

    private Task<CategoryResponseDto?> LoadCategoryDtoAsync(
        Guid categoryId,
        bool includeInactive,
        CancellationToken cancellationToken) =>
        _dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Id == categoryId && (includeInactive || c.IsActive))
            .Select(c => new CategoryResponseDto
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                IsActive = c.IsActive,
                CreatedAtUtc = c.CreatedAtUtc,
                SubCategories = c.SubCategories
                    .Where(sc => includeInactive || sc.IsActive)
                    .OrderBy(sc => sc.Name)
                    .ThenBy(sc => sc.Id)
                    .Select(sc => new SubCategoryResponseDto
                    {
                        Id = sc.Id,
                        CategoryId = sc.CategoryId,
                        CategoryName = c.Name,
                        CategoryIsActive = c.IsActive,
                        Name = sc.Name,
                        Description = sc.Description,
                        DefaultPriority = sc.DefaultPriority,
                        IsActive = sc.IsActive,
                        CreatedAtUtc = sc.CreatedAtUtc
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

    private Task<SubCategoryResponseDto?> LoadSubCategoryDtoAsync(
        Guid subCategoryId,
        bool includeInactive,
        CancellationToken cancellationToken) =>
        _dbContext.SubCategories
            .AsNoTracking()
            .Where(sc => sc.Id == subCategoryId && (includeInactive || (sc.IsActive && sc.Category.IsActive)))
            .Select(sc => new SubCategoryResponseDto
            {
                Id = sc.Id,
                CategoryId = sc.CategoryId,
                CategoryName = sc.Category.Name,
                CategoryIsActive = sc.Category.IsActive,
                Name = sc.Name,
                Description = sc.Description,
                DefaultPriority = sc.DefaultPriority,
                IsActive = sc.IsActive,
                CreatedAtUtc = sc.CreatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);
}
