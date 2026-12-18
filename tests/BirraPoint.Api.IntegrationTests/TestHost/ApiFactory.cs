using BirraPoint.Api.IntegrationTests.Modules.Judging.Evaluations.Features.SubmitEvaluation;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Keycloak.Admin;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// Hosts the real API in-process against a dedicated PostgreSQL Testcontainer (one per
/// test class, mirrors Persistence/PostgresFixture — InitialCreate + BJCP seed applied once) and
/// swaps JWT validation to trust <see cref="TestJwtIssuer"/> instead of a live Keycloak discovery
/// round-trip.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    /// <summary>Inert unless a test arms it — see its own doc comment. Registered once, on every
    /// <c>JudgingDbContext</c> this factory creates, regardless of which test class file needs it, so no
    /// test ever has to spin up a second host (<c>WithWebHostBuilder</c>) just to get an interceptor
    /// in — a second host would run its own <c>the job worker</c> hosted service against the same
    /// database, which is unnecessary here.</summary>
    internal SubmitEvaluationRaceInterceptor EvaluationRaceInterceptor { get; } = new();

    /// <summary>Connection string of this factory's Testcontainer, for tests that seed or inspect
    /// rows directly without starting the API host (and thus its the job worker).</summary>
    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await TestDb.MigrateAsync(_container.GetConnectionString());
    }


    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        // Stop hosted services (the job worker) and drain the Npgsql pool against a live DB
        // before the container goes away, not after.
        await base.DisposeAsync();
        await _container.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:db"] = _container.GetConnectionString(),
                // SendInvitationHandler requires this to build the invitation email body;
                // only real AppHost env injection sets it outside this test host.
                ["Frontend:BaseUrl"] = "http://localhost:4200",
                // Integration events: short lease, poll and backoff so a retry or a recovered lease shows up
                // within a test; the commit wake-up still delivers first-time events at once.
                ["Messaging:LeaseDuration"] = "00:00:30",
                ["Messaging:SafetyNetPollInterval"] = "00:00:05",
                ["Messaging:MaxBackoff"] = "00:00:02",
                // The host reports started only once the receive endpoints (and their topic bindings) exist, so a
                // publish right after start is not lost.
                ["Messaging:WaitUntilStarted"] = "true",
            });
        });

        builder.ConfigureServices(services =>
        {
            // Trust TestJwtIssuer's tokens statically instead of hitting a real Keycloak
            // discovery endpoint — Authority stays unset, so no metadata network call.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.TokenValidationParameters = TestJwtIssuer.ValidationParameters;
            });

            // Judge provisioning/invitation delivery has no real Keycloak Admin
            // API or SMTP server in the test environment — swap in in-memory fakes. RemoveAll is
            // needed because IKeycloakAdminClient is registered via AddHttpClient<,> (a typed
            // client, not a plain AddScoped) in Program.cs.
            services.RemoveAll<IKeycloakAdminClient>();
            services.AddSingleton<IKeycloakAdminClient, FakeKeycloakAdminClient>();

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender, FakeEmailSender>();

            // Layer EvaluationRaceInterceptor onto Program.cs's own AddDbContext<JudgingDbContext> options
            // instead of replacing them: EF Core's DbContextOptions configuration actions accumulate
            // (they don't overwrite each other), so ConfigureDbContext runs after Program.cs's
            // UseNpgsql(builder.Configuration.GetConnectionString("db")) and simply adds the
            // interceptor on top — no need to re-supply the connection string here at all, since the
            // "ConnectionStrings:db" entry configured above already reaches Program.cs's own call.
            services.ConfigureDbContext<JudgingDbContext>(options => options.AddInterceptors(EvaluationRaceInterceptor));
        });
    }
}
