using BirraPoint.Api.IntegrationTests.TestHost;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// The SQL transport needs no credential beyond <c>ConnectionStrings:db</c> (R-108-3): starting the host creates the
/// <c>transport</c> schema and role from that one connection string, and a message then travels through it.
/// </summary>
public sealed class MessagingTransportStartTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string[] CredentialKeys =
        ["Messaging:Transport:Username", "Messaging:Transport:Password", "Messaging:Transport:AdminUsername", "Messaging:Transport:AdminPassword"];

    /// <summary>One message type, only known to this test.</summary>
    internal sealed record TransportProbe(Guid Id);

    [Fact]
    public async Task StartingTheHostCreatesTheTransportSchemaAndRoleFromTheDatabaseConnectionStringAlone()
    {
        Assert.False(await MassTransitDb.SchemaExistsAsync(factory.ConnectionString, "transport"), "The schema must not pre-exist.");
        var seen = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        await using var host = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));

        // The only credential in play is the database connection string of the test host.
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        Assert.All(CredentialKeys, key => Assert.Null(configuration[key]));
        Assert.NotNull(configuration.GetConnectionString("db"));

        Assert.True(await MassTransitDb.SchemaExistsAsync(factory.ConnectionString, "transport"));
        Assert.True(await MessagingDb.ScalarAsync(
            factory.ConnectionString, "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @role)", ("role", "transport")) is true);

        // A receive endpoint connected to the running bus: the message travels through the transport tables.
        var bus = host.Services.GetRequiredService<IBus>();
        var endpoint = bus.ConnectReceiveEndpoint($"transport-start-probe-{Guid.NewGuid():N}", e =>
            e.Handler<TransportProbe>(context =>
            {
                seen.Add(context.Message.Id);
                return Task.CompletedTask;
            }));
        await endpoint.Ready;
        var id = Guid.NewGuid();
        await bus.Publish(new TransportProbe(id), TestContext.Current.CancellationToken);

        await EventualAssert.TrueAsync(() => Task.FromResult(seen.Contains(id)), "probe delivered through the transport");
    }
}
