namespace HelpDesk.API.Services.Background;

/// <summary>
/// Background worker that polls and processes durable <see cref="Models.AiPriorityWorkItem"/> entries
/// outside HTTP request threads.
/// </summary>
public sealed class AiPriorityRecommendationHostedService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(2);

    private readonly AiPriorityRecommendationQueue _signal;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AiPriorityRecommendationHostedService> _logger;

    public AiPriorityRecommendationHostedService(
        AiPriorityRecommendationQueue signal,
        IServiceScopeFactory scopeFactory,
        ILogger<AiPriorityRecommendationHostedService> logger)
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
                var processor = scope.ServiceProvider.GetRequiredService<AiPriorityWorkProcessor>();

                int processed;
                do
                {
                    processed = await processor.ProcessDueBatchAsync(stoppingToken);
                }
                while (processed >= AiPriorityWorkProcessor.DefaultBatchSize && !stoppingToken.IsCancellationRequested);

                await _signal.WaitAsync(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "AI priority work background loop iteration failed safely with {ExceptionType}.",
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
