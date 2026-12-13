using System.Threading.Channels;
using HelpDesk.API.Services.Interfaces;

namespace HelpDesk.API.Services.Background;

/// <summary>
/// Coalescing wake-up signal for the durable <see cref="Models.AiPriorityWorkItem"/> worker.
/// Durable work items are persisted in the database; this channel only accelerates worker wakeup.
/// </summary>
public sealed class AiPriorityRecommendationQueue : IAiPriorityRecommendationQueue
{
    private readonly Channel<bool> _signalChannel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });

    public ValueTask EnqueueAsync(Guid ticketId, CancellationToken cancellationToken = default)
    {
        if (ticketId != Guid.Empty)
        {
            _signalChannel.Writer.TryWrite(true);
        }

        return ValueTask.CompletedTask;
    }

    internal async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await _signalChannel.Reader.ReadAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Periodic poll wakeup elapsed.
        }
    }
}
