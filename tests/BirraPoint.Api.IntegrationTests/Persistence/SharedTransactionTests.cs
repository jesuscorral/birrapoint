using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Catalog.Persistence;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Persistence.Audit;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Audit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BirraPoint.Api.IntegrationTests.Persistence;

/// <summary>
/// One request scope shares one connection and one transaction across every data context (FR-096): a single
/// <c>SaveChangesAsync</c> on a module context commits the module rows together with the audit entry
/// and the shared outbox message, and a failure or rollback leaves none of them. Rows are inspected over a separate
/// connection, so only committed data counts. The host runs without the outbox delivery service so the staged message
/// stays where the publisher put it.
/// </summary>
public sealed class SharedTransactionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
        Justification = "Instantiated by the DI container.")]
    private sealed class FixedAuditActor : IAuditActorAccessor
    {
        public string ActorUserId => "shared-transaction-test";
    }

    /// <summary>The three writes of one unit of work, identified by values no other test uses.</summary>
    private sealed record Staged(string OrganizerEmail, string AuditEntityId, Guid EventCompetitionId);

    private sealed record Counts(long Organizers, long AuditLogs, long OutboxMessages)
    {
        public static readonly Counts None = new(0, 0, 0);

        public static readonly Counts All = new(1, 1, 1);
    }

    private WebApplicationFactory<Program> NewHost() =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                // Keeps the committed message in the outbox instead of delivering and deleting it.
                foreach (var descriptor in services
                    .Where(d => d.ServiceType == typeof(IHostedService)
                        && d.ImplementationType is { Name: var name } && name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal))
                    .ToList())
                {
                    services.Remove(descriptor);
                }

                // The real accessor reads the HTTP caller; there is no request here.
                services.RemoveAll<IAuditActorAccessor>();
                services.AddSingleton<IAuditActorAccessor, FixedAuditActor>();
            });
        });

    /// <summary>Stages a module row, an audit entry and an outbox message; saves nothing.</summary>
    private static async Task<Staged> StageEverythingAsync(IServiceProvider services, OrganizationDbContext organization, string? organizerEmail = null, string? auditEntityId = null)
    {
        var email = organizerEmail ?? $"shared-{Guid.NewGuid():N}@brew.example";
        var staged = new Staged(email, auditEntityId ?? Guid.NewGuid().ToString("N"), Guid.Empty);

        organization.Organizers.Add(NewOrganizer(email));
        services.GetRequiredService<IAuditWriter>().Record("SharedTransactionProbe", "Organizer", staged.AuditEntityId);
        var competitionId = Guid.NewGuid();
        await services.GetRequiredService<IOutboxPublisher>().PublishAsync(new EvaluationCorrected(competitionId, Guid.NewGuid(), Guid.NewGuid()));
        return staged with { EventCompetitionId = competitionId };
    }

    private static Organizer NewOrganizer(string email) => new()
    {
        KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        Email = email,
        FirstName = "Shared",
        LastName = "Transaction",
    };

    private async Task<Counts> CountAsync(Staged staged)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return new Counts(
            await ScalarAsync(connection, """SELECT count(*) FROM organization."Organizers" WHERE "Email" = @v""", staged.OrganizerEmail),
            await ScalarAsync(connection, """SELECT count(*) FROM audit."AuditLogs" WHERE "EntityId" = @v""", staged.AuditEntityId),
            await ScalarAsync(
                connection, """SELECT count(*) FROM messaging."OutboxMessage" WHERE "Body" ILIKE '%' || @v || '%'""", staged.EventCompetitionId.ToString()));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Test-only statements built from constants; no user input.")]
    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql, object value)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("v", value);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task OneModuleSaveCommitsTheModuleRowTheAuditEntryAndTheOutboxEvent()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization);

        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Counts.All, await CountAsync(staged));
    }

    [Fact]
    public async Task AFailingModuleSaveLeavesNoneOfTheThreeWrites()
    {
        await using var host = NewHost();
        var taken = $"taken-{Guid.NewGuid():N}@brew.example";
        await using (var seedScope = host.Services.CreateAsyncScope())
        {
            var seed = seedScope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            seed.Organizers.Add(NewOrganizer(taken));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        // The organizer email is unique, so this save violates the index after the other two are staged.
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization, organizerEmail: taken);

        await Assert.ThrowsAsync<DbUpdateException>(() => organization.SaveChangesAsync(TestContext.Current.CancellationToken));

        var counts = await CountAsync(staged);
        Assert.Equal(1, counts.Organizers); // only the pre-existing row
        Assert.Equal(0, counts.AuditLogs);
        Assert.Equal(0, counts.OutboxMessages);
    }

    [Fact]
    public async Task AFailingParticipantSaveSurfacesTheOriginalErrorAndLeavesNoneOfTheThreeWrites()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        // The audit entity id column holds 50 characters, so the staged audit entry fails when the unit of work saves it,
        // after the module row was already written into the transaction it owns.
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization, auditEntityId: new string('x', 60));

        await Assert.ThrowsAsync<DbUpdateException>(() => organization.SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(Counts.None, await CountAsync(staged));
        Assert.Null(scope.ServiceProvider.GetRequiredService<SharedTransaction>().Current);
    }

    [Fact]
    public async Task AConcurrencyFailureWhileTheUnitOfWorkOwnsTheTransactionRollsItBackAndTheNextSaveCommits()
    {
        await using var host = NewHost();
        var email = $"gone-{Guid.NewGuid():N}@brew.example";
        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var organizer = NewOrganizer(email);
        organization.Organizers.Add(organizer);
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var delete = new NpgsqlCommand("""DELETE FROM organization."Organizers" WHERE "Email" = @v""", connection);
            delete.Parameters.AddWithValue("v", email);
            await delete.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        // The row is gone, so this update touches nothing; the staged audit entry makes the unit of work own a transaction.
        organizer.FirstName = "Changed";
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => organization.SaveChangesAsync(TestContext.Current.CancellationToken));

        organization.ChangeTracker.Clear();
        var next = NewOrganizer($"next-{Guid.NewGuid():N}@brew.example");
        organization.Organizers.Add(next);
        await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

        var shared = scope.ServiceProvider.GetRequiredService<SharedTransaction>();
        Assert.Null(shared.Current);
        Assert.Null(shared.OwnedByUnitOfWork);
        await using var verify = new NpgsqlConnection(factory.ConnectionString);
        await verify.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, await ScalarAsync(verify, """SELECT count(*) FROM organization."Organizers" WHERE "Email" = @v""", next.Email));
        Assert.Equal(1, await ScalarAsync(verify, """SELECT count(*) FROM audit."AuditLogs" WHERE "EntityId" = @v""", staged.AuditEntityId));
    }

    [Fact]
    public async Task RollingBackAnExplicitTransactionOnTheModuleContextLeavesNoneOfTheThreeWrites()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization);

        await using (var transaction = await organization.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
            Assert.Equal(Counts.None, await CountAsync(staged)); // uncommitted rows are invisible elsewhere
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(Counts.None, await CountAsync(staged));
    }

    [Fact]
    public async Task CommittingAnExplicitTransactionOnTheModuleContextPublishesAllThreeWritesTogether()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var staged = await StageEverythingAsync(scope.ServiceProvider, organization);

        await using (var transaction = await organization.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
            Assert.Equal(Counts.None, await CountAsync(staged));
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(Counts.All, await CountAsync(staged));
    }

    [Fact]
    public async Task ATransactionBegunOnAnotherContextCommitsTheModuleWritesWithIt()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var staged = new Staged($"worker-{Guid.NewGuid():N}@brew.example", Guid.NewGuid().ToString("N"), Guid.Empty);

        await using (var transaction = await audit.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            // What the inbox runner does: write through a module context inside a transaction begun on another one.
            organization.Organizers.Add(NewOrganizer(staged.OrganizerEmail));
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, (await CountAsync(staged)).Organizers);
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, (await CountAsync(staged)).Organizers);
    }

    [Fact]
    public async Task ARollbackOfATransactionBegunOnAnotherContextDiscardsTheModuleWritesToo()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var staged = new Staged($"worker-{Guid.NewGuid():N}@brew.example", Guid.NewGuid().ToString("N"), Guid.Empty);

        await using (var transaction = await audit.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            organization.Organizers.Add(NewOrganizer(staged.OrganizerEmail));
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, (await CountAsync(staged)).Organizers);
    }

    [Fact]
    public async Task EveryContextInAScopeUsesTheSameNpgsqlConnectionInstanceAndEachScopeHasItsOwn()
    {
        await using var host = NewHost();
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var shared = services.GetRequiredService<NpgsqlConnection>();

        Assert.Same(shared, services.GetRequiredService<CatalogDbContext>().Database.GetDbConnection());
        Assert.Same(shared, services.GetRequiredService<OrganizationDbContext>().Database.GetDbConnection());
        Assert.Same(shared, services.GetRequiredService<JudgingDbContext>().Database.GetDbConnection());
        Assert.Same(shared, services.GetRequiredService<PublicationDbContext>().Database.GetDbConnection());
        Assert.Same(shared, services.GetRequiredService<AuditDbContext>().Database.GetDbConnection());

        await using var other = host.Services.CreateAsyncScope();
        Assert.NotSame(shared, other.ServiceProvider.GetRequiredService<NpgsqlConnection>());
    }

    [Fact]
    public async Task CreatedAtAndUpdatedAtAreStampedOnEveryContextAndUpdatedAtMovesOnChange()
    {
        await using var host = NewHost();
        var email = $"stamp-{Guid.NewGuid():N}@brew.example";
        Guid organizerId;
        Guid tableId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            var judging = scope.ServiceProvider.GetRequiredService<JudgingDbContext>();
            var organizer = NewOrganizer(email);
            var table = new TastingTable(Guid.NewGuid(), $"Stamp {Guid.NewGuid():N}");
            organization.Organizers.Add(organizer);
            judging.TastingTables.Add(table);

            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);
            await judging.SaveChangesAsync(TestContext.Current.CancellationToken);
            organizerId = organizer.Id;
            tableId = table.Id;
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var organization = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            var judging = scope.ServiceProvider.GetRequiredService<JudgingDbContext>();
            var organizer = await organization.Organizers.SingleAsync(o => o.Id == organizerId, TestContext.Current.CancellationToken);
            var table = await judging.TastingTables.SingleAsync(t => t.Id == tableId, TestContext.Current.CancellationToken);

            Assert.NotEqual(default, organizer.CreatedAt);
            Assert.NotEqual(default, table.CreatedAt);
            Assert.True(organizer.UpdatedAt >= organizer.CreatedAt);
            Assert.True(table.UpdatedAt >= table.CreatedAt);

            var organizerCreated = organizer.CreatedAt;
            var organizerUpdated = organizer.UpdatedAt;
            organizer.FirstName = "Changed";
            await organization.SaveChangesAsync(TestContext.Current.CancellationToken);

            Assert.Equal(organizerCreated, organizer.CreatedAt);
            Assert.True(organizer.UpdatedAt > organizerUpdated);
        }
    }
}
