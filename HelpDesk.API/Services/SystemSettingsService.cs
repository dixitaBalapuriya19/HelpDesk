using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.SystemSettings;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements Admin-only management and internal lookup of configurable non-secret SystemSettings values.
/// </summary>
public sealed class SystemSettingsService : ISystemSettingsService
{
    private const string ThresholdDescription =
        "Configured reimbursement amount threshold (INR) above which claims are flagged as exceeding standard limit.";

    private readonly HelpDeskDbContext _dbContext;
    private readonly IAuditService _auditService;
    private readonly ILogger<SystemSettingsService> _logger;

    public SystemSettingsService(
        HelpDeskDbContext dbContext,
        IAuditService auditService,
        ILogger<SystemSettingsService> logger)
    {
        _dbContext = dbContext;
        _auditService = auditService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementThresholdResponseDto>> GetReimbursementThresholdAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateActiveAdminAsync(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var setting = await _dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == SystemSettingKeys.ReimbursementApprovalThreshold)
            .Select(s => new
            {
                s.Key,
                s.Value,
                s.Description,
                s.UpdatedByUserId,
                s.UpdatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);

        var effectiveAmount = TryParseThresholdValue(setting?.Value, out var parsed)
            ? parsed
            : SystemSettingKeys.DefaultReimbursementApprovalThreshold;

        return TicketOperationResult<ReimbursementThresholdResponseDto>.Success(new ReimbursementThresholdResponseDto
        {
            Key = SystemSettingKeys.ReimbursementApprovalThreshold,
            ThresholdAmount = effectiveAmount,
            Description = setting?.Description ?? ThresholdDescription,
            UpdatedByUserId = setting?.UpdatedByUserId,
            UpdatedAtUtc = setting?.UpdatedAtUtc ?? DateTimeOffset.UtcNow
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementThresholdResponseDto>> UpdateReimbursementThresholdAsync(
        UpdateReimbursementThresholdRequestDto request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeThreshold(request.ThresholdAmount, out var normalizedThreshold, out var validationError))
        {
            return TicketOperationResult<ReimbursementThresholdResponseDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync(adminUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        SystemSetting? setting = null;
        var created = false;
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                SqlServerTransactionHelper.CatalogManagementLockName,
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var utcNow = DateTimeOffset.UtcNow;
            var formattedValue = normalizedThreshold.ToString("0.00", CultureInfo.InvariantCulture);

            setting = await _dbContext.SystemSettings
                .FirstOrDefaultAsync(
                    s => s.Key == SystemSettingKeys.ReimbursementApprovalThreshold,
                    cancellationToken);

            if (setting is null)
            {
                created = true;
                setting = new SystemSetting
                {
                    Id = Guid.NewGuid(),
                    Key = SystemSettingKeys.ReimbursementApprovalThreshold,
                    Value = formattedValue,
                    Description = ThresholdDescription,
                    UpdatedByUserId = adminUserId,
                    UpdatedAtUtc = utcNow
                };
                _dbContext.SystemSettings.Add(setting);
            }
            else
            {
                setting.Value = formattedValue;
                setting.Description = ThresholdDescription;
                setting.UpdatedByUserId = adminUserId;
                setting.UpdatedAtUtc = utcNow;
            }

            _auditService.Record(
                "Settings",
                "Updated",
                "ReimbursementApprovalThreshold",
                "Reimbursement approval threshold",
                $"Threshold set to {formattedValue} INR.");

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated SystemSetting '{Key}' to {ThresholdAmount} by Admin {AdminUserId}.",
                SystemSettingKeys.ReimbursementApprovalThreshold,
                formattedValue,
                adminUserId);

            return TicketOperationResult<ReimbursementThresholdResponseDto>.Success(new ReimbursementThresholdResponseDto
            {
                Key = setting.Key,
                ThresholdAmount = normalizedThreshold,
                Description = setting.Description,
                UpdatedByUserId = setting.UpdatedByUserId,
                UpdatedAtUtc = setting.UpdatedAtUtc
            });
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            if (created && setting is not null)
            {
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, setting);
            }
            else if (setting is not null)
            {
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, setting);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public Task<decimal> GetEffectiveReimbursementThresholdAsync(CancellationToken cancellationToken = default) =>
        GetEffectiveReimbursementThresholdAsync(_dbContext, cancellationToken);

    internal static async Task<decimal> GetEffectiveReimbursementThresholdAsync(
        HelpDeskDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var rawValue = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == SystemSettingKeys.ReimbursementApprovalThreshold)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        return TryParseThresholdValue(rawValue, out var parsed)
            ? parsed
            : SystemSettingKeys.DefaultReimbursementApprovalThreshold;
    }

    internal static IEnumerable<ValidationResult> ValidateReimbursementThreshold(decimal? thresholdAmount)
    {
        if (!TryNormalizeThreshold(thresholdAmount, out _, out var errorMessage))
        {
            yield return new ValidationResult(
                errorMessage!,
                [nameof(UpdateReimbursementThresholdRequestDto.ThresholdAmount)]);
        }
    }

    private async Task<TicketOperationResult<ReimbursementThresholdResponseDto>?> ValidateActiveAdminAsync(
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementThresholdResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<ReimbursementThresholdResponseDto>.Forbidden(
                "Only active administrators can manage system settings.");
        }

        return null;
    }

    private static bool TryNormalizeThreshold(
        decimal? rawThreshold,
        out decimal normalizedThreshold,
        out string? errorMessage)
    {
        normalizedThreshold = 0m;

        if (!rawThreshold.HasValue)
        {
            errorMessage = "ThresholdAmount is required.";
            return false;
        }

        var value = rawThreshold.Value;
        if (value < 0m)
        {
            errorMessage = "ThresholdAmount must be non-negative.";
            return false;
        }

        if (value > ReimbursementService.MaxDatabaseAmount)
        {
            errorMessage = $"ThresholdAmount must not exceed {ReimbursementService.MaxDatabaseAmount}.";
            return false;
        }

        if (decimal.Round(value, 2, MidpointRounding.AwayFromZero) != value)
        {
            errorMessage = "ThresholdAmount must not have more than 2 decimal places.";
            return false;
        }

        normalizedThreshold = decimal.Round(value, 2, MidpointRounding.AwayFromZero);
        errorMessage = null;
        return true;
    }

    private static bool TryParseThresholdValue(string? rawValue, out decimal threshold)
    {
        threshold = 0m;
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return false;
        }

        if (!decimal.TryParse(
                rawValue.Trim(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var parsed))
        {
            return false;
        }

        if (parsed < 0m ||
            parsed > ReimbursementService.MaxDatabaseAmount ||
            decimal.Round(parsed, 2, MidpointRounding.AwayFromZero) != parsed)
        {
            return false;
        }

        threshold = decimal.Round(parsed, 2, MidpointRounding.AwayFromZero);
        return true;
    }
}
