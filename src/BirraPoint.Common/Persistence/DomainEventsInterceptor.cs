using BirraPoint.Common.Domain;
using BirraPoint.Common.Messaging;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Common.Persistence;

/// <summary>
/// Dispatches the domain events the tracked aggregates raised, while the save is still open (FR-130, ADR-0045): the
/// handlers run through MediatR before the first statement is sent, so what they write, stage in the outbox
/// (<see cref="IOutboxPublisher"/>) or queue on <see cref="IAfterCommit"/> belongs to the same unit of work and commits,
/// or is dropped, with it. Events handlers raise are dispatched in further rounds, up to <see cref="MaxDepth"/>; a longer
/// chain is a defect and fails the save loudly.
/// Aggregates of every context of the scope are looked at, since a handler may write into any of them. The saves of the
/// other contexts that the unit of work runs afterwards do not dispatch again. Events are taken off the aggregate before
/// they are published, so a failed save does not replay them.
/// </summary>
internal sealed class DomainEventsInterceptor(IServiceProvider services, SharedTransaction shared, AfterCommitQueue afterCommit)
    : SaveChangesInterceptor
{
    /// <summary>Rounds of dispatch allowed for one save (FR-130).</summary>
    internal const int MaxDepth = 10;

    /// <summary>Length of the after-commit queue when the current save started dispatching.</summary>
    private int? _mark;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        DispatchAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await DispatchAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Completed();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Completed();
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => DiscardQueuedByThisSave();

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        DiscardQueuedByThisSave();
        return Task.CompletedTask;
    }

    /// <summary>The save of a participating context runs inside the main one: only the outermost save ends the mark.</summary>
    private void Completed()
    {
        if (!shared.SavingParticipants)
        {
            _mark = null;
        }
    }

    /// <summary>A failed save inside an open transaction is rolled back to its savepoint without a transaction event, and the
    /// caller may catch the failure and commit: what this save's handlers queued would then be pushed for changes that
    /// never happened. What was queued before the save stays (it belongs to earlier, intact work).</summary>
    private void DiscardQueuedByThisSave()
    {
        if (_mark is { } mark)
        {
            afterCommit.DiscardAfter(mark);
        }

        _mark = null;
    }

    private async Task DispatchAsync(DbContext? saving, CancellationToken cancellationToken)
    {
        if (saving is null || shared.SavingParticipants)
        {
            return;
        }

        var dispatched = false;
        _mark = afterCommit.Count;
        try
        {
            var round = 0;
            while (true)
            {
                var events = TakeEvents(saving);
                if (events.Count == 0)
                {
                    break;
                }

                if (++round > MaxDepth)
                {
                    throw new InvalidOperationException(
                        $"Domain events keep raising domain events: more than {MaxDepth} rounds of dispatch in one save (FR-130).");
                }

                var publisher = services.GetService<IPublisher>()
                    ?? throw new InvalidOperationException("Domain events were raised but MediatR is not registered.");
                foreach (var domainEvent in events)
                {
                    await publisher.Publish(domainEvent, cancellationToken).ConfigureAwait(false);
                }

                dispatched = true;
                DetectChanges(saving);
            }
        }
        catch
        {
            // This save never reaches the unit of work's own failure handling: with nothing open to roll back,
            // what the handlers queued for after the commit must not run.
            if (shared.Current is null)
            {
                afterCommit.Clear();
            }
            else
            {
                DiscardQueuedByThisSave();
            }

            throw;
        }

        if (dispatched)
        {
            // Entities the handlers added or changed in the saving context get their timestamps like any other.
            (saving as BirraPointDbContext)?.StampTimestamps();
        }
    }

    /// <summary>The events of every tracked aggregate of the scope, taken off them in tracking order. The scan does not run
    /// change detection (it would on every call of <c>Entries</c>): an aggregate that raised an event is tracked, being loaded
    /// or added through its set; what handlers changed is detected once, after they ran (<see cref="DetectChanges"/>).</summary>
    private List<IDomainEvent> TakeEvents(DbContext saving)
    {
        var events = new List<IDomainEvent>();
        foreach (var tracker in shared.Contexts.Append(saving).Distinct().Select(context => context.ChangeTracker))
        {
            var autoDetect = tracker.AutoDetectChangesEnabled;
            tracker.AutoDetectChangesEnabled = false;
            try
            {
                foreach (var entity in tracker.Entries<Entity>().Select(e => e.Entity).Where(e => e.DomainEvents.Count > 0))
                {
                    events.AddRange(entity.DomainEvents);
                    entity.ClearDomainEvents();
                }
            }
            finally
            {
                tracker.AutoDetectChangesEnabled = autoDetect;
            }
        }

        return events;
    }

    /// <summary>Picks up what the handlers changed on tracked entities and what they linked through navigations, so the
    /// next scan finds the events of new entities and the save sees the changes.</summary>
    private void DetectChanges(DbContext saving)
    {
        foreach (var tracker in shared.Contexts.Append(saving).Distinct().Select(context => context.ChangeTracker))
        {
            tracker.DetectChanges();
        }
    }
}
