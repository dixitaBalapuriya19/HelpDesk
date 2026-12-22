using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Audit;

/// <summary>Filters for the audit log. Dates are UTC days, both ends included.</summary>
public sealed class AuditLogQueryDto
{
    [MaxLength(50)]
    public string? Area { get; set; }

    [MaxLength(50)]
    public string? Action { get; set; }

    public DateOnly? FromDate { get; set; }

    public DateOnly? ToDate { get; set; }

    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;

    [Range(1, 100)]
    public int PageSize { get; set; } = 25;
}
