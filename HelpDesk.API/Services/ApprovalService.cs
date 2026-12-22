using System.Data;
using System.Linq.Expressions;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements transactional approval request creation, decision processing, and role-scoped history retrieval.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    private static readonly Expression<Func<Approval, ApprovalResponseDto>> ApprovalProjection =
        a => new ApprovalResponseDto
        {
            Id = a.Id,
            TicketId = a.TicketId,
            TicketNumber = a.Ticket.TicketNumber,
            TicketTitle = a.Ticket.Title,
            TicketStatus = a.Ticket.Status,
            RequestedByUserId = a.RequestedByUserId,
            RequestedByName = (a.RequestedByUser.FirstName + " " + a.RequestedByUser.LastName).Trim(),
            DecidedByUserId = a.DecidedByUserId,
            DecidedByName = a.DecidedByUser != null
                ? (a.DecidedByUser.FirstName + " " + a.DecidedByUser.LastName).Trim()
                : null,
            ApprovalStatus = a.ApprovalStatus,
            ApprovalRemarks = a.ApprovalRemarks,
            RequestedAtUtc = a.RequestedAtUtc,
            DecidedAtUtc = a.DecidedAtUtc
        };

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly ILogger<ApprovalService> _logger;
    private readonly IAuditService _auditService;

    public ApprovalService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        IEmailService emailService,
        ILogger<ApprovalService> logger,
        IAuditService auditService)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _emailService = emailService;
        _logger = logger;
        _auditService = auditService;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalResponseDto>> CreateApprovalAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isAssignee = roles.Contains(AppRoles.Assignee);
        var isRequester = roles.Contains(AppRoles.Requester);

        if (!isAdmin && !isAssignee)
        {
            return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                "You do not have permission to create approval requests.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalResponseDto>.NotFound("Ticket was not found.");
        }

        Ticket? ticket = null;
        TicketStatusHistory? statusHistory = null;
        Approval? approval = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        ApprovalResponseDto? createdDto;
        string committedTicketNumber;
        Guid committedRequesterId;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                // Coordinate on level-3 per-ticket lock without acquiring HelpDesk_AutoAssignment afterwards
                // (creating an approval only transitions non-Resolved statuses -> WaitingForApproval).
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
                    return TicketOperationResult<ApprovalResponseDto>.NotFound("Ticket was not found.");
                }

                var isAssignedToCaller = isAssignee && ticket.AssignedToId == currentUserId;
                var canViewTicket = isAdmin || isAssignedToCaller || (isRequester && ticket.RequesterId == currentUserId);

                if (!canViewTicket)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.NotFound("Ticket was not found.");
                }

                if (!isAdmin && !isAssignedToCaller)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                        "Only an administrator or the currently assigned assignee can create approval requests.");
                }

                if (ticket.Status != TicketStatus.InProgress &&
                    ticket.Status != TicketStatus.Blocked &&
                    ticket.Status != TicketStatus.WaitingForApproval)
                {
                    var currentStatus = ticket.Status;
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                        $"Cannot initiate an approval request when ticket status is '{currentStatus}'.");
                }

                var approvalStatuses = await _dbContext.Approvals
                    .AsNoTracking()
                    .Where(a => a.TicketId == ticket.Id)
                    .Select(a => a.ApprovalStatus)
                    .ToListAsync(cancellationToken);

                var hasPendingApproval = approvalStatuses.Contains(ApprovalStatus.Pending);

                if (hasPendingApproval)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                        "A pending approval request already exists for this ticket.");
                }

                var categoryInfo = await _dbContext.SubCategories
                    .AsNoTracking()
                    .Where(sc => sc.Id == ticket.SubCategoryId)
                    .Select(sc => new
                    {
                        CategoryName = sc.Category.Name,
                        SubCategoryName = sc.Name
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (categoryInfo is not null &&
                    ReimbursementService.IsExpenseReimbursementCategory(categoryInfo.CategoryName, categoryInfo.SubCategoryName))
                {
                    var reimbursement = await _dbContext.ReimbursementDetails
                        .AsNoTracking()
                        .Where(r => r.TicketId == ticket.Id)
                        .Select(r => new { r.Id, r.ApprovedAmount })
                        .FirstOrDefaultAsync(cancellationToken);

                    if (reimbursement is null)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "Reimbursement details must be created before initiating an approval request.");
                    }

                    var hasApprovedApproval = approvalStatuses.Contains(ApprovalStatus.Approved);

                    if (reimbursement.ApprovedAmount.HasValue || hasApprovedApproval)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "Cannot create a new approval request after the reimbursement has been approved.");
                    }
                }

                var now = DateTimeOffset.UtcNow;

                if (ticket.Status == TicketStatus.InProgress || ticket.Status == TicketStatus.Blocked)
                {
                    var oldStatus = ticket.Status;
                    ticket.Status = TicketStatus.WaitingForApproval;
                    ticket.UpdatedAtUtc = now;

                    statusHistory = new TicketStatusHistory
                    {
                        Id = Guid.NewGuid(),
                        TicketId = ticket.Id,
                        OldStatus = oldStatus,
                        NewStatus = TicketStatus.WaitingForApproval,
                        ChangedByUserId = currentUserId,
                        Remarks = "Status automatically updated to WaitingForApproval upon approval request creation.",
                        ChangedAtUtc = now
                    };

                    _dbContext.TicketStatusHistories.Add(statusHistory);
                }

                approval = new Approval
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    RequestedByUserId = currentUserId,
                    DecidedByUserId = null,
                    ApprovalStatus = ApprovalStatus.Pending,
                    ApprovalRemarks = null,
                    RequestedAtUtc = now,
                    DecidedAtUtc = null
                };

                _dbContext.Approvals.Add(approval);

                stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                    ticket.Id,
                    [],
                    includeActiveAdmins: true,
                    excludedUserIds: [currentUserId, ticket.RequesterId],
                    title: "Approval requested",
                    message: $"Approval requested for ticket {ticket.TicketNumber}.",
                    notificationType: NotificationTypes.ApprovalRequested,
                    createdAtUtc: now,
                    cancellationToken);

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                                   SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    DetachApprovalArtifacts(stagedNotifications, statusHistory, null, approval, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                        "A pending approval request already exists for this ticket.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Created pending approval {ApprovalId} for ticket {TicketId} by user {UserId}.",
                    approval.Id,
                    ticket.Id,
                    currentUserId);

                committedTicketNumber = ticket.TicketNumber;
                committedRequesterId = ticket.RequesterId;
                createdDto = await LoadApprovalDtoAsync(approval.Id, cancellationToken);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachApprovalArtifacts(stagedNotifications, statusHistory, null, approval, ticket);
                throw;
            }
        }

        if (createdDto is null)
        {
            return TicketOperationResult<ApprovalResponseDto>.NotFound("Approval request was not found.");
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendApprovalRequestedEmailAsync(
                ticketId,
                committedTicketNumber,
                currentUserId,
                committedRequesterId,
                CancellationToken.None),
            _logger,
            EmailTypes.ApprovalRequested,
            ticketId);

        return TicketOperationResult<ApprovalResponseDto>.Success(createdDto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetTicketApprovalsAsync(
        Guid ticketId,
        Guid currentUserId,
        int page = ApprovalQueryParametersDto.DefaultPage,
        int pageSize = ApprovalQueryParametersDto.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (page < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (pageSize < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.NotFound("Ticket was not found.");
        }

        var ticketVisible = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .AnyAsync(t => t.Id == ticketId, cancellationToken);

        if (!ticketVisible)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.NotFound("Ticket was not found.");
        }

        var effectivePageSize = Math.Min(pageSize, ApprovalQueryParametersDto.MaxPageSize);
        var query = _dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.TicketId == ticketId)
            .OrderBy(a => a.RequestedAtUtc)
            .ThenBy(a => a.Id);

        var result = await GetPagedApprovalsAsync(query, page, effectivePageSize, cancellationToken);
        return TicketOperationResult<ApprovalHistoryResponseDto>.Success(result);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetPendingApprovalsAsync(
        Guid currentUserId,
        int page = ApprovalQueryParametersDto.DefaultPage,
        int pageSize = ApprovalQueryParametersDto.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (page < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (pageSize < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.Forbidden(
                "Only active administrators can view the pending approval queue.");
        }

        var effectivePageSize = Math.Min(pageSize, ApprovalQueryParametersDto.MaxPageSize);
        var query = _dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.ApprovalStatus == ApprovalStatus.Pending)
            .OrderBy(a => a.RequestedAtUtc)
            .ThenBy(a => a.Id);

        var result = await GetPagedApprovalsAsync(query, page, effectivePageSize, cancellationToken);
        return TicketOperationResult<ApprovalHistoryResponseDto>.Success(result);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetApprovalsAsync(
        ApprovalListQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryParameters);
        cancellationToken.ThrowIfCancellationRequested();

        if (queryParameters.Page < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (queryParameters.PageSize < 1)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<ApprovalHistoryResponseDto>.Forbidden(
                "Only active administrators can view approval requests.");
        }

        IQueryable<Approval> filtered = _dbContext.Approvals.AsNoTracking();

        if (queryParameters.Status.HasValue)
        {
            var status = queryParameters.Status.Value;
            filtered = filtered.Where(a => a.ApprovalStatus == status);
        }

        if (queryParameters.RequestedFromUtc.HasValue)
        {
            var from = queryParameters.RequestedFromUtc.Value;
            filtered = filtered.Where(a => a.RequestedAtUtc >= from);
        }

        if (queryParameters.RequestedToUtc.HasValue)
        {
            var to = queryParameters.RequestedToUtc.Value;
            filtered = filtered.Where(a => a.RequestedAtUtc <= to);
        }

        if (queryParameters.DecidedFromUtc.HasValue)
        {
            var from = queryParameters.DecidedFromUtc.Value;
            filtered = filtered.Where(a => a.DecidedAtUtc != null && a.DecidedAtUtc >= from);
        }

        if (queryParameters.DecidedToUtc.HasValue)
        {
            var to = queryParameters.DecidedToUtc.Value;
            filtered = filtered.Where(a => a.DecidedAtUtc != null && a.DecidedAtUtc <= to);
        }

        var effectivePageSize = Math.Min(queryParameters.PageSize, ApprovalListQueryParametersDto.MaxPageSize);
        var ordered = filtered
            .OrderByDescending(a => a.RequestedAtUtc)
            .ThenByDescending(a => a.Id);

        var result = await GetPagedApprovalsAsync(ordered, queryParameters.Page, effectivePageSize, cancellationToken);
        return TicketOperationResult<ApprovalHistoryResponseDto>.Success(result);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalResponseDto>> DecideApprovalAsync(
        Guid approvalId,
        ApprovalDecisionRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.Decision.HasValue ||
            !Enum.IsDefined(request.Decision.Value) ||
            request.Decision.Value == ApprovalStatus.Pending)
        {
            return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                "Decision must be either 'Approved' or 'Rejected'.");
        }

        var targetDecision = request.Decision.Value;
        if (!TryNormalizeDecisionRemarks(targetDecision, request.ApprovalRemarks, out var normalizedRemarks, out var remarksError))
        {
            return TicketOperationResult<ApprovalResponseDto>.BadRequest(remarksError!);
        }

        if (targetDecision == ApprovalStatus.Rejected && request.ApprovedAmount.HasValue)
        {
            return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                "ApprovedAmount must not be provided when rejecting an approval request.");
        }

        decimal? normalizedRequestedApprovedAmount = null;
        if (targetDecision == ApprovalStatus.Approved && request.ApprovedAmount.HasValue)
        {
            if (!ReimbursementService.TryValidateCurrencyAmount(
                    request.ApprovedAmount.Value,
                    "ApprovedAmount",
                    out var validatedAmount,
                    out var amountError))
            {
                return TicketOperationResult<ApprovalResponseDto>.BadRequest(amountError!);
            }

            normalizedRequestedApprovedAmount = validatedAmount;
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                "Only active administrators can decide approval requests.");
        }

        if (approvalId == Guid.Empty)
        {
            return TicketOperationResult<ApprovalResponseDto>.NotFound("Approval request was not found.");
        }

        // TicketId on Approval is immutable; resolve it first so concurrent decisions serialize on the ticket lock.
        var ticketId = await _dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.Id == approvalId)
            .Select(a => (Guid?)a.TicketId)
            .FirstOrDefaultAsync(cancellationToken);

        if (!ticketId.HasValue)
        {
            return TicketOperationResult<ApprovalResponseDto>.NotFound("Approval request was not found.");
        }

        Approval? approval = null;
        Ticket? ticket = null;
        TicketStatusHistory? statusHistory = null;
        ReimbursementDetail? reimbursementDetail = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        ApprovalResponseDto? decidedDto;
        string committedTicketNumber;
        bool isApprovedDecision;
        IReadOnlyCollection<Guid> emailDecisionCandidates;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await SqlServerTransactionHelper.AcquireAppLockAsync(
                    _dbContext,
                    transaction,
                    $"HelpDesk_TicketAssignment:{ticketId.Value:N}",
                    SqlServerTransactionHelper.DefaultLockTimeoutMs,
                    cancellationToken);

                approval = await _dbContext.Approvals
                    .FirstOrDefaultAsync(a => a.Id == approvalId, cancellationToken);
                if (approval is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<ApprovalResponseDto>.NotFound("Approval request was not found.");
                }

                ticket = await _dbContext.Tickets
                    .FirstOrDefaultAsync(t => t.Id == approval.TicketId, cancellationToken);
                if (ticket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval);
                    return TicketOperationResult<ApprovalResponseDto>.NotFound("Ticket was not found.");
                }

                if (ticket.RequesterId == currentUserId)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.Forbidden(
                        "Administrators cannot approve or reject their own tickets.");
                }

                if (approval.ApprovalStatus != ApprovalStatus.Pending)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                        "This approval request has already been decided.");
                }

                if (ticket.Status != TicketStatus.WaitingForApproval)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval, ticket);
                    return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                        "Ticket must be in WaitingForApproval status to record an approval decision.");
                }

                var now = DateTimeOffset.UtcNow;

                var categoryInfo = await _dbContext.SubCategories
                    .AsNoTracking()
                    .Where(sc => sc.Id == ticket.SubCategoryId)
                    .Select(sc => new
                    {
                        CategoryName = sc.Category.Name,
                        SubCategoryName = sc.Name
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                var isReimbursementTicket = categoryInfo is not null &&
                    ReimbursementService.IsExpenseReimbursementCategory(
                        categoryInfo.CategoryName,
                        categoryInfo.SubCategoryName);

                if (!isReimbursementTicket)
                {
                    if (request.ApprovedAmount.HasValue)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "ApprovedAmount is only allowed for Finance & Payroll - Expense Reimbursement tickets.");
                    }
                }
                else if (targetDecision == ApprovalStatus.Approved)
                {
                    reimbursementDetail = await _dbContext.ReimbursementDetails
                        .FirstOrDefaultAsync(r => r.TicketId == ticket.Id, cancellationToken);

                    if (reimbursementDetail is null)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, approval, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "Reimbursement details are required before approving an Expense Reimbursement ticket.");
                    }

                    if (!normalizedRequestedApprovedAmount.HasValue)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, reimbursementDetail, approval, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "ApprovedAmount is required when approving an Expense Reimbursement ticket.");
                    }

                    if (reimbursementDetail.ApprovedAmount.HasValue)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, reimbursementDetail, approval, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "ApprovedAmount has already been set and is immutable.");
                    }

                    if (normalizedRequestedApprovedAmount.Value > reimbursementDetail.RequestedAmount)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, reimbursementDetail, approval, ticket);
                        return TicketOperationResult<ApprovalResponseDto>.BadRequest(
                            "ApprovedAmount must not exceed RequestedAmount.");
                    }

                    reimbursementDetail.ApprovedAmount = normalizedRequestedApprovedAmount.Value;
                    reimbursementDetail.UpdatedAtUtc = now;
                }

                approval.ApprovalStatus = targetDecision;
                approval.DecidedByUserId = currentUserId;
                approval.ApprovalRemarks = normalizedRemarks;
                approval.DecidedAtUtc = now;

                ticket.Status = TicketStatus.InProgress;
                ticket.UpdatedAtUtc = now;

                statusHistory = new TicketStatusHistory
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    OldStatus = TicketStatus.WaitingForApproval,
                    NewStatus = TicketStatus.InProgress,
                    ChangedByUserId = currentUserId,
                    Remarks = targetDecision == ApprovalStatus.Approved
                        ? "Approval request approved."
                        : "Approval request rejected.",
                    ChangedAtUtc = now
                };

                _dbContext.TicketStatusHistories.Add(statusHistory);

                IReadOnlyCollection<Guid> decisionCandidates = ticket.AssignedToId.HasValue
                    ? [ticket.RequesterId, ticket.AssignedToId.Value]
                    : [ticket.RequesterId];

                var isApproved = targetDecision == ApprovalStatus.Approved;
                stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                    ticket.Id,
                    decisionCandidates,
                    includeActiveAdmins: false,
                    excludedUserIds: [currentUserId],
                    title: isApproved ? "Approval approved" : "Approval rejected",
                    message: isApproved
                        ? $"Approval request for ticket {ticket.TicketNumber} has been approved."
                        : $"Approval request for ticket {ticket.TicketNumber} has been rejected.",
                    notificationType: isApproved
                        ? NotificationTypes.ApprovalApproved
                        : NotificationTypes.ApprovalRejected,
                    createdAtUtc: now,
                    cancellationToken);

                // Decision type and ids only: remarks and amounts are intentionally left out of the audit trail.
                _auditService.Record(
                    "Approvals",
                    isApproved ? "Approved" : "Rejected",
                    approval.Id.ToString(),
                    ticket.TicketNumber,
                    $"Approval request {(isApproved ? "approved" : "rejected")} for ticket {ticket.TicketNumber}.");

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Approval {ApprovalId} for ticket {TicketId} decided as {Decision} by admin {AdminUserId}.",
                    approval.Id,
                    ticket.Id,
                    targetDecision,
                    currentUserId);

                committedTicketNumber = ticket.TicketNumber;
                isApprovedDecision = isApproved;
                emailDecisionCandidates = decisionCandidates;
                decidedDto = await LoadApprovalDtoAsync(approval.Id, cancellationToken);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachApprovalArtifacts(stagedNotifications, statusHistory, reimbursementDetail, approval, ticket);
                throw;
            }
        }

        if (decidedDto is null)
        {
            return TicketOperationResult<ApprovalResponseDto>.NotFound("Approval request was not found.");
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendApprovalDecisionEmailAsync(
                ticketId.Value,
                committedTicketNumber,
                isApprovedDecision,
                emailDecisionCandidates,
                currentUserId,
                CancellationToken.None),
            _logger,
            isApprovedDecision ? EmailTypes.ApprovalApproved : EmailTypes.ApprovalRejected,
            ticketId.Value);

        return TicketOperationResult<ApprovalResponseDto>.Success(decidedDto);
    }

    private void DetachApprovalArtifacts(
        IReadOnlyList<Notification> notifications,
        TicketStatusHistory? statusHistory,
        ReimbursementDetail? reimbursementDetail,
        Approval? approval,
        Ticket? ticket)
    {
        foreach (var notification in notifications)
        {
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
        }

        SqlServerTransactionHelper.DetachTrackedEntries(
            _dbContext,
            statusHistory,
            reimbursementDetail,
            approval,
            ticket);
    }

    private Task<ApprovalResponseDto?> LoadApprovalDtoAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.Id == approvalId)
            .Select(ApprovalProjection)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<ApprovalHistoryResponseDto> GetPagedApprovalsAsync(
        IOrderedQueryable<Approval> query,
        int page,
        int effectivePageSize,
        CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)effectivePageSize);

        IReadOnlyList<ApprovalResponseDto> items = totalCount == 0
            ? []
            : await query
                .Skip((page - 1) * effectivePageSize)
                .Take(effectivePageSize)
                .Select(ApprovalProjection)
                .ToListAsync(cancellationToken);

        return new ApprovalHistoryResponseDto
        {
            Items = items,
            Page = page,
            PageSize = effectivePageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }

    private static bool TryNormalizeDecisionRemarks(
        ApprovalStatus decision,
        string? rawRemarks,
        out string? normalizedRemarks,
        out string? errorMessage)
    {
        var trimmed = string.IsNullOrWhiteSpace(rawRemarks) ? null : rawRemarks.Trim();

        if (decision == ApprovalStatus.Rejected && trimmed is null)
        {
            normalizedRemarks = null;
            errorMessage = "ApprovalRemarks are required when rejecting an approval request.";
            return false;
        }

        if (trimmed is not null && trimmed.Length > ApprovalDecisionRequestDto.MaxRemarksLength)
        {
            normalizedRemarks = null;
            errorMessage =
                $"ApprovalRemarks must not exceed {ApprovalDecisionRequestDto.MaxRemarksLength} characters.";
            return false;
        }

        normalizedRemarks = trimmed;
        errorMessage = null;
        return true;
    }
}
