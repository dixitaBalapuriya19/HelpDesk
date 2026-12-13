using HelpDesk.API.DTOs.Users;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Categorizes the outcome of a user-management operation.
/// </summary>
public enum UserManagementErrorKind
{
    None = 0,
    NotFound,
    ValidationOrBusinessRule,
    UnexpectedFailure
}

/// <summary>
/// Represents the outcome of a user-management service call.
/// </summary>
public sealed class UserManagementResult<T>
{
    private UserManagementResult(
        bool succeeded,
        T? data,
        UserManagementErrorKind errorKind,
        string? errorMessage)
    {
        Succeeded = succeeded;
        Data = data;
        ErrorKind = errorKind;
        ErrorMessage = errorMessage;
    }

    public bool Succeeded { get; }

    public T? Data { get; }

    public UserManagementErrorKind ErrorKind { get; }

    public string? ErrorMessage { get; }

    public static UserManagementResult<T> Success(T data) =>
        new(true, data, UserManagementErrorKind.None, null);

    public static UserManagementResult<T> NotFound(string message) =>
        new(false, default, UserManagementErrorKind.NotFound, message);

    public static UserManagementResult<T> BadRequest(string message) =>
        new(false, default, UserManagementErrorKind.ValidationOrBusinessRule, message);

    public static UserManagementResult<T> Unexpected(string message) =>
        new(false, default, UserManagementErrorKind.UnexpectedFailure, message);
}

/// <summary>
/// Defines Admin-only user, role, and account status management operations.
/// </summary>
public interface IUserManagementService
{
    Task<UserManagementResult<UserResponseDto>> CreateUserAsync(
        CreateUserRequestDto request,
        CancellationToken cancellationToken = default);

    Task<UserListResponseDto> GetUsersAsync(
        UserQueryParametersDto? queryParameters = null,
        CancellationToken cancellationToken = default);

    Task<UserManagementResult<UserResponseDto>> GetUserByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<UserManagementResult<UserResponseDto>> UpdateUserAsync(
        Guid userId,
        UpdateUserRequestDto request,
        CancellationToken cancellationToken = default);

    Task<UserManagementResult<UserResponseDto>> UpdateUserRolesAsync(
        Guid userId,
        UpdateUserRolesRequestDto request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<UserManagementResult<UserResponseDto>> UpdateUserStatusAsync(
        Guid userId,
        UpdateUserStatusRequestDto request,
        Guid actorUserId,
        CancellationToken cancellationToken = default);
}
