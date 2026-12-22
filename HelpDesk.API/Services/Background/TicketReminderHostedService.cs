using HelpDesk.API.Options;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services.Background;

/// <summary>
/// Periodically runs <see cref="TicketReminderProcessor"/> outside HTTP request threads.
/// Failures are logged without the exception message and retried after a short backoff.
/// </summary>
public sealed class TicketReminderHostedService : BackgroundService
{
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptionsMonitor<TicketReminderOptions> _options;
    private readonly ILogger<TicketReminderHostedService> _logger;

    public TicketReminderHostedService(
        IServiceScopeFactory scopeFactory,
        IOptionsMonitor<TicketReminderOptions> options,
        ILogger<TicketReminderHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var settings = _options.CurrentValue;
            var delay = TimeSpan.FromMinutes(settings.CheckIntervalMinutes);

            try
            {
                if (settings.Enabled)
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var processor = scope.ServiceProvider.GetRequiredService<TicketReminderProcessor>();
                    var result = await processor.ProcessDueRemindersAsync(DateTimeOffset.UtcNow, stoppingToken);

                    if (result.AssigneeReminders > 0 || result.ApprovalReminders > 0)
                    {
                        _logger.LogInformation(
                            "Ticket reminder pass sent {AssigneeReminders} assignee and {ApprovalReminders} approval reminders.",
                            result.AssigneeReminders,
                            result.ApprovalReminders);
                    }
                }

                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Ticket reminder pass failed safely with {ExceptionType}; retrying after backoff.",
                    ex.GetType().Name);

                try
                {
                    await Task.Delay(ErrorBackoff, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }
}
