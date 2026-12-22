using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Cryptography;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Background;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements core ticket creation and role-aware ticket retrieval.
/// </summary>
public sealed class TicketService : ITicketService
{
    private const int MaxTicketNumberGenerationAttempts = 5;
    private const int SqlUniqueIndexViolationNumber = 2601;
    private const int SqlUniqueConstraintViolationNumber = 2627;

    internal static readonly Expression<Func<Ticket, TicketResponseDto>> TicketProjection =
        t => new TicketResponseDto
        {
            Id = t.Id,
            TicketNumber = t.TicketNumber,
            Title = t.Title,
            Description = t.Description,
            RequesterId = t.RequesterId,
            RequesterName = (t.Requester.FirstName + " " + t.Requester.LastName).Trim(),
            SubCategoryId = t.SubCategoryId,
            SubCategoryName = t.SubCategory.Name,
            CategoryName = t.SubCategory.Category.Name,
            Priority = t.Priority,
            Status = t.Status,
            AssignedToId = t.AssignedToId,
            AssigneeName = t.AssignedTo != null
                ? (t.AssignedTo.FirstName + " " + t.AssignedTo.LastName).Trim()
                : null,
            CreatedAtUtc = t.CreatedAtUtc,
            UpdatedAtUtc = t.UpdatedAtUtc,
            ResolvedAtUtc = t.ResolvedAtUtc
        };

    private sealed record NormalizedTicketQueryFilters(
        string? TicketNumber,
        string? Search,
        TicketStatus? Status,
        TicketPriority? Priority,
        Guid? CategoryId,
        Guid? SubCategoryId,
        Guid? AssignedToId,
        TicketAssignmentStateFilter? AssignmentState,
        Guid? RequesterId,
        DateTimeOffset? CreatedFromUtc,
        DateTimeOffset? CreatedToUtc,
        DateTimeOffset? UpdatedFromUtc,
        DateTimeOffset? UpdatedToUtc);

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IEmailService? _emailService;
    private readonly IAiTicketService? _aiTicketService;
    private readonly IAiPriorityRecommendationQueue? _aiPriorityQueue;
    private readonly ILogger<TicketService> _logger;

