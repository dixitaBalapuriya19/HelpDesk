namespace HelpDesk.API.Models;

/// <summary>
/// Records a single JWT (identified by its <c>jti</c> claim) that was ended by an explicit logout.
/// Rows are only needed until the token would have expired on its own, after which they can be purged.
/// </summary>
public class RevokedToken
{
    /// <summary>The JWT ID (<c>jti</c> claim) of the revoked access token.</summary>
    public Guid TokenId { get; set; }

    public Guid UserId { get; set; }

    /// <summary>When the revoked token would have expired anyway. Used for cleanup.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    public DateTimeOffset RevokedAtUtc { get; set; }
}
