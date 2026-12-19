using System.Reflection;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Common.Domain;
using BirraPoint.Common.Messaging;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// Domain events raised by an aggregate are dispatched while the save is still open, so what their handlers write,
/// stage in the outbox or queue for after the commit joins the change's own unit of work (FR-130, ADR-0045): it
/// commits with it and is dropped with it.
/// </summary>
public sealed class DomainEventsInterceptorTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string ProbeEntity = "ProbeMessage";

    private sealed record ProbeRaised(Guid Marker, int Remaining) : IDomainEvent;

    private sealed record ProbeMessage(Guid Marker);

    /// <summary>What the test handler observed and may be told to do.</summary>
    private sealed class Recorder
    {
        public List<(Guid Marker, int Remaining)> Seen { get; } = [];

        public List<string> AfterCommitRuns { get; } = [];

        public bool EmailExistedWhenHandled { get; set; }

        public bool Endless { get; set; }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
        Justification = "Created by the container.")]
    private sealed class ProbeHandler(OrganizationDbContext db, IOutboxPublisher outbox, IAfterCommit afterCommit, Recorder recorder)
        : INotificationHandler<ProbeRaised>
    {
        public async Task Handle(ProbeRaised notification, CancellationToken cancellationToken)
        {
            recorder.Seen.Add((notification.Marker, notification.Remaining));
            var email = $"handler-{notification.Remaining}-{notification.Marker:N}@brew.example";
            recorder.EmailExistedWhenHandled = await db.Organizers.AsNoTracking().AnyAsync(o => o.Email == email, cancellationToken);
            db.Organizers.Add(NewOrganizer(email));
            await outbox.PublishAsync(new ProbeMessage(notification.Marker), cancellationToken);
            afterCommit.Enqueue(() =>
            {
                recorder.AfterCommitRuns.Add("push");
                return Task.CompletedTask;
            });

            if (notification.Remaining > 0 || recorder.Endless)
            {
                // A second aggregate, raised while the first event is handled.
                var next = NewOrganizer($"chain-{notification.Marker:N}-{notification.Remaining}@brew.example");
                Raise(next, new ProbeRaised(notification.Marker, notification.Remaining - 1));
                db.Organizers.Add(next);
            }
        }
    }

    private static Organizer NewOrganizer(string email) => new()
    {
        KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        Email = email,
        FirstName = "Domain",
        LastName = "Event",
    };

    /// <summary><c>Raise</c> is protected: a real aggregate raises it from its own methods, the test reaches it directly.</summary>
    private static void Raise(Entity entity, IDomainEvent domainEvent) =>
        typeof(Entity).GetMethod("Raise", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .Invoke(entity, [domainEvent]);

    private MessagingHost Host(Recorder recorder) => NewMessagingHost(holdOutbox: true, configureServices: services =>
    {
        services.AddSingleton(recorder);
        services.AddScoped<INotificationHandler<ProbeRaised>, ProbeHandler>();
    });

    [Fact]
    public async Task HandlersRunBeforeTheCommitAndTheirWorkCommitsWithTheChange()
    {
        var recorder = new Recorder();
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            var organizer = NewOrganizer($"origin-{marker:N}@brew.example");
            Raise(organizer, new ProbeRaised(marker, 0));
            db.Organizers.Add(organizer);

            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal([(marker, 0)], recorder.Seen);
        Assert.False(recorder.EmailExistedWhenHandled);
        Assert.Equal(["push"], recorder.AfterCommitRuns);
        await using var check = host.Services.CreateAsyncScope();
        var verify = check.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        Assert.True(await verify.Organizers.AsNoTracking().AnyAsync(o => o.Email == $"origin-{marker:N}@brew.example", TestContext.Current.CancellationToken));
        Assert.True(await verify.Organizers.AsNoTracking().AnyAsync(o => o.Email == $"handler-0-{marker:N}@brew.example", TestContext.Current.CancellationToken));
        Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, ProbeEntity, marker));
    }

    [Fact]
    public async Task ARolledBackTransactionLeavesNoHandlerWorkNoOutboxRowAndNoPush()
    {
        var recorder = new Recorder();
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            var organizer = NewOrganizer($"origin-{marker:N}@brew.example");
            Raise(organizer, new ProbeRaised(marker, 0));
            db.Organizers.Add(organizer);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            Assert.Single(recorder.Seen); // dispatched at save time, before any commit
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(recorder.AfterCommitRuns);
        await using var check = host.Services.CreateAsyncScope();
        var verify = check.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        Assert.False(await verify.Organizers.AsNoTracking().AnyAsync(o => o.Email.EndsWith($"{marker:N}@brew.example"), TestContext.Current.CancellationToken));
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, ProbeEntity, marker));
    }

    [Fact]
    public async Task AFailedSaveInsideAnOpenTransactionDropsOnlyThePushesItsHandlersQueued()
    {
        var recorder = new Recorder();
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var afterCommit = scope.ServiceProvider.GetRequiredService<IAfterCommit>();
        var taken = NewOrganizer($"taken-{marker:N}@brew.example");
        db.Organizers.Add(taken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        afterCommit.Enqueue(() =>
        {
            recorder.AfterCommitRuns.Add("before");
            return Task.CompletedTask;
        });
        var duplicate = NewOrganizer(taken.Email); // the organizer email is unique, so the save fails
        Raise(duplicate, new ProbeRaised(marker, 0));
        db.Organizers.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Single(recorder.Seen); // the handler ran, and queued its push, before the statement failed

        // The caller catches the failure and carries on, as a retry inside a larger transaction does.
        db.ChangeTracker.Clear();
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["before"], recorder.AfterCommitRuns);
    }

    [Fact]
    public async Task EventsRaisedByHandlersAreDispatchedToo()
    {
        var recorder = new Recorder();
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var organizer = NewOrganizer($"origin-{marker:N}@brew.example");
        Raise(organizer, new ProbeRaised(marker, 2));
        db.Organizers.Add(organizer);

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal([(marker, 2), (marker, 1), (marker, 0)], recorder.Seen);
        Assert.Equal(3, await MassTransitDb.OutboxRowCountAsync(ConnectionString, ProbeEntity, marker));
    }

    [Fact]
    public async Task AChainDeeperThanTenFailsLoudlyAndCommitsNothing()
    {
        var recorder = new Recorder { Endless = true };
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            var organizer = NewOrganizer($"origin-{marker:N}@brew.example");
            Raise(organizer, new ProbeRaised(marker, 0));
            db.Organizers.Add(organizer);

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Contains("10", failure.Message, StringComparison.Ordinal);
        }

        Assert.Equal(10, recorder.Seen.Count);
        Assert.Empty(recorder.AfterCommitRuns);
        Assert.Equal(0, await MassTransitDb.OutboxRowCountAsync(ConnectionString, ProbeEntity, marker));
    }

    [Fact]
    public async Task AnEventRaisedByAnUnchangedAggregateIsStillDispatched()
    {
        var recorder = new Recorder();
        await using var host = Host(recorder);
        var marker = Guid.NewGuid();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var organizer = NewOrganizer($"origin-{marker:N}@brew.example");
        db.Organizers.Add(organizer);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Raise(organizer, new ProbeRaised(marker, 0)); // nothing else about the aggregate changed

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal([(marker, 0)], recorder.Seen);
    }
}
