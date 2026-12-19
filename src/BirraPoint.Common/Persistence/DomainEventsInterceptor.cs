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

    private async Task DispatchAsync(DbContext? saving, CancellationToken cancellationToken)
    {
        if (saving is null || shared.SavingParticipants)
        {
            return;
        }

        var dispatched = false;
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

            throw;
        }

        if (dispatched)
        {
            // Entities the handlers added or changed in the saving context get their timestamps like any other.
            (saving as BirraPointDbContext)?.StampTimestamps();
        }
    }

    /// <summary>The events of every tracked aggregate of the scope, taken off them in tracking order.</summary>
    private List<IDomainEvent> TakeEvents(DbContext saving)
    {
        var events = new List<IDomainEvent>();
        foreach (var context in shared.Contexts.Append(saving).Distinct())
        {
            foreach (var entity in context.ChangeTracker.Entries<Entity>().Select(e => e.Entity).Where(e => e.DomainEvents.Count > 0))
            {
                events.AddRange(entity.DomainEvents);
                entity.ClearDomainEvents();
            }
        }

        return events;
    }
}
