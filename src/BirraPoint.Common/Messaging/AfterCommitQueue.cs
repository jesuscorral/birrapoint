using Microsoft.Extensions.Logging;

namespace BirraPoint.Common.Messaging;

/// <summary>Scoped queue behind <see cref="IAfterCommit"/>. The shared-transaction interceptor flushes it on the first
/// commit after something was enqueued and clears it on rollback. It is keyed on the DI scope, never on the
/// transaction object, because Npgsql reuses one transaction instance per connection and MassTransit commits an
/// earlier transaction (the inbox row) in a consumer scope before the consumer body enqueues anything (R-108-2).</summary>
internal sealed partial class AfterCommitQueue(ILogger<AfterCommitQueue> logger) : IAfterCommit
{
    private List<Func<Task>> _pending = [];

    public bool HasPending => _pending.Count > 0;

    public void Enqueue(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _pending.Add(action);
    }

    public void Clear() => _pending = [];

    /// <summary>How many actions are queued now: a mark for <see cref="DiscardAfter"/>.</summary>
    public int Count => _pending.Count;

    /// <summary>Drops what was queued after <paramref name="mark"/> (a <see cref="Count"/> taken earlier), keeping the rest.</summary>
    public void DiscardAfter(int mark)
    {
        if (mark < _pending.Count)
        {
            _pending.RemoveRange(mark, _pending.Count - mark);
        }
    }

    /// <summary>Runs what was queued before the call, in order. A failing action is logged and does not stop the
    /// others: the commit already happened.</summary>
    public async Task FlushAsync()
    {
        var batch = _pending;
        _pending = [];
        foreach (var action in batch)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The commit already happened; one failing push must not stop the others or the request.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                ActionFailed(logger, ex);
            }
        }
    }

    /// <summary>Synchronous fallback for the sync commit paths of the interceptor: it blocks the calling thread until the
    /// queued pushes finish. Every slice and consumer commits through <c>SaveChangesAsync</c>/<c>CommitAsync</c>, which use
    /// <see cref="FlushAsync"/>; queued realtime pushes are not supported on a synchronous commit.</summary>
    public void Flush() => FlushAsync().GetAwaiter().GetResult();

    [LoggerMessage(Level = LogLevel.Error, Message = "An after-commit action failed; the transaction had already committed.")]
    private static partial void ActionFailed(ILogger logger, Exception exception);
}
