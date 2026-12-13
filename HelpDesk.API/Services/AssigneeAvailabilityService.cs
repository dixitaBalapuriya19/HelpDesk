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
/// Implements retrieval and updates of assignee availability status.
/// </summary>
public sealed class AssigneeAvailabilityService : IAssigneeAvailabilityService
{
    private readonly HelpDeskDbContext _dbContext;
    private readonly ILogger<AssigneeAvailabilityService> _logger;

    public AssigneeAvailabilityService(
        HelpDeskDbContext dbContext,
        ILogger<AssigneeAvailabilityService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AssigneeAvailabilityResponseDto>> GetAvailabilityAsync(
        Guid assigneeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (assigneeId == Guid.Empty)
        {
            return TicketOperationResult<AssigneeAvailabilityResponseDto>.NotFound("Assignee was not found.");
        }

        var assigneeCheck = await ValidateAssigneeAccountAsync(assigneeId, cancellationToken);
        if (!assigneeCheck.Succeeded)
        {
            return assigneeCheck.ErrorKind == TicketOperationErrorKind.NotFound
                ? TicketOperationResult<AssigneeAvailabilityResponseDto>.NotFound(assigneeCheck.ErrorMessage!)
                : TicketOperationResult<AssigneeAvailabilityResponseDto>.BadRequest(assigneeCheck.ErrorMessage!);
        }

        var record = await _dbContext.AssigneeAvailabilities
            .AsNoTracking()
            .Where(a => a.AssigneeId == assigneeId)
            .Select(a => new
            {
                a.IsAvailable,
                a.UpdatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);

        return TicketOperationResult<AssigneeAvailabilityResponseDto>.Success(new AssigneeAvailabilityResponseDto
        {
            AssigneeId = assigneeId,
            AssigneeName = assigneeCheck.Data!,
            IsAvailable = record?.IsAvailable ?? false,
            HasAvailabilityRecord = record is not null,
            UpdatedAtUtc = record?.UpdatedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AssigneeAvailabilityResponseDto>> UpdateAvailabilityAsync(
        Guid assigneeId,
        bool isAvailable,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (assigneeId == Guid.Empty)
        {
            return TicketOperationResult<AssigneeAvailabilityResponseDto>.NotFound("Assignee was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        AssigneeAvailability? record = null;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.AutoAssignmentLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_AssigneeAvailability:{assigneeId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var assigneeCheck = await ValidateAssigneeAccountAsync(assigneeId, cancellationToken);
            if (!assigneeCheck.Succeeded)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return assigneeCheck.ErrorKind == TicketOperationErrorKind.NotFound
                    ? TicketOperationResult<AssigneeAvailabilityResponseDto>.NotFound(assigneeCheck.ErrorMessage!)
                    : TicketOperationResult<AssigneeAvailabilityResponseDto>.BadRequest(assigneeCheck.ErrorMessage!);
            }

            record = await _dbContext.AssigneeAvailabilities
                .FirstOrDefaultAsync(a => a.AssigneeId == assigneeId, cancellationToken);

            if (record is null)
            {
                record = new AssigneeAvailability
                {
                    Id = Guid.NewGuid(),
                    AssigneeId = assigneeId,
                    IsAvailable = isAvailable,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };

                _dbContext.AssigneeAvailabilities.Add(record);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            else if (record.IsAvailable != isAvailable)
            {
                record.IsAvailable = isAvailable;
                record.UpdatedAtUtc = DateTimeOffset.UtcNow;
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Assignee {AssigneeId} availability is now {IsAvailable}.",
                assigneeId,
                record.IsAvailable);

            return TicketOperationResult<AssigneeAvailabilityResponseDto>.Success(new AssigneeAvailabilityResponseDto
            {
                AssigneeId = assigneeId,
                AssigneeName = assigneeCheck.Data!,
                IsAvailable = record.IsAvailable,
                HasAvailabilityRecord = true,
                UpdatedAtUtc = record.UpdatedAtUtc
            });
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, record);
            throw;
        }
    }

    private async Task<TicketOperationResult<string>> ValidateAssigneeAccountAsync(
        Guid assigneeId,
        CancellationToken cancellationToken)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == assigneeId)
            .Select(u => new
            {
                u.IsActive,
                Name = (u.FirstName + " " + u.LastName).Trim()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return TicketOperationResult<string>.NotFound("Assignee was not found.");
        }

        if (!user.IsActive)
        {
            return TicketOperationResult<string>.BadRequest("Assignee account is inactive.");
        }

        var normalizedAssigneeRole = AppRoles.Assignee.ToUpperInvariant();
        var hasAssigneeRole = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == assigneeId && r.NormalizedName == normalizedAssigneeRole
            select ur.RoleId
        ).AnyAsync(cancellationToken);

        if (!hasAssigneeRole)
        {
            return TicketOperationResult<string>.BadRequest("Target user does not have the Assignee role.");
        }

        return TicketOperationResult<string>.Success(user.Name);
    }
}
