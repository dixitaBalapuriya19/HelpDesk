using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Categorizes the outcome of a ticket service operation.
/// </summary>
public enum TicketOperationErrorKind
{
    None = 0,
    NotFound,
    ValidationOrBusinessRule,
    Conflict,
    PayloadTooLarge,
    Forbidden,
    UnexpectedFailure
}

/// <summary>
/// Represents the outcome of a ticket service operation.
/// </summary>
public sealed class TicketOperationResult<T>
{
    private TicketOperationResult(
        bool succeeded,
        T? data,
        TicketOperationErrorKind errorKind,
        string? errorMessage)
    {
        Succeeded = succeeded;
        Data = data;
        ErrorKind = errorKind;
        ErrorMessage = errorMessage;
    }

    public bool Succeeded { get; }

    public T? Data { get; }

    public TicketOperationErrorKind ErrorKind { get; }

    public string? ErrorMessage { get; }

    public static TicketOperationResult<T> Success(T data) =>
        new(true, data, TicketOperationErrorKind.None, null);

    public static TicketOperationResult<T> NotFound(string message) =>
        new(false, default, TicketOperationErrorKind.NotFound, message);

    public static TicketOperationResult<T> BadRequest(string message) =>
        new(false, default, TicketOperationErrorKind.ValidationOrBusinessRule, message);

    public static TicketOperationResult<T> Conflict(string message) =>
        new(false, default, TicketOperationErrorKind.Conflict, message);

    public static TicketOperationResult<T> PayloadTooLarge(string message) =>
        new(false, default, TicketOperationErrorKind.PayloadTooLarge, message);

    public static TicketOperationResult<T> Forbidden(string message) =>
        new(false, default, TicketOperationErrorKind.Forbidden, message);

    public static TicketOperationResult<T> Unexpected(string message) =>
        new(false, default, TicketOperationErrorKind.UnexpectedFailure, message);
}

/// <summary>
/// Defines core ticket creation and visibility-enforced retrieval operations.
/// </summary>
public interface ITicketService
{
    /// <summary>
    /// Creates a ticket for the authenticated creator. Admins may set <see cref="CreateTicketRequestDto.RequesterUserId"/>
    /// to create on behalf of an active employee; the creator is always recorded in the initial status history.
    /// </summary>
    Task<TicketOperationResult<TicketResponseDto>> CreateTicketAsync(
        CreateTicketRequestDto request,
        Guid creatorUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketListResponseDto>> GetTicketsAsync(
        TicketQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketResponseDto>> GetTicketByIdAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<RequesterDashboardSummaryDto>> GetRequesterDashboardSummaryAsync(
        Guid requesterUserId,
        CancellationToken cancellationToken = default);

    /// <param name="inactiveBeforeUtc">Cutoff for <see cref="AssigneeDashboardSummaryDto.StaleAssignedCount"/>; null leaves it at zero.</param>
    Task<TicketOperationResult<AssigneeDashboardSummaryDto>> GetAssigneeDashboardSummaryAsync(
        Guid assigneeUserId,
        CancellationToken cancellationToken = default,
        DateTimeOffset? inactiveBeforeUtc = null);
}
