using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements ticket priority updates, priority history auditing, and per-ticket locking.
/// </summary>
public sealed class TicketPriorityService : ITicketPriorityService
{
    public const int MaxReasonLength = 1000;

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly ILogger<TicketPriorityService> _logger;

    public TicketPriorityService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        ILogger<TicketPriorityService> logger)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketResponseDto>> UpdateTicketPriorityAsync(
        Guid ticketId,
        UpdateTicketPriorityRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.NewPriority.HasValue || !Enum.IsDefined(request.NewPriority.Value))
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("A valid NewPriority is required.");
        }

        if (!TryNormalizeReason(request.Reason, out var normalizedReason, out var reasonError))
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest(reasonError!);
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden("User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isAssignee = roles.Contains(AppRoles.Assignee);
        var isRequester = roles.Contains(AppRoles.Requester);

        if (!isAdmin && !isAssignee)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden(
                "You do not have permission to update ticket priority.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Ticket? ticket = null;
        TicketPriorityHistory? history = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        try
        {
            // Coordinate strictly on the per-ticket lock (level 3 in the canonical lock hierarchy).
            // Priority changes do not alter assignment workload or eligibility, so neither HelpDesk_AutoAssignment
            // nor HelpDesk_AdminMembership is acquired, avoiding global lock contention and lock-order inversions.
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_TicketAssignment:{ticketId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
            if (ticket is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
            }

            var isAssignedToCaller = isAssignee && ticket.AssignedToId == currentUserId;
            var canViewTicket = isAdmin || isAssignedToCaller || (isRequester && ticket.RequesterId == currentUserId);

            if (!canViewTicket)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
            }

            if (!isAdmin && !isAssignedToCaller)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<TicketResponseDto>.Forbidden(
                    "Only an administrator or the currently assigned assignee can update ticket priority.");
            }

            var targetPriority = request.NewPriority.Value;
            if (ticket.Priority == targetPriority)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);

                var currentDto = await LoadTicketDtoAsync(ticket.Id, cancellationToken);
                return currentDto is null
                    ? TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.")
                    : TicketOperationResult<TicketResponseDto>.Success(currentDto);
            }

            var now = DateTimeOffset.UtcNow;
            var oldPriority = ticket.Priority;

            ticket.Priority = targetPriority;
            ticket.UpdatedAtUtc = now;

            history = new TicketPriorityHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticket.Id,
                OldPriority = oldPriority,
                NewPriority = targetPriority,
                ChangedByUserId = currentUserId,
                Reason = normalizedReason,
                ChangedAtUtc = now
            };

            _dbContext.TicketPriorityHistories.Add(history);

            IReadOnlyCollection<Guid> candidateUserIds = ticket.AssignedToId.HasValue
                ? [ticket.RequesterId, ticket.AssignedToId.Value]
                : [ticket.RequesterId];

            stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                ticket.Id,
                candidateUserIds,
                includeActiveAdmins: false,
                excludedActorUserId: currentUserId,
                title: "Ticket priority updated",
                message: $"Ticket {ticket.TicketNumber} priority changed to {targetPriority}.",
                notificationType: NotificationTypes.TicketPriorityChanged,
                createdAtUtc: now,
                cancellationToken);

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Ticket {TicketId} priority updated from {OldPriority} to {NewPriority} by user {UserId}.",
                ticket.Id,
                oldPriority,
                targetPriority,
                currentUserId);

            var updatedDto = await LoadTicketDtoAsync(ticket.Id, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.")
                : TicketOperationResult<TicketResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            foreach (var notification in stagedNotifications)
            {
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
            }

            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, history, ticket);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>> GetPriorityHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>.NotFound("Ticket was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>.NotFound("Ticket was not found.");
        }

        var history = await _dbContext.TicketPriorityHistories
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderBy(h => h.ChangedAtUtc)
            .ThenBy(h => h.Id)
            .Select(h => new TicketPriorityHistoryDto
            {
                Id = h.Id,
                TicketId = h.TicketId,
                OldPriority = h.OldPriority,
                NewPriority = h.NewPriority,
                ChangedByUserId = h.ChangedByUserId,
                ChangedByName = (h.ChangedByUser.FirstName + " " + h.ChangedByUser.LastName).Trim(),
                Reason = h.Reason,
                ChangedAtUtc = h.ChangedAtUtc
            })
            .ToListAsync(cancellationToken);

        if (!TicketCommentService.CanAccessInternalComments(
                currentUserId, roles, visibleTicket.RequesterId, visibleTicket.AssignedToId))
        {
            foreach (var item in history)
            {
                item.Reason = null;
            }
        }

        return TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>.Success(history);
    }

    private Task<TicketResponseDto?> LoadTicketDtoAsync(Guid ticketId, CancellationToken cancellationToken) =>
        _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(TicketService.TicketProjection)
            .FirstOrDefaultAsync(cancellationToken);

    internal static bool TryNormalizeReason(
        string? rawReason,
        out string? normalizedReason,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            normalizedReason = null;
            errorMessage = "A non-empty reason is required when changing ticket priority.";
            return false;
        }

        var trimmed = rawReason.Trim();
        if (trimmed.Length > MaxReasonLength)
        {
            normalizedReason = null;
            errorMessage = $"Reason must not exceed {MaxReasonLength} characters.";
            return false;
        }

        normalizedReason = trimmed;
        errorMessage = null;
        return true;
    }
}
