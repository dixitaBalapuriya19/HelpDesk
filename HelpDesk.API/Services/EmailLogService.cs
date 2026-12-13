using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.EmailLogs;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements Admin-only, read-only database querying, filtering, and safe projection for outbound email logs.
/// </summary>
public sealed class EmailLogService : IEmailLogService
{
    private static readonly Expression<Func<EmailLog, EmailLogResponseDto>> EmailLogProjection =
        e => new EmailLogResponseDto
        {
            Id = e.Id,
            TicketId = e.TicketId,
            RecipientEmail = e.RecipientEmail,
            Subject = e.Subject,
            EmailType = e.EmailType,
            Status = e.Status,
            AttemptCount = e.AttemptCount,
            CreatedAtUtc = e.CreatedAtUtc,
            LastAttemptAtUtc = e.LastAttemptAtUtc,
            SentAtUtc = e.SentAtUtc,
            ErrorMessage = e.ErrorMessage
        };

    private sealed record NormalizedEmailLogFilters(
        EmailStatus? Status,
        string? EmailType,
        Guid? TicketId,
        string? RecipientEmail,
        DateTimeOffset? CreatedFromUtc,
        DateTimeOffset? CreatedToUtc);

    private readonly HelpDeskDbContext _dbContext;

    public EmailLogService(HelpDeskDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<EmailLogListResponseDto>> GetEmailLogsAsync(
        EmailLogQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryParameters);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateAndNormalize(queryParameters, out var filters, out var validationResults))
        {
            return TicketOperationResult<EmailLogListResponseDto>.BadRequest(validationResults[0].ErrorMessage ?? "Invalid query parameters.");
        }

        var accessError = await ValidateActiveAdminAsync<EmailLogListResponseDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var page = queryParameters.Page;
        var pageSize = Math.Min(queryParameters.PageSize, EmailLogQueryParametersDto.MaxPageSize);

        var query = ApplyFilters(_dbContext.EmailLogs.AsNoTracking(), filters!);

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        var skip = (long)(page - 1) * pageSize;

