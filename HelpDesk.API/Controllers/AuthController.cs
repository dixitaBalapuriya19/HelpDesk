using System.Security.Claims;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes authentication and current-user profile endpoints.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private const string GenericLoginFailureMessage = "Invalid email or password.";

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
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdValue, out var userId) || userId == Guid.Empty)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var currentUser = await _authService.GetCurrentUserAsync(userId, cancellationToken);
        if (currentUser is null)
        {
            return NotFound(new { message = "User account was not found." });
        }

        return Ok(currentUser);
    }

    /// <summary>
    /// Revokes the authenticated user's active JWT sessions by rotating their security stamp.
    /// </summary>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdValue, out var userId) || userId == Guid.Empty)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var loggedOut = await _authService.LogoutAsync(userId, cancellationToken);
        if (!loggedOut)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        return Ok(new { message = "Logged out successfully." });
    }
}
