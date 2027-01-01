using System.Threading.Channels;
using MassTransit;
using MassTransit.Middleware.Outbox;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Common.Messaging.RabbitMq;

/// <summary>
/// Puts things back after a send failed or an endpoint connected (FR-397, FR-410): creates the delay queues that are missing and
/// wakes the outbox, which in the cloud looks for pending messages by itself only every 10 minutes (ADR-0025). It also
/// declares the delay queues once a day, because the free plan deletes queues without use.
/// </summary>
internal sealed partial class BrokerRecovery(
    TransportChoice transport, DelayedMessages delayed, IBusOutboxNotification outbox, ILogger<BrokerRecovery> logger)
    : BackgroundService, ISendObserver, IReceiveEndpointObserver
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Refresh = TimeSpan.FromDays(1);

    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var wait = FirstWait;
            var ready = await TryDeclareAsync(stoppingToken).ConfigureAwait(false);
            while (true)
            {
                // A signal that came while the last round was waiting or working means that it still fails.
                if (ready && !_signals.Reader.TryPeek(out _))
                {
                    wait = FirstWait;
                    await SignalOrRefreshAsync(stoppingToken).ConfigureAwait(false);
                }

                await Task.Delay(wait, stoppingToken).ConfigureAwait(false);
                wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LongestWait.Ticks));
                _signals.Reader.TryRead(out _);
                ready = await TryDeclareAsync(stoppingToken).ConfigureAwait(false);
                if (ready)
                {
                    outbox.Delivered();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    private async Task SignalOrRefreshAsync(CancellationToken stoppingToken)
    {
        using var refresh = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        refresh.CancelAfter(Refresh);
        try
        {
            await _signals.Reader.WaitToReadAsync(refresh.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // A day without signals.
        }
    }

    private async Task<bool> TryDeclareAsync(CancellationToken cancellationToken)
    {
        if (delayed.EntityNames.Count == 0)
        {
            return true;
        }

        try
        {
            await DelayQueues.DeclareAsync(transport.RabbitMq!, delayed.EntityNames, cancellationToken).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // Whatever fails, the broker is not usable yet: it is tried again and never stops the host.
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogNotDeclared(exception.GetType().Name);
            return false;
        }
    }

    private Task SignalAsync()
    {
        _signals.Writer.TryWrite(true);
        return Task.CompletedTask;
    }

    Task ISendObserver.PreSend<T>(SendContext<T> context) => Task.CompletedTask;

    Task ISendObserver.PostSend<T>(SendContext<T> context) => Task.CompletedTask;

    Task ISendObserver.SendFault<T>(SendContext<T> context, Exception exception) => SignalAsync();

    Task IReceiveEndpointObserver.Ready(ReceiveEndpointReady ready) => SignalAsync();

    Task IReceiveEndpointObserver.Stopping(ReceiveEndpointStopping stopping) => Task.CompletedTask;

    Task IReceiveEndpointObserver.Completed(ReceiveEndpointCompleted completed) => Task.CompletedTask;

    Task IReceiveEndpointObserver.Faulted(ReceiveEndpointFaulted faulted) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The delay queues could not be declared in the broker ({ExceptionType}); trying again.")]
    private partial void LogNotDeclared(string exceptionType);
}