        IReadOnlyList<EmailLogResponseDto> items = totalCount == 0 || skip >= totalCount
            ? []
            : await query
                .OrderByDescending(e => e.CreatedAtUtc)
                .ThenByDescending(e => e.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(EmailLogProjection)
                .ToListAsync(cancellationToken);

        return TicketOperationResult<EmailLogListResponseDto>.Success(new EmailLogListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<EmailLogResponseDto>> GetEmailLogByIdAsync(
        Guid emailLogId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateActiveAdminAsync<EmailLogResponseDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        if (emailLogId == Guid.Empty)
        {
            return TicketOperationResult<EmailLogResponseDto>.NotFound("Email log was not found.");
        }

        var emailLog = await _dbContext.EmailLogs
            .AsNoTracking()
            .Where(e => e.Id == emailLogId)
            .Select(EmailLogProjection)
            .FirstOrDefaultAsync(cancellationToken);

        return emailLog is null
            ? TicketOperationResult<EmailLogResponseDto>.NotFound("Email log was not found.")
            : TicketOperationResult<EmailLogResponseDto>.Success(emailLog);
    }

    internal static IEnumerable<ValidationResult> ValidateQueryParameters(EmailLogQueryParametersDto queryParameters)
    {
        TryValidateAndNormalize(queryParameters, out _, out var validationResults);
        return validationResults;
    }

    private async Task<TicketOperationResult<T>?> ValidateActiveAdminAsync<T>(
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
            return TicketOperationResult<T>.Forbidden("Only active administrators can access email logs.");
        }

        return null;
    }

    private static IQueryable<EmailLog> ApplyFilters(
        IQueryable<EmailLog> query,
        NormalizedEmailLogFilters filters)
    {
        if (filters.Status.HasValue)
        {
            var status = filters.Status.Value;
            query = query.Where(e => e.Status == status);
        }

        if (filters.EmailType is not null)
        {
            var emailType = filters.EmailType;
            query = query.Where(e => e.EmailType == emailType);
        }

        if (filters.TicketId.HasValue)
        {
            var ticketId = filters.TicketId.Value;
            query = query.Where(e => e.TicketId == ticketId);
        }

        if (filters.RecipientEmail is not null)
        {
            var recipientEmail = filters.RecipientEmail;
            query = query.Where(e => e.RecipientEmail.Contains(recipientEmail));
        }

        if (filters.CreatedFromUtc.HasValue)
        {
            var fromUtc = filters.CreatedFromUtc.Value;
            query = query.Where(e => e.CreatedAtUtc >= fromUtc);
        }

        if (filters.CreatedToUtc.HasValue)
        {
            var toUtc = filters.CreatedToUtc.Value;
            query = query.Where(e => e.CreatedAtUtc <= toUtc);
        }

        return query;
    }

    private static bool TryValidateAndNormalize(
        EmailLogQueryParametersDto queryParameters,
        out NormalizedEmailLogFilters? filters,
        out List<ValidationResult> validationResults)
    {
        validationResults = [];

        if (queryParameters.Page < 1)
        {
            validationResults.Add(new ValidationResult(
                "Page must be at least 1.",
                [nameof(EmailLogQueryParametersDto.Page)]));
        }

        if (queryParameters.PageSize < 1)
        {
            validationResults.Add(new ValidationResult(
                "PageSize must be at least 1.",
                [nameof(EmailLogQueryParametersDto.PageSize)]));
        }

        if (queryParameters.Status.HasValue && !Enum.IsDefined(queryParameters.Status.Value))
        {
            validationResults.Add(new ValidationResult(
                "Status is not a valid email status.",
                [nameof(EmailLogQueryParametersDto.Status)]));
        }

        string? normalizedEmailType = null;
        if (queryParameters.EmailType is not null)
        {
            if (string.IsNullOrWhiteSpace(queryParameters.EmailType))
            {
                validationResults.Add(new ValidationResult(
                    "EmailType filter must not be whitespace.",
                    [nameof(EmailLogQueryParametersDto.EmailType)]));
            }
            else if (!EmailTypes.TryNormalize(queryParameters.EmailType, out var canonical))
            {
                validationResults.Add(new ValidationResult(
                    "EmailType is not a supported email type.",
                    [nameof(EmailLogQueryParametersDto.EmailType)]));
            }
            else
            {
                normalizedEmailType = canonical;
            }
        }

        if (queryParameters.TicketId.HasValue && queryParameters.TicketId.Value == Guid.Empty)
        {
            validationResults.Add(new ValidationResult(
                "TicketId must be a valid non-empty GUID.",
                [nameof(EmailLogQueryParametersDto.TicketId)]));
        }

        string? normalizedRecipientEmail = null;
        if (queryParameters.RecipientEmail is not null)
        {
            if (string.IsNullOrWhiteSpace(queryParameters.RecipientEmail))
            {
                validationResults.Add(new ValidationResult(
                    "RecipientEmail filter must not be whitespace.",
                    [nameof(EmailLogQueryParametersDto.RecipientEmail)]));
            }
            else
            {
                var trimmed = queryParameters.RecipientEmail.Trim();
                if (trimmed.Length > EmailLogQueryParametersDto.MaxRecipientEmailFilterLength)
                {
                    validationResults.Add(new ValidationResult(
                        $"RecipientEmail filter must not exceed {EmailLogQueryParametersDto.MaxRecipientEmailFilterLength} characters.",
                        [nameof(EmailLogQueryParametersDto.RecipientEmail)]));
                }
                else if (trimmed.Any(char.IsControl))
                {
                    validationResults.Add(new ValidationResult(
                        "RecipientEmail filter contains invalid control characters.",
                        [nameof(EmailLogQueryParametersDto.RecipientEmail)]));
                }
                else
                {
                    normalizedRecipientEmail = trimmed;
                }
            }
        }

        DateTimeOffset? normalizedFromUtc = queryParameters.CreatedFromUtc?.ToUniversalTime();
        DateTimeOffset? normalizedToUtc = queryParameters.CreatedToUtc?.ToUniversalTime();

        if (normalizedFromUtc.HasValue &&
            normalizedToUtc.HasValue &&
            normalizedFromUtc.Value > normalizedToUtc.Value)
        {
            validationResults.Add(new ValidationResult(
                "CreatedFromUtc cannot be later than CreatedToUtc.",
                [nameof(EmailLogQueryParametersDto.CreatedFromUtc), nameof(EmailLogQueryParametersDto.CreatedToUtc)]));
        }

        if (validationResults.Count > 0)
        {
            filters = null;
            return false;
        }

        filters = new NormalizedEmailLogFilters(
            queryParameters.Status,
            normalizedEmailType,
            queryParameters.TicketId,
            normalizedRecipientEmail,
            normalizedFromUtc,
            normalizedToUtc);

        return true;
    }
}
