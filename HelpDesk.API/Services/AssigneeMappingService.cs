using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements Admin-only management of assignee-to-subcategory mappings.
/// </summary>
public sealed class AssigneeMappingService : IAssigneeMappingService
{
    private readonly HelpDeskDbContext _dbContext;
    private readonly ILogger<AssigneeMappingService> _logger;

    public AssigneeMappingService(
        HelpDeskDbContext dbContext,
        ILogger<AssigneeMappingService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AssigneeMappingResponseDto>> CreateMappingAsync(
        CreateAssigneeMappingRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.AssigneeId.HasValue || request.AssigneeId.Value == Guid.Empty)
        {
            return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest("A valid AssigneeId is required.");
        }

        if (!request.SubCategoryId.HasValue || request.SubCategoryId.Value == Guid.Empty)
        {
            return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest("A valid SubCategoryId is required.");
        }

        var assigneeId = request.AssigneeId.Value;
        var subCategoryId = request.SubCategoryId.Value;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        AssigneeCategoryMapping? mapping = null;
        string? assigneeName;
        string subCategoryName;
        string categoryName;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.AutoAssignmentLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
                _dbContext,
                assigneeId,
                cancellationToken);
            if (!isActive)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest(
                    "Target user was not found or is inactive.");
            }

            if (!roles.Contains(AppRoles.Assignee))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest(
                    "Target user does not have the Assignee role.");
            }

            assigneeName = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == assigneeId)
                .Select(u => (u.FirstName + " " + u.LastName).Trim())
                .FirstOrDefaultAsync(cancellationToken);

            var subCategory = await _dbContext.SubCategories
                .AsNoTracking()
                .Where(sc => sc.Id == subCategoryId && sc.IsActive && sc.Category.IsActive)
                .Select(sc => new
                {
                    sc.Id,
                    sc.Name,
                    CategoryName = sc.Category.Name
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (subCategory is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest(
                    "The specified subcategory was not found or is inactive.");
            }

            subCategoryName = subCategory.Name;
            categoryName = subCategory.CategoryName;

            var duplicateExists = await _dbContext.AssigneeCategoryMappings
                .AsNoTracking()
                .AnyAsync(m => m.AssigneeId == assigneeId && m.SubCategoryId == subCategoryId, cancellationToken);
            if (duplicateExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest(
                    "This assignee is already mapped to the specified subcategory.");
            }

            mapping = new AssigneeCategoryMapping
            {
                Id = Guid.NewGuid(),
                AssigneeId = assigneeId,
                SubCategoryId = subCategoryId,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            _dbContext.AssigneeCategoryMappings.Add(mapping);

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, mapping);
                return TicketOperationResult<AssigneeMappingResponseDto>.BadRequest(
                    "This assignee is already mapped to the specified subcategory.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, mapping);
            throw;
        }

        _logger.LogInformation(
            "Created assignee mapping {MappingId} between assignee {AssigneeId} and subcategory {SubCategoryId}.",
            mapping.Id,
            assigneeId,
            subCategoryId);

        return TicketOperationResult<AssigneeMappingResponseDto>.Success(new AssigneeMappingResponseDto
        {
            Id = mapping.Id,
            AssigneeId = mapping.AssigneeId,
            AssigneeName = assigneeName ?? string.Empty,
            SubCategoryId = subCategoryId,
            SubCategoryName = subCategoryName,
            CategoryName = categoryName,
            CreatedAtUtc = mapping.CreatedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<AssigneeMappingListResponseDto> GetMappingsAsync(
        AssigneeMappingQueryParametersDto? queryParameters = null,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, queryParameters?.Page ?? AssigneeMappingQueryParametersDto.DefaultPage);
        var pageSize = Math.Clamp(
            queryParameters?.PageSize ?? AssigneeMappingQueryParametersDto.DefaultPageSize,
            1,
            AssigneeMappingQueryParametersDto.MaxPageSize);

        var query = _dbContext.AssigneeCategoryMappings.AsNoTracking();

        if (queryParameters?.AssigneeId is { } assigneeId && assigneeId != Guid.Empty)
        {
            query = query.Where(m => m.AssigneeId == assigneeId);
        }

        if (queryParameters?.SubCategoryId is { } subCategoryId && subCategoryId != Guid.Empty)
        {
            query = query.Where(m => m.SubCategoryId == subCategoryId);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);
        var skip = (long)(page - 1) * pageSize;

        IReadOnlyList<AssigneeMappingResponseDto> items = totalCount == 0 || skip >= totalCount
            ? []
            : await query
                .OrderBy(m => m.Assignee.FirstName)
                .ThenBy(m => m.Assignee.LastName)
                .ThenBy(m => m.SubCategory.Category.Name)
                .ThenBy(m => m.SubCategory.Name)
                .ThenBy(m => m.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(m => new AssigneeMappingResponseDto
                {
                    Id = m.Id,
                    AssigneeId = m.AssigneeId,
                    AssigneeName = (m.Assignee.FirstName + " " + m.Assignee.LastName).Trim(),
                    SubCategoryId = m.SubCategoryId,
                    SubCategoryName = m.SubCategory.Name,
                    CategoryName = m.SubCategory.Category.Name,
                    CreatedAtUtc = m.CreatedAtUtc
                })
                .ToListAsync(cancellationToken);

        return new AssigneeMappingListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<bool>> DeleteMappingAsync(
        Guid mappingId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (mappingId == Guid.Empty)
        {
            return TicketOperationResult<bool>.NotFound("Assignee mapping was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        AssigneeCategoryMapping? mapping = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.AutoAssignmentLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            mapping = await _dbContext.AssigneeCategoryMappings
                .FirstOrDefaultAsync(m => m.Id == mappingId, cancellationToken);

            if (mapping is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<bool>.NotFound("Assignee mapping was not found.");
            }

            _dbContext.AssigneeCategoryMappings.Remove(mapping);
            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation("Removed assignee mapping {MappingId}.", mappingId);
            return TicketOperationResult<bool>.Success(true);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, mapping);
            throw;
        }
    }
}
