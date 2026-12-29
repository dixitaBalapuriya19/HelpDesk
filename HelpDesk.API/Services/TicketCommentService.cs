using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.TicketComments;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements immutable ticket comment creation and visibility-enforced retrieval.
/// </summary>
public sealed class TicketCommentService : ITicketCommentService
{
    private const int MaxCommentMessageLength = 2000;

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly ILogger<TicketCommentService> _logger;

    public TicketCommentService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        IEmailService emailService,
        ILogger<TicketCommentService> logger)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _emailService = emailService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketCommentResponseDto>> CreateCommentAsync(
        Guid ticketId,
        Guid currentUserId,
        string message,
        bool isInternal,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketCommentResponseDto>.NotFound("Ticket was not found.");
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketCommentResponseDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var trimmedMessage = message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedMessage))
        {
            return TicketOperationResult<TicketCommentResponseDto>.BadRequest("Comment message is required.");
        }

        if (trimmedMessage.Length > MaxCommentMessageLength)
        {
            return TicketOperationResult<TicketCommentResponseDto>.BadRequest(
                $"Comment message must not exceed {MaxCommentMessageLength} characters.");
        }

        var (isActive, roles, authorName) = await TicketService.GetServerSideUserAccessWithNameAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<TicketCommentResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        TicketComment? comment = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        TicketCommentResponseDto responseDto;
        string committedTicketNumber;
        IReadOnlyCollection<Guid>? publicEmailCandidateIds = null;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                // Coordinate on level-3 per-ticket lock before reading AssignedToId so
                // comment notifications always reflect committed assignment state.
                await SqlServerTransactionHelper.AcquireAppLockAsync(
                    _dbContext,
                    transaction,
                    $"HelpDesk_TicketAssignment:{ticketId:N}",
                    SqlServerTransactionHelper.DefaultLockTimeoutMs,
                    cancellationToken);

                var visibleTicket = await TicketService.ApplyVisibilityFilter(
                        _dbContext.Tickets.AsNoTracking(),
                        currentUserId,
                        roles)
                    .Where(t => t.Id == ticketId)
                    .Select(t => new { t.Id, t.TicketNumber, t.RequesterId, t.AssignedToId })
                    .FirstOrDefaultAsync(cancellationToken);

                if (visibleTicket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketCommentResponseDto>.NotFound("Ticket was not found.");
                }

                if (isInternal && !CanAccessInternalComments(currentUserId, roles, visibleTicket.RequesterId, visibleTicket.AssignedToId))
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketCommentResponseDto>.Forbidden(
                        "You do not have permission to create internal comments on this ticket.");
                }

                var utcNow = DateTimeOffset.UtcNow;

                comment = new TicketComment
                {
                    Id = Guid.NewGuid(),
                    TicketId = visibleTicket.Id,
                    UserId = currentUserId,
                    Message = trimmedMessage,
                    IsInternal = isInternal,
                    CreatedAtUtc = utcNow
                };

                _dbContext.TicketComments.Add(comment);

                if (isInternal)
                {
                    IReadOnlyCollection<Guid> internalCandidates = visibleTicket.AssignedToId.HasValue
                        ? [visibleTicket.AssignedToId.Value]
                        : [];

                    stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                        visibleTicket.Id,
                        internalCandidates,
                        includeActiveAdmins: true,
                        excludedUserIds: [currentUserId, visibleTicket.RequesterId],
                        title: "Internal note added",
                        message: $"An internal note was added to ticket {visibleTicket.TicketNumber}.",
                        notificationType: NotificationTypes.InternalCommentAdded,
                        createdAtUtc: utcNow,
                        cancellationToken);
                }
                else
                {
                    IReadOnlyCollection<Guid> publicCandidates = visibleTicket.AssignedToId.HasValue
                        ? [visibleTicket.RequesterId, visibleTicket.AssignedToId.Value]
                        : [visibleTicket.RequesterId];

                    publicEmailCandidateIds = publicCandidates;

                    stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                        visibleTicket.Id,
                        publicCandidates,
                        includeActiveAdmins: false,
                        excludedUserIds: [currentUserId],
                        title: "New ticket comment",
                        message: $"A new comment was added to ticket {visibleTicket.TicketNumber}.",
                        notificationType: NotificationTypes.CommentAdded,
                        createdAtUtc: utcNow,
                        cancellationToken);
                }

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Created comment {CommentId} on ticket {TicketId} by user {UserId} (IsInternal={IsInternal}).",
                    comment.Id,
                    comment.TicketId,
                    comment.UserId,
                    comment.IsInternal);

                committedTicketNumber = visibleTicket.TicketNumber;
                responseDto = new TicketCommentResponseDto
                {
                    Id = comment.Id,
                    TicketId = comment.TicketId,
                    UserId = comment.UserId,
                    AuthorName = authorName ?? string.Empty,
                    Message = comment.Message,
                    IsInternal = comment.IsInternal,
                    CreatedAtUtc = comment.CreatedAtUtc
                };
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                foreach (var notification in stagedNotifications)
                {
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
                }

                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, comment);
                throw;
            }
        }

        if (!isInternal && publicEmailCandidateIds is not null)
        {
            await PostCommitEmailDispatcher.TryExecuteAsync(
                () => _emailService.SendPublicCommentAddedEmailAsync(
                    ticketId,
                    committedTicketNumber,
                    publicEmailCandidateIds,
                    currentUserId,
                    CancellationToken.None),
                _logger,
                EmailTypes.PublicCommentAdded,
                ticketId);
        }

        return TicketOperationResult<TicketCommentResponseDto>.Success(responseDto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketCommentListResponseDto>> GetCommentsAsync(
        Guid ticketId,
        Guid currentUserId,
        int page = TicketCommentQueryParametersDto.DefaultPage,
        int pageSize = TicketCommentQueryParametersDto.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.NotFound("Ticket was not found.");
        }

        if (page < 1)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (pageSize < 1)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        var effectivePageSize = Math.Min(pageSize, TicketCommentQueryParametersDto.MaxPageSize);

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.NotFound("Ticket was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<TicketCommentListResponseDto>.NotFound("Ticket was not found.");
        }

        var canViewInternal = CanAccessInternalComments(currentUserId, roles, visibleTicket.RequesterId, visibleTicket.AssignedToId);

        var commentsQuery = _dbContext.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == visibleTicket.Id);

        if (!canViewInternal)
        {
            commentsQuery = commentsQuery.Where(c => !c.IsInternal);
        }

        var totalCount = await commentsQuery.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)effectivePageSize);

        IReadOnlyList<TicketCommentResponseDto> items = totalCount == 0
            ? []
            : await commentsQuery
                .OrderBy(c => c.CreatedAtUtc)
                .ThenBy(c => c.Id)
                .Skip((page - 1) * effectivePageSize)
                .Take(effectivePageSize)
                .Select(c => new TicketCommentResponseDto
                {
                    Id = c.Id,
                    TicketId = c.TicketId,
                    UserId = c.UserId,
                    AuthorName = (c.User.FirstName + " " + c.User.LastName).Trim(),
                    Message = c.Message,
                    IsInternal = c.IsInternal,
                    CreatedAtUtc = c.CreatedAtUtc
                })
                .ToListAsync(cancellationToken);

        return TicketOperationResult<TicketCommentListResponseDto>.Success(new TicketCommentListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = effectivePageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        });
    }

    /// <summary>
    /// Whether the user sees staff-only content on a ticket. On a ticket they raised themselves a person
    /// is its requester, whatever other roles they hold.
    /// </summary>
    internal static bool CanAccessInternalComments(
        Guid currentUserId,
        IReadOnlySet<string> roles,
        Guid ticketRequesterId,
        Guid? ticketAssignedToId) =>
        ticketRequesterId != currentUserId &&
        (roles.Contains(AppRoles.Admin) ||
         (roles.Contains(AppRoles.Assignee) && ticketAssignedToId == currentUserId));
}
