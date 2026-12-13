namespace HelpDesk.API.DTOs.SystemSettings;

/// <summary>
/// Represents the configured reimbursement approval threshold setting.
/// </summary>
public sealed class ReimbursementThresholdResponseDto
{
    public string Key { get; init; } = string.Empty;

    public decimal ThresholdAmount { get; init; }

    public string? Description { get; init; }

    public Guid? UpdatedByUserId { get; init; }

    public DateTimeOffset UpdatedAtUtc { get; init; }
}
