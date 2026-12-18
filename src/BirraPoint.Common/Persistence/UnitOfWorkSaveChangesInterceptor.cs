using BirraPoint.Common.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace BirraPoint.Common.Persistence;

/// <summary>
/// Makes one <c>SaveChangesAsync</c> on any context of the scope commit every context's pending changes (staged audit
/// entries, staged jobs, outbox rows of another context) atomically (FR-096, R-107-2):
/// <list type="bullet">
/// <item>Inside a transaction already open on the scope's connection (an explicit one begun on any context, the job
/// worker's, the inbox runner's) the saving context joins it and the other contexts with changes are saved into it
/// after the main save; the transaction's owner commits or rolls back.</item>
/// <item>With no transaction open, and other contexts holding changes, the saving context begins one, the others are
/// saved into it after the main save, and the unit of work commits it (or rolls it back when any save fails).</item>
/// <item>With nothing pending elsewhere EF behaves exactly as without the interceptor, except that a save committed
/// with no transaction open flushes the after-commit queue (it is itself the commit); a failed save leaves it to the
/// rollback that discards it.</item>
/// </list>
/// EF reports a concurrency failure through <c>ThrowingConcurrencyException</c> while the command's reader is still
/// open, where a rollback is impossible, and never calls <c>SaveChangesFailed</c> for it; a transaction the unit of
/// work still owns when the next save starts is therefore a leftover of such a failure and is rolled back first.
/// The saves of the other contexts run with <see cref="SharedTransaction.SavingParticipants"/> set, so they do not start
/// another round. No execution strategy that retries is configured on the contexts; one would have to wrap the whole
/// unit of work instead of the individual save.
/// </summary>
internal sealed class UnitOfWorkSaveChangesInterceptor(SharedTransaction shared, AfterCommitQueue afterCommit) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        var context = eventData.Context;
        if (context is not null && !shared.SavingParticipants)
        {
            RollBack(TakeOwned());
            if (shared.Current is not null)
            {
                shared.Enlist(context);
            }
            else if (shared.ParticipantsWithChanges(context).Count > 0)
            {
                shared.OwnedByUnitOfWork = context.Database.BeginTransaction();
            }
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        if (context is not null && !shared.SavingParticipants)
        {
            await RollBackAsync(TakeOwned()).ConfigureAwait(false);
            if (shared.Current is not null)
            {
                shared.Enlist(context);
            }
            else if (shared.ParticipantsWithChanges(context).Count > 0)
            {
                shared.OwnedByUnitOfWork = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        var context = eventData.Context;
        if (context is null || shared.SavingParticipants)
        {
            return result;
        }

        if (shared.Current is null)
        {
            // An autocommitted save is a commit: no transaction event will flush what was queued (R-108-2).
            if (afterCommit.HasPending)
            {
                afterCommit.Flush();
            }

            return result;
        }

        var owned = TakeOwned();
        try
        {
            SaveParticipants(context);
            if (owned is not null)
            {
                owned.Commit();
                owned.Dispose();
            }
        }
        catch
        {
            RollBack(owned);
            throw;
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        if (context is null || shared.SavingParticipants)
        {
            return result;
        }

        if (shared.Current is null)
        {
            if (afterCommit.HasPending)
            {
                await afterCommit.FlushAsync().ConfigureAwait(false);
            }

            return result;
        }

        var owned = TakeOwned();
        try
        {
            await SaveParticipantsAsync(context, cancellationToken).ConfigureAwait(false);
            if (owned is not null)
            {
                await owned.CommitAsync(cancellationToken).ConfigureAwait(false);
                await owned.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            await RollBackAsync(owned).ConfigureAwait(false);
            throw;
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (!shared.SavingParticipants)
        {
            RollBack(TakeOwned());
            DiscardWhenNothingIsOpen();
        }
    }

    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (!shared.SavingParticipants)
        {
            await RollBackAsync(TakeOwned()).ConfigureAwait(false);
            DiscardWhenNothingIsOpen();
        }
    }

    /// <summary>A failed save with no transaction left open committed nothing: what was queued must not run.</summary>
    private void DiscardWhenNothingIsOpen()
    {
        if (shared.Current is null)
        {
            afterCommit.Clear();
        }
    }

    private IDbContextTransaction? TakeOwned()
    {
        var owned = shared.OwnedByUnitOfWork;
        shared.OwnedByUnitOfWork = null;
        return owned;
    }

    private void SaveParticipants(DbContext main)
    {
        var participants = shared.ParticipantsWithChanges(main);
        if (participants.Count == 0)
        {
            return;
        }

        shared.SavingParticipants = true;
        try
        {
            foreach (var participant in participants)
            {
                shared.Enlist(participant);
                participant.SaveChanges();
            }
        }
        finally
        {
            shared.SavingParticipants = false;
        }
    }

    private async Task SaveParticipantsAsync(DbContext main, CancellationToken cancellationToken)
    {
        var participants = shared.ParticipantsWithChanges(main);
        if (participants.Count == 0)
        {
            return;
        }

        shared.SavingParticipants = true;
        try
        {
            foreach (var participant in participants)
            {
                shared.Enlist(participant);
                await participant.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            shared.SavingParticipants = false;
        }
    }

    private static void RollBack(IDbContextTransaction? owned)
    {
        if (owned is null)
        {
            return;
        }

        owned.Rollback();
        owned.Dispose();
    }

    private static async Task RollBackAsync(IDbContextTransaction? owned)
    {
        if (owned is null)
        {
            return;
        }

        await owned.RollbackAsync().ConfigureAwait(false);
        await owned.DisposeAsync().ConfigureAwait(false);
    }
}
