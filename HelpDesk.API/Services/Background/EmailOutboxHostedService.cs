namespace HelpDesk.API.Services.Background;

/// <summary>
/// Background worker that processes due <see cref="Models.EmailOutboxItem"/> entries
/// outside HTTP request threads.
/// </summary>
public sealed class EmailOutboxHostedService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(2);

    private readonly EmailOutboxSignal _signal;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmailOutboxHostedService> _logger;

    public EmailOutboxHostedService(
        EmailOutboxSignal signal,
        IServiceScopeFactory scopeFactory,
        ILogger<EmailOutboxHostedService> logger)
    {
        _signal = signal;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();

                int processed;
                do
                {
                    processed = await processor.ProcessDueBatchAsync(stoppingToken);
                }
                while (processed >= EmailOutboxProcessor.DefaultBatchSize && !stoppingToken.IsCancellationRequested);

                await _signal.WaitAsync(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Email outbox background loop iteration failed safely with {ExceptionType}.",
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
