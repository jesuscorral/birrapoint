using BirraPoint.Common.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Common.Persistence;

/// <summary>
/// Runs a write in a scope of its own, on its own connection and transaction, so it stays committed when the caller's
/// unit of work later rolls back (R-151-2, ADR-0047). A background consumer uses it for the status that must survive a
/// failed attempt (<c>Running</c>, attempt count, last error), then rethrows so the library retries. Status writes only,
/// never business data: the write does not take part in the caller's transaction, outbox or inbox, and it must not touch rows the caller's open transaction has already modified (it would wait on that transaction's lock).
/// </summary>
public interface IIsolatedWriter
{
    /// <summary>Runs <paramref name="write"/> against the services of a new scope, whose <c>SaveChangesAsync</c> commits on the
    /// scope's own connection. What the write queued on that scope's <see cref="IAfterCommit"/> runs before this call returns.
    /// If the write throws nothing it queued runs.</summary>
    Task RunAsync(Func<IServiceProvider, CancellationToken, Task> write, CancellationToken cancellationToken = default);
}

internal sealed class IsolatedWriter(IServiceScopeFactory scopeFactory) : IIsolatedWriter
{
    public async Task RunAsync(Func<IServiceProvider, CancellationToken, Task> write, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);

        var scope = scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            await write(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);

            // Actions queued after the save are not flushed by it; the write is done and committed here, so run them now.
            var afterCommit = scope.ServiceProvider.GetRequiredService<AfterCommitQueue>();
            if (afterCommit.HasPending)
            {
                await afterCommit.FlushAsync().ConfigureAwait(false);
            }
        }
    }
}
