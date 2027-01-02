using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL 16 (constitution stack; production runs PostgreSQL 16 on Neon, FR-047/R-18).
var postgres = builder.AddPostgres("postgres")
    .WithImageTag("16")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);
var db = postgres.AddDatabase("db", "birrapoint");

// "Reset database": drops and recreates ONLY the birrapoint database, then restarts the API so startup
// migrates the baseline (FR-071). The keycloak database on the same server is never named, so every
// Keycloak account survives. WITH (FORCE) closes the API's open connections, so a reset while the stack
// runs cannot leave a half-dropped database. Runs against the server's maintenance database.
db.WithCommand(
    name: "reset-database",
    displayName: "Reset database",
    executeCommand: async context =>
    {
        var connectionString = await postgres.Resource.GetConnectionStringAsync(context.CancellationToken)
            ?? throw new InvalidOperationException("The postgres connection string is not available yet.");
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(context.CancellationToken);
            await using var drop = new NpgsqlCommand("DROP DATABASE IF EXISTS \"birrapoint\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync(context.CancellationToken);
            await using var create = new NpgsqlCommand("CREATE DATABASE \"birrapoint\"", connection);
            await create.ExecuteNonQueryAsync(context.CancellationToken);
        }

        var commands = context.Services.GetRequiredService<ResourceCommandService>();
        var restart = await commands.ExecuteCommandAsync("api", KnownResourceCommands.RestartCommand, context.CancellationToken);
        return restart.Success
            ? CommandResults.Success()
            : CommandResults.Failure($"Database recreated, but restarting the API failed: {restart.Message}");
    },
    commandOptions: new CommandOptions
    {
        IconName = "DatabaseArrowDown",
        IsHighlighted = false,
        ConfirmationMessage = "Drops and recreates the birrapoint database (Keycloak accounts are kept). Continue?",
    });
// Keycloak's own store (below) — a second logical database on the same Postgres server/volume.
// This is where every registered organizer/judge account and its password credential lives, so it
// survives `dotnet run` restarts and container recreation; only destroying the Postgres volume or
// this database loses them (ADR-0013).
//
// Realm import runs with IGNORE_EXISTING (see the Keycloak resource below), so once the realm is
// seeded, later edits to birrapoint-realm.json are NEVER applied to it — realm-level settings
// (SMTP, themes, flows) drift silently between the file and the running realm. Apply those through
// the admin console/Admin REST API on the running realm, or re-seed from scratch.
//
// !! Re-seeding means `docker exec <postgres container> psql -U postgres -c 'DROP DATABASE
// keycloak'` before the next `dotnet run`, and that DELETES EVERY USER created since the seed —
// their app data (Organizers, Competitions…) stays in the `birrapoint` database but is orphaned,
// because it is keyed by Keycloak user id and a re-registered account gets a new one. Export the
// realm first (`docker exec <keycloak container> /opt/keycloak/bin/kc.sh export --dir /tmp/export
// --realm birrapoint --users realm_file`, then `docker cp` it out) whenever those accounts matter.
// To restore access to an existing account, do NOT re-seed: use the login page's
// "¿Olvidaste tu contraseña?" (realm resetPasswordAllowed, mail lands in Mailpit) or reset the
// password from the admin console — both keep the user id, and with it all of that user's data.
var keycloakDb = postgres.AddDatabase("keycloakdb", "keycloak");

// Keycloak 26 (constitution: 25+) with the birrapoint realm auto-imported.
// production injects real secrets at deploy time (FR-046).
// Realm import uses the IGNORE_EXISTING strategy, so it only seeds the realm once. Backed by
// Postgres (keycloakDb above), not dev-mode's default embedded H2 — H2's single-file store isn't
// crash-safe and was found silently corrupting itself on an ungraceful stop, breaking stored
// user credentials while the app's own Postgres data stayed intact; see ADR-0013 for the full
// incident and why a host bind mount was tried first for H2 (kept only as history there, since
// H2 is gone).
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.2")
    .WithArgs("start-dev", "--import-realm")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
    .WithEnvironment("KC_DB", "postgres")
    .WithEnvironment("KC_DB_URL", keycloakDb.Resource.JdbcConnectionString)
    .WithEnvironment("KC_DB_USERNAME", postgres.Resource.UserNameReference)
    .WithEnvironment("KC_DB_PASSWORD", postgres.Resource.PasswordParameter)
    .WithBindMount("../../../infra/keycloak", "/opt/keycloak/data/import", isReadOnly: true)
    .WithBindMount("../../../infra/keycloak/themes/birrapoint", "/opt/keycloak/themes/birrapoint", isReadOnly: true)
    .WithLifetime(ContainerLifetime.Persistent)
    .WithHttpEndpoint(port: 8081, targetPort: 8080, name: "http")
    .WithExternalHttpEndpoints()
    .WaitFor(keycloakDb);
