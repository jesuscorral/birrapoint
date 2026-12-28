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

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// Hosts the real API in-process against its own database on the run's shared PostgreSQL server
/// (<see cref="SharedPostgres"/>; one database per test class, copied from a template with every migration and the
/// BJCP seed applied once) and swaps JWT validation to trust <see cref="TestJwtIssuer"/> instead of a live Keycloak discovery
/// round-trip.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires fixtures used in public test-class constructors (IClassFixture<T>) to be public.")]
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly TestDatabase _database = new(migrated: true);

    /// <summary>Inert unless a test arms it — see its own doc comment. Registered once, on every
    /// <c>JudgingDbContext</c> this factory creates, regardless of which test class file needs it, so no
    /// test ever has to spin up a second host (<c>WithWebHostBuilder</c>) just to get an interceptor
    /// in — a second host would run its own <c>the job worker</c> hosted service against the same
    /// database, which is unnecessary here.</summary>
    internal SubmitEvaluationRaceInterceptor EvaluationRaceInterceptor { get; } = new();

    /// <summary>Connection string of this factory's database, for tests that seed or inspect
    /// rows directly without starting the API host (and thus its the job worker).</summary>
    public string ConnectionString => _database.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
    }


    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        // Stop hosted services (the job worker) and drain the Npgsql pool against a live DB
        // before the database is dropped, not after.
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:db"] = _database.GetConnectionString(),
                // SendInvitationHandler requires this to build the invitation email body;
                // only real AppHost env injection sets it outside this test host.
                ["Frontend:BaseUrl"] = "http://localhost:4200",
                // The host reports started only once the receive endpoints (and their topic bindings) exist, so a
                // publish right after start is not lost.
                ["Messaging:WaitUntilStarted"] = "true",
                // Set here so that the keys of a developer's own settings never reach the tests.
                ["Payments:Provider"] = "Simulated",
                ["Stripe:SecretKey"] = "",
                ["Stripe:WebhookSecret"] = "whsec_simulated",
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

            // The simulated provider, wrapped so that a test can make it fail.
            FaultyPaymentGateway.Wrap(services);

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
