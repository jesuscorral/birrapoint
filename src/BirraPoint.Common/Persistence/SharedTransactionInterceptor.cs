using System.Data.Common;
using BirraPoint.Common.Messaging;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BirraPoint.Common.Persistence;

/// <summary>
/// Records the scope's database transaction in <see cref="SharedTransaction"/> when any context begins (or is given)
/// one and clears it when it commits, rolls back or fails, so the other contexts can join it (R-107-2). The first
/// commit after something was queued in <see cref="AfterCommitQueue"/> flushes it; a rollback discards it (R-108-2).
/// When a transaction of the messaging context ends, that context forgets the inbox rows it tracked: the consumer outbox of
/// MassTransit reads its inbox row again after committing the claim of a message, and a tracked instance would answer
/// with the values from before another delivery of the same message consumed it, so a duplicate delivery would run
/// the consumer a second time (R-108-2).
/// </summary>
internal sealed class SharedTransactionInterceptor(SharedTransaction shared, AfterCommitQueue afterCommit) : DbTransactionInterceptor
{
    public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        shared.Started(result);
        return result;
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        shared.Started(result);
        return ValueTask.FromResult(result);
    }

    public override DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        shared.Started(result);
        return result;
    }

    public override ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        shared.Started(result);
        return ValueTask.FromResult(result);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        base.TransactionCommitted(transaction, eventData);
        if (afterCommit.HasPending)
        {
            // Synchronous fallback only: blocks until the queued pushes finish (see AfterCommitQueue.Flush).
            afterCommit.Flush();
        }
    }

    public override async Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        await base.TransactionCommittedAsync(transaction, eventData, cancellationToken).ConfigureAwait(false);
        if (afterCommit.HasPending)
        {
            await afterCommit.FlushAsync().ConfigureAwait(false);
        }
    }

    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        afterCommit.Clear();
        base.TransactionRolledBack(transaction, eventData);
    }

    public override Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        afterCommit.Clear();
        return base.TransactionRolledBackAsync(transaction, eventData, cancellationToken);
    }

    public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        afterCommit.Clear();
        base.TransactionFailed(transaction, eventData);
    }

    public override Task TransactionFailedAsync(
        DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        shared.Ended(transaction);
        ForgetMessagingState(eventData);
        afterCommit.Clear();
        return base.TransactionFailedAsync(transaction, eventData, cancellationToken);
    }

    private static void ForgetMessagingState(TransactionEndEventData eventData)
    {
        if (eventData.Context is MessagingDbContext messaging)
        {
            // Only the inbox rows: the staged outbox entries must stay tracked, MassTransit tells its delivery service
            // that a commit happened by looking at their state when the scope ends.
            foreach (var entry in messaging.ChangeTracker.Entries<InboxState>().ToList())
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
