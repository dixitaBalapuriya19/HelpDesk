using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Shared SQL Server transactional locking, rollback cleanup, and constraint inspection helpers.
/// </summary>
internal static class SqlServerTransactionHelper
{
    // Canonical lock ordering invariant across Phase 5 Step 5 & Phase 6 Step 3:
    // 1. AutoAssignmentLockName ('HelpDesk_AutoAssignment')
    // 2. AdminMembershipLockName ('HelpDesk_AdminMembership') when Admin membership may be affected
    // 3. Entity-specific lock (e.g., HelpDesk_TicketAssignment:{ticketId} or HelpDesk_AssigneeAvailability:{assigneeId})
    internal const string AutoAssignmentLockName = "HelpDesk_AutoAssignment";
    internal const string AdminMembershipLockName = "HelpDesk_AdminMembership";
    internal const string CatalogManagementLockName = "HelpDesk_CatalogManagement";
    internal const int DefaultLockTimeoutMs = 10000;

    private const int SqlUniqueIndexViolationNumber = 2601;
    private const int SqlUniqueConstraintViolationNumber = 2627;

    internal static async Task AcquireAppLockAsync(
        DbContext dbContext,
        IDbContextTransaction transaction,
        string resourceName,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational())
        {
            return;
        }

        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            DECLARE @lockResult int;
            EXEC @lockResult = sp_getapplock
                @Resource = @resourceName,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = @lockTimeout;
            SELECT @lockResult;
            """;

        var resourceParam = command.CreateParameter();
        resourceParam.ParameterName = "@resourceName";
        resourceParam.DbType = DbType.String;
        resourceParam.Value = resourceName;
        command.Parameters.Add(resourceParam);

        var timeoutParam = command.CreateParameter();
        timeoutParam.ParameterName = "@lockTimeout";
        timeoutParam.DbType = DbType.Int32;
        timeoutParam.Value = timeoutMs;
        command.Parameters.Add(timeoutParam);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        var lockCode = Convert.ToInt32(result);
        if (lockCode < 0)
        {
            throw new InvalidOperationException(
                $"Failed to acquire SQL Server transaction lock '{resourceName}' (code {lockCode}).");
        }
    }

    internal static async Task TryRollbackAsync(
        IDbContextTransaction transaction,
        ILogger logger)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception rollbackEx)
        {
            logger.LogWarning(
                rollbackEx,
                "Failed to roll back database transaction during cleanup.");
        }
    }

    internal static void DetachTrackedEntries(DbContext dbContext, params object?[] entities)
    {
        foreach (var entity in entities)
        {
            if (entity is not null)
            {
                dbContext.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    internal static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlEx &&
        (sqlEx.Number == SqlUniqueIndexViolationNumber || sqlEx.Number == SqlUniqueConstraintViolationNumber);
}