var keycloakHttp = keycloak.GetEndpoint("http");

// Mailpit SMTP sink (every email lands here locally; UI/REST API on the http endpoint,
// pinned to :8025 like Keycloak's :8081 above — quickstart.md documents it and the E2E needs
// a deterministic address to reach Mailpit's REST API).
var mailpit = builder.AddMailPit("mailpit", httpPort: 8025);
var smtp = mailpit.GetEndpoint("smtp");

// Keycloak's own "Forgot Password" flow (resetPasswordAllowed in the realm) sends its email
// directly from the Keycloak server — it needs the realm's smtpServer block below wired to
// Mailpit too, separately from the api project's Smtp__Host/Port above (app-side emails).
keycloak
    .WithEnvironment("SMTP_HOST", ReferenceExpression.Create($"{smtp.Property(EndpointProperty.Host)}"))
    .WithEnvironment("SMTP_PORT", ReferenceExpression.Create($"{smtp.Property(EndpointProperty.Port)}"))
    .WaitFor(mailpit);

// Backend API: EF migrations + BJCP seed run on startup in Development.
var api = builder.AddDotnetProject("api", "../../BirraPoint.Host/BirraPoint.Host.csproj")
    .WithReference(db)
    .WaitFor(db)
    .WithEnvironment("Keycloak__Authority",
        ReferenceExpression.Create($"{keycloakHttp.Property(EndpointProperty.Url)}/realms/birrapoint"))
    .WithEnvironment("Keycloak__ApiAudience", "birrapoint-api")
    .WithEnvironment("Keycloak__AdminClientId", "birrapoint-api-admin")
    .WithEnvironment("Keycloak__AdminClientSecret", "dev-only-secret-change-me")
    .WithEnvironment("Smtp__Host", ReferenceExpression.Create($"{smtp.Property(EndpointProperty.Host)}"))
    .WithEnvironment("Smtp__Port", ReferenceExpression.Create($"{smtp.Property(EndpointProperty.Port)}"))
    // Fixed dev port (matches the SPA's :4200 below and its Keycloak redirect URIs) — used to
    // build the links in emails.
    .WithEnvironment("Frontend__BaseUrl", "http://localhost:4200")
    .WithExternalHttpEndpoints();

// RabbitMQ carries the messages between modules and the background work (FR-401, ADR-0059); its console opens from the
// dashboard. Messaging__Transport__Type=Postgres starts the stack without it, on the PostgreSQL transport. The volume and the
// lifetime are those of Postgres: a message that waits for its time survives a restart of the stack.
if (!string.Equals(builder.Configuration["Messaging:Transport:Type"], "Postgres", StringComparison.OrdinalIgnoreCase))
{
    var rabbitMq = builder.AddRabbitMQ("rabbitmq")
        .WithManagementPlugin()
        .WithDataVolume()
        .WithLifetime(ContainerLifetime.Persistent);
    api.WithReference(rabbitMq)
        .WaitFor(rabbitMq)
        .WithEnvironment("Messaging__Transport__Type", "RabbitMq");
}

// Payments are off unless these user secrets are set (FR-212). The parameters are declared only then: a declared
// parameter without a value holds the API back and asks for it on the dashboard.
foreach (var (parameter, variable) in new[] { ("stripe-secret-key", "Stripe__SecretKey"), ("stripe-webhook-secret", "Stripe__WebhookSecret") })
{
    if (!string.IsNullOrWhiteSpace(builder.Configuration[$"Parameters:{parameter}"]))
    {
        api.WithEnvironment(variable, builder.AddParameter(parameter, secret: true));
    }
}

// The E2E run selects the simulated provider this way; without it the API decides by its keys.
if (builder.Configuration["Payments:Provider"] is { Length: > 0 } paymentsProvider)
{
    api.WithEnvironment("Payments__Provider", paymentsProvider);
}

// Angular PWA via ng serve (fixed :4200, matching the SPA client redirect URIs). AddNodeApp's
// 3rd arg is a *script path* run as `node <path>` — AddJavaScriptApp's is an npm script name
// ("npm run start"), the actual AddNpmApp-equivalent semantics this resource needs.
var frontend = builder.AddJavaScriptApp("frontend", "../../Birrapoint.Web", "start")
    .WithHttpEndpoint(port: 4200, isProxied: false)
    .WithExternalHttpEndpoints()
    .WaitFor(api);

// FR-163: in CI the pipeline already ran `npm ci --ignore-scripts`; a second install would cost
// time and run dependency install scripts, so skip Aspire's automatic installer resource.
if (string.Equals(builder.Configuration["CI"], "true", StringComparison.OrdinalIgnoreCase))
{
    frontend.WithNpm(install: false);
}

await builder.Build().RunAsync();
