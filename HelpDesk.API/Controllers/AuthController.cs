using System.Globalization;
using System.Security.Claims;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes authentication, session, and password endpoints.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private const string GenericLoginFailureMessage = "Invalid email or password.";
    private const string ForgotPasswordMessage =
        "If an account exists for that email, a password reset link has been sent.";

    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// Authenticates a user by email and password and returns a JWT access token.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequestDto request,
        CancellationToken cancellationToken)
    {
        var response = await _authService.LoginAsync(request.Email, request.Password, cancellationToken);
        if (response is null)
        {
            return Unauthorized(new { message = GenericLoginFailureMessage });
        }

        return Ok(response);
    }

    /// <summary>
    /// Returns the authenticated user's profile and assigned roles.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(CurrentUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var currentUser = await _authService.GetCurrentUserAsync(userId.Value, cancellationToken);
        if (currentUser is null)
        {
            return NotFound(new { message = "User account was not found." });
        }

        return Ok(currentUser);
    }

    /// <summary>
    /// Ends the current session only. The user's other sessions stay signed in.
    /// </summary>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        var tokenId = Guid.TryParse(User.FindFirstValue("jti"), out var jti) ? jti : Guid.Empty;
        if (userId is null || tokenId == Guid.Empty)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var expiresAt = GetTokenExpiry();

        var loggedOut = await _authService.LogoutAsync(userId.Value, tokenId, expiresAt, cancellationToken);
        if (!loggedOut)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        return Ok(new { message = "Logged out successfully." });
    }

    /// <summary>
    /// Changes the signed-in user's password. Signs out other sessions and returns a new token for this one.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _authService.ChangePasswordAsync(
            userId.Value,
            request.CurrentPassword,
            request.NewPassword,
            cancellationToken);

        if (!result.Succeeded)
        {
            return BadRequest(new { message = result.Error });
        }

        return Ok(result.Auth);
    }

    /// <summary>
    /// Starts a password reset. The response is the same whether or not the email belongs to an account.
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        await _authService.ForgotPasswordAsync(request.Email, cancellationToken);
        return Ok(new { message = ForgotPasswordMessage });
    }

    /// <summary>
    /// Completes a password reset with the single-use token from the reset email.
    /// </summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.ResetPasswordAsync(
            request.Email,
            request.Token,
            request.NewPassword,
            cancellationToken);

        if (!result.Succeeded)
        {
            return BadRequest(new { message = result.Error });
        }

        return Ok(new { message = "Your password has been reset. You can now sign in." });
    }

    private Guid? GetCurrentUserId()
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? User.FindFirstValue("sub");

        return Guid.TryParse(userIdValue, out var userId) && userId != Guid.Empty ? userId : null;
    }

    /// <summary>
    /// Reads the token's expiry from its exp claim. Falls back to a day ahead, which is only
    /// used to decide when the revocation row can be cleaned up.
    /// </summary>
    private DateTimeOffset GetTokenExpiry()
    {
        var expValue = User.FindFirstValue("exp");
        if (long.TryParse(expValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expSeconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(expSeconds);
        }

        return DateTimeOffset.UtcNow.AddDays(1);
    }
}
