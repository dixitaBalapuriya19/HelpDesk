using System.Threading.Channels;

namespace HelpDesk.API.Services.Background;

public interface IEmailOutboxSignal
{
    void Signal();
}

/// <summary>
/// Coalescing wakeup signal for the durable email outbox worker.
/// </summary>
public sealed class EmailOutboxSignal : IEmailOutboxSignal
{
    private readonly Channel<bool> _signalChannel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });

    public void Signal() => _signalChannel.Writer.TryWrite(true);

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
