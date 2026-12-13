namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Optional request payload for generating or refreshing an on-demand AI ticket summary.
/// </summary>
public sealed class GenerateTicketSummaryRequestDto
{
    public bool Refresh { get; set; }
}