    public TicketService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        ILogger<TicketService> logger,
        IEmailService? emailService = null,
        IAiTicketService? aiTicketService = null,
        IAiPriorityRecommendationQueue? aiPriorityQueue = null)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _logger = logger;
        _emailService = emailService;
        _aiTicketService = aiTicketService;
        _aiPriorityQueue = aiPriorityQueue;
    }

    /// <inheritdoc />
    /// <summary>
    /// Creates a ticket for the authenticated <paramref name="creatorUserId"/>. When the creator is an Admin and
    /// <see cref="CreateTicketRequestDto.RequesterUserId"/> names a different active employee, the ticket is
    /// owned by that employee while the Admin is recorded as the creator in the initial status history.
    /// </summary>
    public async Task<TicketOperationResult<TicketResponseDto>> CreateTicketAsync(
        CreateTicketRequestDto request,
        Guid creatorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (creatorUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("Authenticated user identifier is invalid.");
        }

        var title = request.Title?.Trim() ?? string.Empty;
        var description = request.Description?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("A valid ticket title is required.");
        }

        if (string.IsNullOrWhiteSpace(description) || description.Length > 4000)
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("A valid ticket description is required.");
        }

        if (!request.SubCategoryId.HasValue || request.SubCategoryId.Value == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("A valid SubCategoryId is required.");
        }

        var (creatorIsActive, creatorRoles, creatorDisplayName) = await GetServerSideUserAccessWithNameAsync(
            _dbContext,
            creatorUserId,
            cancellationToken);
        if (!creatorIsActive)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden("Requester account is inactive or does not exist.");
        }

        var creatorIsAdmin = creatorRoles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase);
        var isOnBehalfOfEmployee = request.RequesterUserId.HasValue && request.RequesterUserId.Value != creatorUserId;

        Guid requesterId;
        string requesterDisplayName;
        if (isOnBehalfOfEmployee)
        {
            // Only server-side Admin role data can authorise creating a ticket for someone else.
            if (!creatorIsAdmin)
            {
                return TicketOperationResult<TicketResponseDto>.Forbidden(
                    "Only Admins can create tickets on behalf of another employee.");
            }

            var employeeId = request.RequesterUserId!.Value;
            var (employeeIsActive, employeeRoles, employeeName) = await GetServerSideUserAccessWithNameAsync(
                _dbContext,
                employeeId,
                cancellationToken);
            if (!employeeIsActive)
            {
                return TicketOperationResult<TicketResponseDto>.BadRequest(
                    "The selected employee was not found or is inactive.");
            }

            if (!employeeRoles.Contains(AppRoles.Requester, StringComparer.OrdinalIgnoreCase))
            {
                return TicketOperationResult<TicketResponseDto>.BadRequest(
                    "The selected user is not an employee who can be a ticket requester.");
            }

            requesterId = employeeId;
            requesterDisplayName = employeeName;
        }
        else
        {
            // Self-service: Requesters, and Admins creating a ticket for themselves.
            if (!creatorRoles.Contains(AppRoles.Requester, StringComparer.OrdinalIgnoreCase) && !creatorIsAdmin)
            {
                return TicketOperationResult<TicketResponseDto>.Forbidden("Only users with the Requester role can create tickets.");
            }

            requesterId = creatorUserId;
            requesterDisplayName = creatorDisplayName;
        }

        // The employee receives the in-app notification only when someone else created the ticket for them.
        IReadOnlyCollection<Guid> notificationCandidateIds = isOnBehalfOfEmployee ? [requesterId] : [];

        var subCategory = await _dbContext.SubCategories
            .AsNoTracking()
            .Where(sc => sc.Id == request.SubCategoryId.Value && sc.IsActive && sc.Category.IsActive)
            .Select(sc => new
            {
                sc.Id,
                sc.Name,
                sc.DefaultPriority,
                CategoryName = sc.Category.Name
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (subCategory is null)
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest(
                "The specified subcategory was not found or is inactive.");
        }

        var utcNow = DateTimeOffset.UtcNow;
        TicketResponseDto? createdTicketDto = null;

        for (var attempt = 1; attempt <= MaxTicketNumberGenerationAttempts; attempt++)
        {
            var ticket = new Ticket
            {
                Id = Guid.NewGuid(),
                TicketNumber = GenerateTicketNumber(utcNow),
                Title = title,
                Description = description,
                RequesterId = requesterId,
                SubCategoryId = subCategory.Id,
                Priority = subCategory.DefaultPriority,
                Status = TicketStatus.New,
                AssignedToId = null,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = null,
                ResolvedAtUtc = null
            };

            TicketStatusHistory? initialStatusHistory = null;
            AiPriorityWorkItem? aiWorkItem = null;
            IReadOnlyList<Notification> stagedNotifications = [];
            _dbContext.Tickets.Add(ticket);

            await using (var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken))
            {
                try
                {
                    try
                    {
                        await _dbContext.SaveChangesAsync(cancellationToken);
                    }
                    catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested && IsUniqueConstraintViolation(ex))
                    {
                        await TryRollbackAsync(transaction);
                        DetachTrackedTicketArtifacts(ticket, initialStatusHistory, aiWorkItem, stagedNotifications);

                        if (attempt < MaxTicketNumberGenerationAttempts)
                        {
                            _logger.LogWarning(
                                "Ticket number collision encountered on attempt {Attempt} for user {CreatorUserId}; retrying with a new ticket number.",
                                attempt,
                                creatorUserId);
                            continue;
                        }

                        _logger.LogError(
                            ex,
                            "Exceeded maximum ticket number generation retries ({MaxAttempts}) for user {CreatorUserId}.",
                            MaxTicketNumberGenerationAttempts,
                            creatorUserId);
                        return TicketOperationResult<TicketResponseDto>.Unexpected(
                            "Unable to generate a unique ticket number. Please retry.");
                    }

                    cancellationToken.ThrowIfCancellationRequested();

                    initialStatusHistory = new TicketStatusHistory
                    {
                        Id = Guid.NewGuid(),
                        TicketId = ticket.Id,
                        OldStatus = null,
                        NewStatus = TicketStatus.New,
                        ChangedByUserId = creatorUserId,
                        ChangedAtUtc = utcNow,
                        Remarks = null
                    };

                    _dbContext.TicketStatusHistories.Add(initialStatusHistory);

                    if (_aiPriorityQueue is not null)
                    {
                        aiWorkItem = new AiPriorityWorkItem
                        {
                            Id = Guid.NewGuid(),
                            TicketId = ticket.Id,
                            Status = AiPriorityWorkStatus.Pending,
                            AttemptCount = 0,
                            NextAttemptAtUtc = utcNow,
                            CreatedAtUtc = utcNow,
                            UpdatedAtUtc = utcNow
                        };
                        _dbContext.AiPriorityWorkItems.Add(aiWorkItem);
                    }

                    stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                        ticket.Id,
                        notificationCandidateIds,
                        includeActiveAdmins: true,
                        excludedActorUserId: creatorUserId,
                        title: "New ticket created",
                        message: $"A new ticket {ticket.TicketNumber} has been created and is awaiting assignment.",
                        notificationType: NotificationTypes.TicketCreated,
                        createdAtUtc: utcNow,
                        cancellationToken);

                    await _dbContext.SaveChangesAsync(cancellationToken);

                    cancellationToken.ThrowIfCancellationRequested();
                    await transaction.CommitAsync(cancellationToken);

                    _logger.LogInformation(
                        "Created ticket {TicketId} ({TicketNumber}) for requester {RequesterId} by creator {CreatorUserId}.",
                        ticket.Id,
                        ticket.TicketNumber,
                        requesterId,
                        creatorUserId);

                    createdTicketDto = new TicketResponseDto
                    {
                        Id = ticket.Id,
                        TicketNumber = ticket.TicketNumber,
                        Title = ticket.Title,
                        Description = ticket.Description,
                        RequesterId = ticket.RequesterId,
                        RequesterName = requesterDisplayName ?? string.Empty,
                        SubCategoryId = subCategory.Id,
                        SubCategoryName = subCategory.Name,
                        CategoryName = subCategory.CategoryName,
                        Priority = ticket.Priority,
                        Status = ticket.Status,
                        AssignedToId = ticket.AssignedToId,
                        AssigneeName = null,
                        CreatedAtUtc = ticket.CreatedAtUtc,
                        UpdatedAtUtc = ticket.UpdatedAtUtc,
                        ResolvedAtUtc = ticket.ResolvedAtUtc
                    };
                }
                catch (Exception)
                {
                    await TryRollbackAsync(transaction);
                    DetachTrackedTicketArtifacts(ticket, initialStatusHistory, aiWorkItem, stagedNotifications);
                    throw;
                }
            }

            if (createdTicketDto is not null)
            {
                break;
            }
        }

        if (createdTicketDto is not null)
        {
            if (_emailService is not null)
            {
                await PostCommitEmailDispatcher.TryExecuteAsync(
                    () => _emailService.SendTicketCreatedEmailAsync(
                        createdTicketDto.Id,
                        createdTicketDto.TicketNumber,
                        createdTicketDto.RequesterId,
                        CancellationToken.None,
                        creatorUserId),
                    _logger,
                    EmailTypes.TicketCreated,
                    createdTicketDto.Id);
            }

            if (_aiPriorityQueue is not null)
            {
                await _aiPriorityQueue.EnqueueAsync(createdTicketDto.Id, CancellationToken.None);
            }
            else if (_aiTicketService is not null)
            {
                await _aiTicketService.GeneratePriorityRecommendationForNewTicketAsync(
                    createdTicketDto.Id,
                    CancellationToken.None);
            }

            return TicketOperationResult<TicketResponseDto>.Success(createdTicketDto);
        }

        return TicketOperationResult<TicketResponseDto>.Unexpected(
            "Unable to create the ticket at this time.");
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketListResponseDto>> GetTicketsAsync(
        TicketQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryParameters);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateAndNormalizeQueryParameters(queryParameters, out var filters, out var validationResults))
        {
            return TicketOperationResult<TicketListResponseDto>.BadRequest(
                validationResults[0].ErrorMessage ?? "Invalid query parameters.");
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketListResponseDto>.Success(new TicketListResponseDto
            {
                Items = [],
                Page = TicketQueryParametersDto.DefaultPage,
                PageSize = TicketQueryParametersDto.DefaultPageSize,
                TotalCount = 0,
                TotalPages = 0
            });
        }

        var page = queryParameters.Page;
        var pageSize = Math.Min(queryParameters.PageSize, TicketQueryParametersDto.MaxPageSize);

        var (isActive, roles) = await GetServerSideUserAccessAsync(_dbContext, currentUserId, cancellationToken);
        if (!isActive)
        {
            return TicketOperationResult<TicketListResponseDto>.Success(new TicketListResponseDto
            {
                Items = [],
                Page = page,
                PageSize = pageSize,
                TotalCount = 0,
                TotalPages = 0
            });
        }

        if (filters!.RequesterId.HasValue && !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<TicketListResponseDto>.Forbidden(
                "Only administrators can filter tickets by requester.");
        }

        var visibleQuery = ApplyVisibilityFilter(
            _dbContext.Tickets.AsNoTracking(),
            currentUserId,
            roles);

        visibleQuery = ApplySearchAndFilters(visibleQuery, filters);

        var totalCount = await visibleQuery.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        var skip = (long)(page - 1) * pageSize;

        IReadOnlyList<TicketResponseDto> items = totalCount == 0 || skip >= totalCount
            ? []
            : await visibleQuery
                .OrderByDescending(t => t.CreatedAtUtc)
                .ThenByDescending(t => t.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(TicketProjection)
                .ToListAsync(cancellationToken);

        return TicketOperationResult<TicketListResponseDto>.Success(new TicketListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        });
    }

    internal static IEnumerable<ValidationResult> ValidateQueryParameters(TicketQueryParametersDto queryParameters)
    {
        TryValidateAndNormalizeQueryParameters(queryParameters, out _, out var validationResults);
        return validationResults;
    }

    private static IQueryable<Ticket> ApplySearchAndFilters(
        IQueryable<Ticket> query,
        NormalizedTicketQueryFilters filters)
    {
        if (filters.TicketNumber is not null)
        {
            var ticketNumber = filters.TicketNumber;
            query = query.Where(t => t.TicketNumber.Contains(ticketNumber));
        }

        if (filters.Search is not null)
        {
            var search = filters.Search;
            query = query.Where(t => t.Title.Contains(search) || t.TicketNumber.Contains(search));
        }

        if (filters.Status.HasValue)
        {
            var status = filters.Status.Value;
            query = query.Where(t => t.Status == status);
        }

        if (filters.Priority.HasValue)
        {
            var priority = filters.Priority.Value;
            query = query.Where(t => t.Priority == priority);
        }

        if (filters.CategoryId.HasValue)
        {
            var categoryId = filters.CategoryId.Value;
            query = query.Where(t => t.SubCategory.CategoryId == categoryId);
        }

        if (filters.SubCategoryId.HasValue)
        {
            var subCategoryId = filters.SubCategoryId.Value;
            query = query.Where(t => t.SubCategoryId == subCategoryId);
        }

        if (filters.AssignedToId.HasValue)
        {
            var assignedToId = filters.AssignedToId.Value;
            query = query.Where(t => t.AssignedToId == assignedToId);
        }

        if (filters.AssignmentState == TicketAssignmentStateFilter.Assigned)
        {
            query = query.Where(t => t.AssignedToId.HasValue);
        }
        else if (filters.AssignmentState == TicketAssignmentStateFilter.Unassigned)
        {
            query = query.Where(t => !t.AssignedToId.HasValue);
        }

        if (filters.RequesterId.HasValue)
        {
            var requesterId = filters.RequesterId.Value;
            query = query.Where(t => t.RequesterId == requesterId);
        }

        if (filters.CreatedFromUtc.HasValue)
        {
            var createdFromUtc = filters.CreatedFromUtc.Value;
            query = query.Where(t => t.CreatedAtUtc >= createdFromUtc);
        }

        if (filters.CreatedToUtc.HasValue)
        {
            var createdToUtc = filters.CreatedToUtc.Value;
            query = query.Where(t => t.CreatedAtUtc <= createdToUtc);
        }

        if (filters.UpdatedFromUtc.HasValue)
        {
            var updatedFromUtc = filters.UpdatedFromUtc.Value;
            query = query.Where(t => t.UpdatedAtUtc.HasValue && t.UpdatedAtUtc.Value >= updatedFromUtc);
        }

        if (filters.UpdatedToUtc.HasValue)
        {
            var updatedToUtc = filters.UpdatedToUtc.Value;
            query = query.Where(t => t.UpdatedAtUtc.HasValue && t.UpdatedAtUtc.Value <= updatedToUtc);
        }

        return query;
    }

    private static bool TryValidateAndNormalizeQueryParameters(
        TicketQueryParametersDto queryParameters,
        out NormalizedTicketQueryFilters? filters,
        out List<ValidationResult> validationResults)
    {
        validationResults = [];

        if (queryParameters.Page < 1)
        {
            validationResults.Add(new ValidationResult("Page must be at least 1.", [nameof(TicketQueryParametersDto.Page)]));
        }

        if (queryParameters.PageSize < 1)
        {
            validationResults.Add(new ValidationResult("PageSize must be at least 1.", [nameof(TicketQueryParametersDto.PageSize)]));
        }

        if (queryParameters.Status.HasValue && !Enum.IsDefined(queryParameters.Status.Value))
        {
            validationResults.Add(new ValidationResult("Status is not a valid ticket status.", [nameof(TicketQueryParametersDto.Status)]));
        }

        if (queryParameters.Priority.HasValue && !Enum.IsDefined(queryParameters.Priority.Value))
        {
            validationResults.Add(new ValidationResult("Priority is not a valid ticket priority.", [nameof(TicketQueryParametersDto.Priority)]));
        }

        if (queryParameters.AssignmentState.HasValue && !Enum.IsDefined(queryParameters.AssignmentState.Value))
        {
            validationResults.Add(new ValidationResult("AssignmentState is not a valid assignment state filter.", [nameof(TicketQueryParametersDto.AssignmentState)]));
        }

        ValidateOptionalGuid(queryParameters.CategoryId, nameof(TicketQueryParametersDto.CategoryId), validationResults);
        ValidateOptionalGuid(queryParameters.SubCategoryId, nameof(TicketQueryParametersDto.SubCategoryId), validationResults);
        ValidateOptionalGuid(queryParameters.AssignedToId, nameof(TicketQueryParametersDto.AssignedToId), validationResults);
        ValidateOptionalGuid(queryParameters.RequesterId, nameof(TicketQueryParametersDto.RequesterId), validationResults);

        var normalizedTicketNumber = ValidateAndNormalizeOptionalText(
            queryParameters.TicketNumber,
            TicketQueryParametersDto.MaxTicketNumberLength,
            nameof(TicketQueryParametersDto.TicketNumber),
            validationResults);

        var normalizedSearch = ValidateAndNormalizeOptionalText(
            queryParameters.Search,
            TicketQueryParametersDto.MaxSearchTextLength,
            nameof(TicketQueryParametersDto.Search),
            validationResults);

        var createdFromUtc = queryParameters.CreatedFromUtc?.ToUniversalTime();
        var createdToUtc = queryParameters.CreatedToUtc?.ToUniversalTime();
        if (createdFromUtc.HasValue && createdToUtc.HasValue && createdFromUtc.Value > createdToUtc.Value)
        {
            validationResults.Add(new ValidationResult(
                "CreatedFromUtc cannot be later than CreatedToUtc.",
                [nameof(TicketQueryParametersDto.CreatedFromUtc), nameof(TicketQueryParametersDto.CreatedToUtc)]));
        }

        var updatedFromUtc = queryParameters.UpdatedFromUtc?.ToUniversalTime();
        var updatedToUtc = queryParameters.UpdatedToUtc?.ToUniversalTime();
        if (updatedFromUtc.HasValue && updatedToUtc.HasValue && updatedFromUtc.Value > updatedToUtc.Value)
        {
            validationResults.Add(new ValidationResult(
                "UpdatedFromUtc cannot be later than UpdatedToUtc.",
                [nameof(TicketQueryParametersDto.UpdatedFromUtc), nameof(TicketQueryParametersDto.UpdatedToUtc)]));
        }

        if (validationResults.Count > 0)
        {
            filters = null;
            return false;
        }

        filters = new NormalizedTicketQueryFilters(
            normalizedTicketNumber,
            normalizedSearch,
            queryParameters.Status,
            queryParameters.Priority,
            queryParameters.CategoryId,
            queryParameters.SubCategoryId,
            queryParameters.AssignedToId,
            queryParameters.AssignmentState,
            queryParameters.RequesterId,
            createdFromUtc,
            createdToUtc,
            updatedFromUtc,
            updatedToUtc);

        return true;
    }

    private static void ValidateOptionalGuid(
        Guid? value,
        string fieldName,
        List<ValidationResult> validationResults)
    {
        if (value.HasValue && value.Value == Guid.Empty)
        {
            validationResults.Add(new ValidationResult(
                $"{fieldName} must be a valid non-empty GUID.",
                [fieldName]));
        }
    }

    private static string? ValidateAndNormalizeOptionalText(
        string? rawValue,
        int maxLength,
        string fieldName,
        List<ValidationResult> validationResults)
    {
        if (rawValue is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            validationResults.Add(new ValidationResult(
                $"{fieldName} filter must not be whitespace.",
                [fieldName]));
            return null;
        }

        var trimmed = rawValue.Trim();
        if (trimmed.Length > maxLength)
        {
            validationResults.Add(new ValidationResult(
                $"{fieldName} filter must not exceed {maxLength} characters.",
                [fieldName]));
            return null;
        }

        if (trimmed.Any(char.IsControl))
        {
            validationResults.Add(new ValidationResult(
                $"{fieldName} filter contains invalid control characters.",
                [fieldName]));
            return null;
        }

        return trimmed;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketResponseDto>> GetTicketByIdAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await GetServerSideUserAccessAsync(_dbContext, currentUserId, cancellationToken);
        if (!isActive)
        {
            return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
        }

        var ticket = await ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(TicketProjection)
            .FirstOrDefaultAsync(cancellationToken);

        return ticket is null
            ? TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.")
            : TicketOperationResult<TicketResponseDto>.Success(ticket);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<RequesterDashboardSummaryDto>> GetRequesterDashboardSummaryAsync(
        Guid requesterUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (requesterUserId == Guid.Empty)
        {
            return TicketOperationResult<RequesterDashboardSummaryDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await GetServerSideUserAccessAsync(_dbContext, requesterUserId, cancellationToken);
        if (!isActive || !roles.Contains(AppRoles.Requester))
        {
            return TicketOperationResult<RequesterDashboardSummaryDto>.Forbidden(
                "Only active Requester accounts can access the requester dashboard summary.");
        }

        var baseQuery = _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.RequesterId == requesterUserId);

        var grouped = await baseQuery
            .GroupBy(t => new { t.Status, t.Priority })
            .Select(g => new
            {
                g.Key.Status,
                g.Key.Priority,
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        var reimbursementCount = await baseQuery
            .CountAsync(t => t.SubCategory.Name.ToLower() == "expense reimbursement", cancellationToken);

        var recentTickets = await baseQuery
            .OrderByDescending(t => t.UpdatedAtUtc ?? t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Take(6)
            .Select(TicketProjection)
            .ToListAsync(cancellationToken);

        return TicketOperationResult<RequesterDashboardSummaryDto>.Success(new RequesterDashboardSummaryDto
        {
            TotalTickets = grouped.Sum(x => x.Count),
            OpenCount = grouped.Where(x => x.Status != TicketStatus.Resolved).Sum(x => x.Count),
            InProgressCount = grouped.Where(x => x.Status == TicketStatus.InProgress).Sum(x => x.Count),
            ResolvedCount = grouped.Where(x => x.Status == TicketStatus.Resolved).Sum(x => x.Count),
            ReimbursementCount = reimbursementCount,
            WaitingApprovalCount = grouped.Where(x => x.Status == TicketStatus.WaitingForApproval).Sum(x => x.Count),
            HighPriorityCount = grouped.Where(x => x.Priority is TicketPriority.Critical or TicketPriority.High).Sum(x => x.Count),
            AttentionCount = grouped.Where(x => x.Status is TicketStatus.Blocked or TicketStatus.Reopened).Sum(x => x.Count),
            StatusCounts = grouped
                .GroupBy(x => x.Status)
                .OrderBy(g => g.Key)
                .Select(g => new TicketStatusCountDto { Status = g.Key, Count = g.Sum(x => x.Count) })
                .ToList(),
            PriorityCounts = grouped
                .GroupBy(x => x.Priority)
                .OrderBy(g => g.Key)
                .Select(g => new TicketPriorityCountDto { Priority = g.Key, Count = g.Sum(x => x.Count) })
                .ToList(),
            RecentTickets = recentTickets
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AssigneeDashboardSummaryDto>> GetAssigneeDashboardSummaryAsync(
        Guid assigneeUserId,
        CancellationToken cancellationToken = default,
        DateTimeOffset? inactiveBeforeUtc = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (assigneeUserId == Guid.Empty)
        {
            return TicketOperationResult<AssigneeDashboardSummaryDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await GetServerSideUserAccessAsync(_dbContext, assigneeUserId, cancellationToken);
        if (!isActive || !roles.Contains(AppRoles.Assignee))
        {
            return TicketOperationResult<AssigneeDashboardSummaryDto>.Forbidden(
                "Only active Assignee accounts can access the assignee dashboard summary.");
        }

        var baseQuery = _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AssignedToId == assigneeUserId);

        var grouped = await baseQuery
            .GroupBy(t => new { t.Status, t.Priority })
            .Select(g => new
            {
                g.Key.Status,
                g.Key.Priority,
                Count = g.Count()
            })
            .ToListAsync(cancellationToken);

        // Open work the assignee must act on that has gone quiet past the reminder threshold.
        var staleAssignedCount = inactiveBeforeUtc.HasValue
            ? await baseQuery.CountAsync(
                t => TicketReminderProcessor.AssigneeActionStatuses.Contains(t.Status)
                     && (t.UpdatedAtUtc ?? t.CreatedAtUtc) <= inactiveBeforeUtc.Value,
                cancellationToken)
            : 0;

        var recentAssignedTickets = await baseQuery
            .OrderBy(t =>
                t.Priority == TicketPriority.Critical ? 1 :
                t.Priority == TicketPriority.High ? 2 :
                t.Priority == TicketPriority.Medium ? 3 : 4)
            .ThenByDescending(t => t.UpdatedAtUtc ?? t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Take(10)
            .Select(TicketProjection)
            .ToListAsync(cancellationToken);

        return TicketOperationResult<AssigneeDashboardSummaryDto>.Success(new AssigneeDashboardSummaryDto
        {
            TotalAssignedCount = grouped.Sum(x => x.Count),
            StaleAssignedCount = staleAssignedCount,
            OpenAssignedCount = grouped.Where(x => x.Status != TicketStatus.Resolved).Sum(x => x.Count),
            NewOrReopenedCount = grouped.Where(x => x.Status is TicketStatus.New or TicketStatus.Reopened).Sum(x => x.Count),
            InProgressCount = grouped.Where(x => x.Status == TicketStatus.InProgress).Sum(x => x.Count),
            ResolvedCount = grouped.Where(x => x.Status == TicketStatus.Resolved).Sum(x => x.Count),
            OpenCriticalCount = grouped.Where(x => x.Status != TicketStatus.Resolved && x.Priority == TicketPriority.Critical).Sum(x => x.Count),
            OpenHighCount = grouped.Where(x => x.Status != TicketStatus.Resolved && x.Priority == TicketPriority.High).Sum(x => x.Count),
            OpenMediumCount = grouped.Where(x => x.Status != TicketStatus.Resolved && x.Priority == TicketPriority.Medium).Sum(x => x.Count),
            OpenLowCount = grouped.Where(x => x.Status != TicketStatus.Resolved && x.Priority == TicketPriority.Low).Sum(x => x.Count),
            StatusCounts = grouped
                .GroupBy(x => x.Status)
                .OrderBy(g => g.Key)
                .Select(g => new TicketStatusCountDto { Status = g.Key, Count = g.Sum(x => x.Count) })
                .ToList(),
            PriorityCounts = grouped
                .GroupBy(x => x.Priority)
                .OrderBy(g => g.Key)
                .Select(g => new TicketPriorityCountDto { Priority = g.Key, Count = g.Sum(x => x.Count) })
                .ToList(),
            RecentAssignedTickets = recentAssignedTickets
        });
    }

    internal static async Task<(bool IsActive, HashSet<string> Roles)> GetServerSideUserAccessAsync(
        HelpDeskDbContext dbContext,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var (isActive, roles, _) = await GetServerSideUserAccessWithNameAsync(dbContext, userId, cancellationToken);
        return (isActive, roles);
    }

    internal static async Task<(bool IsActive, HashSet<string> Roles, string FullName)> GetServerSideUserAccessWithNameAsync(
        HelpDeskDbContext dbContext,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from u in dbContext.Users.AsNoTracking()
            where u.Id == userId
            join ur in dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId into urGroup
            from ur in urGroup.DefaultIfEmpty()
            join r in dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id into rGroup
            from r in rGroup.DefaultIfEmpty()
            select new
            {
                u.IsActive,
                u.FirstName,
                u.LastName,
                RoleName = r != null ? r.Name : null
            }
        ).ToListAsync(cancellationToken);

        if (rows.Count == 0 || !rows[0].IsActive)
        {
            return (false, new HashSet<string>(StringComparer.OrdinalIgnoreCase), string.Empty);
        }

        var fullName = $"{rows[0].FirstName} {rows[0].LastName}".Trim();
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.RoleName))
            {
                roles.Add(row.RoleName);
            }
        }

        return (true, roles, fullName);
    }

    internal static IQueryable<Ticket> ApplyVisibilityFilter(
        IQueryable<Ticket> query,
        Guid currentUserId,
        IReadOnlySet<string> roles)
    {
        if (roles.Contains(AppRoles.Admin))
        {
            return query;
        }

        var isRequester = roles.Contains(AppRoles.Requester);
        var isAssignee = roles.Contains(AppRoles.Assignee);

        return (isRequester, isAssignee) switch
        {
            (true, true) => query.Where(t => t.RequesterId == currentUserId || t.AssignedToId == currentUserId),
            (true, false) => query.Where(t => t.RequesterId == currentUserId),
            (false, true) => query.Where(t => t.AssignedToId == currentUserId),
            _ => query.Where(_ => false)
        };
    }

    private static string GenerateTicketNumber(DateTimeOffset utcNow)
    {
        var randomSuffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        return $"HD-{utcNow:yyyyMMdd}-{randomSuffix}";
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlEx &&
        (sqlEx.Number == SqlUniqueIndexViolationNumber || sqlEx.Number == SqlUniqueConstraintViolationNumber);

    private async Task TryRollbackAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception rollbackEx)
        {
            _logger.LogWarning(
                rollbackEx,
                "Failed to roll back ticket creation transaction during cleanup.");
        }
    }

    private void DetachTrackedTicketArtifacts(
        Ticket ticket,
        TicketStatusHistory? history,
        AiPriorityWorkItem? aiWorkItem,
        IReadOnlyList<Notification> notifications)
    {
        foreach (var notification in notifications)
        {
            _dbContext.Entry(notification).State = EntityState.Detached;
        }

        if (aiWorkItem is not null)
        {
            _dbContext.Entry(aiWorkItem).State = EntityState.Detached;
        }

        if (history is not null)
        {
            _dbContext.Entry(history).State = EntityState.Detached;
        }

        _dbContext.Entry(ticket).State = EntityState.Detached;
    }
}
