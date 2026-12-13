using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.Models;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HelpDesk.API.Services;

/// <summary>
/// Generates HMAC-SHA256 signed JWT access tokens aligned with configured validation parameters.
/// </summary>
public sealed class JwtTokenService : ITokenService
{
    private readonly JwtOptions _jwtOptions;
    private readonly SigningCredentials _signingCredentials;

    public JwtTokenService(IOptions<JwtOptions> jwtOptions)
    {
        ArgumentNullException.ThrowIfNull(jwtOptions);

        _jwtOptions = jwtOptions.Value;
        var keyBytes = _jwtOptions.ValidateAndDecodeKey();
        var signingKey = new SymmetricSecurityKey(keyBytes);
        _signingCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
    }

    /// <inheritdoc />
    public (string AccessToken, DateTimeOffset ExpiresAtUtc) GenerateAccessToken(
        ApplicationUser user,
        IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);

        if (user.Id == Guid.Empty)
        {
            throw new InvalidOperationException("Cannot issue a token for a user with an empty identifier.");
        }

        if (string.IsNullOrWhiteSpace(user.Email))
        {
            throw new InvalidOperationException("Cannot issue a token for a user without an email address.");
        }

        if (string.IsNullOrWhiteSpace(user.SecurityStamp))
        {
            throw new InvalidOperationException("Cannot issue a token for a user without a security stamp.");
        }

        var utcNow = DateTime.UtcNow;
        var expiresAt = utcNow.AddMinutes(_jwtOptions.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(CustomClaimTypes.SecurityStamp, user.SecurityStamp)
        };

        var distinctRoles = roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var role in distinctRoles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var token = new JwtSecurityToken(
            issuer: _jwtOptions.Issuer,
            audience: _jwtOptions.Audience,
            claims: claims,
            notBefore: utcNow,
            expires: expiresAt,
            signingCredentials: _signingCredentials);

        var encodedToken = new JwtSecurityTokenHandler().WriteToken(token);
        return (encodedToken, new DateTimeOffset(expiresAt, TimeSpan.Zero));
    }
}
