using HelpDesk.API.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Verifies SQL Server database connectivity without exposing connection strings or exception details.
/// </summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly HelpDeskDbContext _dbContext;

    public DatabaseHealthCheck(HelpDeskDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("Database connection succeeded.")
                : HealthCheckResult.Unhealthy("Database connection failed.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Database health check was cancelled.");
        }
        catch
        {
            return HealthCheckResult.Unhealthy("Database connection failed.");
        }
    }
}
