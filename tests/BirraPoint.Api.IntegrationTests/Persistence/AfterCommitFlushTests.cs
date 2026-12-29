using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// Work queued on <see cref="IAfterCommit"/> (realtime pushes of consumers, R-108-2) runs once the scope's unit of
/// work committed, never before, and is dropped when the transaction rolls back or fails: the shared-transaction
/// interceptor flushes the queue on a real commit and clears it otherwise.
/// </summary>
public sealed class AfterCommitFlushTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static Organizer NewOrganizer() => new()
    {
        KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        Email = $"after-commit-{Guid.NewGuid():N}@brew.example",
        FirstName = "After",
        LastName = "Commit",
    };

    /// <summary>A staged outbox message is a pending change of another context, so the save runs in a transaction of the unit of
    /// work (FR-096): a real commit or rollback is then there to flush or discard the queue.</summary>
    private static Task StageEventAsync(IServiceProvider services) =>
        services.GetRequiredService<IOutboxPublisher>().PublishAsync(new EvaluationCorrected(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

    [Fact]
    public async Task AQueuedActionRunsAfterTheUnitOfWorkCommits()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var runs = 0;
        afterCommit.Enqueue(() =>
        {
            runs++;
            return Task.CompletedTask;
        });
        organization.Organizers.Add(NewOrganizer());
        await StageEventAsync(scope.ServiceProvider);

        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, runs);
        organization.Organizers.Add(NewOrganizer());
        await StageEventAsync(scope.ServiceProvider);
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, runs); // flushed once, not again by the next commit

    }

    [Fact]
    public async Task AQueuedActionAlsoRunsAfterASaveThatNeededNoTransaction()
    {
        // A lone single-statement save commits without a transaction event, so nothing would flush the queue and the
        // action would linger unrun in the scope: the guarantee of IAfterCommit must not depend on how EF batches.
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var runs = 0;
        scope.ServiceProvider.GetRequiredService<IAfterCommit>().Enqueue(() =>
        {
            runs++;
            return Task.CompletedTask;
        });
        organization.Organizers.Add(NewOrganizer());

        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task AQueuedActionDoesNotRunBeforeAnExplicitTransactionCommits()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var runs = 0;
        await using var transaction = await organization.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        afterCommit.Enqueue(() =>
        {
            runs++;
            return Task.CompletedTask;
        });
        organization.Organizers.Add(NewOrganizer());

        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, runs);

        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task ARolledBackTransactionDiscardsTheQueuedActionForGood()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var runs = 0;
        await using (var transaction = await organization.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            afterCommit.Enqueue(() =>
            {
                runs++;
                return Task.CompletedTask;
            });
            organization.Organizers.Add(NewOrganizer());
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, runs);
        organization.ChangeTracker.Clear();
        organization.Organizers.Add(NewOrganizer());
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, runs); // a later commit does not resurrect it
    }

    [Fact]
    public async Task AFailedSaveDiscardsTheQueuedAction()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var taken = NewOrganizer();
        organization.Organizers.Add(taken);
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        var runs = 0;
        afterCommit.Enqueue(() =>
        {
            runs++;
            return Task.CompletedTask;
        });
        var duplicate = NewOrganizer();
        duplicate.Email = taken.Email; // the organizer email is unique, so the save fails

        organization.Organizers.Add(duplicate);
        await StageEventAsync(scope.ServiceProvider);
        await Assert.ThrowsAsync<DbUpdateException>(() => organization.SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, runs);
        organization.ChangeTracker.Clear();
        organization.Organizers.Add(NewOrganizer());
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, runs);
    }

    [Fact]
    public async Task AFailingActionDoesNotUndoTheCommitNorStopTheOthers()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var order = new List<string>();
        afterCommit.Enqueue(() =>
        {
            order.Add("first");
            return Task.CompletedTask;
        });
        afterCommit.Enqueue(() => throw new InvalidOperationException("push failed"));
        afterCommit.Enqueue(() =>
        {
            order.Add("third");
            return Task.CompletedTask;
        });
        var organizer = NewOrganizer();
        organization.Organizers.Add(organizer);
        await StageEventAsync(scope.ServiceProvider);

        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["first", "third"], order);
        organization.ChangeTracker.Clear();
        Assert.True(await organization.Organizers.AsNoTracking().AnyAsync(o => o.Email == organizer.Email, TestContext.Current.CancellationToken));
    }
}
