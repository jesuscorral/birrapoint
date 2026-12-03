using System.Text.Json.Serialization;
using BirraPoint.Catalog;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Persistence.Audit;
using BirraPoint.Common.Persistence.Jobs;
using BirraPoint.Common.Realtime;
using BirraPoint.Common.Security;
using BirraPoint.Host.Common.Persistence;
using BirraPoint.Host.Composition;
using BirraPoint.Host.Extensions;
using BirraPoint.Host.Realtime;
using BirraPoint.Judging;
using BirraPoint.Organization;
using BirraPoint.Publication;
using BirraPoint.ServiceDefaults;
using BuildingBlocks.Audit;
using BuildingBlocks.DaprSecrets;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Jobs;
using BuildingBlocks.Keycloak.Admin;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation.MediatR;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OpenApi;

// Community license — required before the first document generation or QuestPDF throws.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// Every module is its own project; registration and route order follow this list (migration order is StartupMigrations.ContextsInOrder, FR-097).
IModule[] modules = [new CatalogModule(), new OrganizationModule(), new JudgingModule(), new PublicationModule()];

// Secrets from Key Vault / Secrets Manager through the Dapr secret store when Dapr:SecretStore is
// Locally: plain settings.
builder.Configuration.AddDaprSecrets(BirraPointSecrets.Configure);

// OpenTelemetry, health checks, service discovery, resilience (FR-048).
builder.AddServiceDefaults();

// PostgreSQL via the "db" connection string the AppHost injects (quickstart env contract). One data context per
// module (registered by each module) plus the Jobs and Audit contexts below share one connection and one unit of
// work per scope (ADR-0043). The messaging interceptors wake the integration-event dispatcher right after a commit that
// staged events.
builder.Services.AddBirraPointPersistence();
builder.Services.AddBirraPointDbContext<JobsDbContext>();
builder.Services.AddBirraPointDbContext<AuditDbContext>();

// Readiness: /health runs this, /alive does not (Neon scale-to-zero, ADR-0025).
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("db", tags: ["ready"]);

// JWT bearer against Keycloak, deny-by-default fallback policy, ORGANIZER/JUDGE role policies,
// audience validation pinned to Keycloak:ApiAudience via the birrapoint-spa audience mapper (ADR-0009).
builder.Services.AddKeycloakAuthentication(builder.Configuration, builder.Environment.IsDevelopment());

// Per-organizer throttle on POST .../judges/notify (FR-065).
builder.Services.ConfigureRateLimiting();

// ProblemDetails + exception-handler chain for the 15 urn:birrapoint:* error types.
builder.Services.AddProblemDetailsErrorHandling();

// OpenAPI document, served at /openapi/v1.json in Development (arrives with the first
// business endpoint).
builder.Services.AddOpenApi(options => options.CreateSchemaReferenceId = type =>
{
    var id = OpenApiOptions.CreateDefaultSchemaReferenceId(type);
    return id is not null && modules.Any(module => module.GetType().Assembly == type.Type.Assembly)
        ? OpenApiSchemaIds.FromNamespace(type.Type)
        : id;
});

// Enum fields in HTTP JSON responses serialize as their name, matching the SignalR wire format
// configured below (ADR-0007).
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// MediatR + FluentValidation ValidationBehavior pipeline.
builder.Services.AddMediatRWithValidation(typeof(Program).Assembly, typeof(CatalogModule).Assembly, typeof(OrganizationModule).Assembly, typeof(JudgingModule).Assembly, typeof(PublicationModule).Assembly);

// Immutable audit trail writer (BuildingBlocks.Audit, ADR-0035); the actor is the Keycloak subject.
builder.Services.AddAudit<AuditDbContext, CurrentUserAuditActor>();

// Invitation/result email delivery (R-10, BuildingBlocks.EmailSender, ADR-0035): MailKit against
// Smtp:Host/Smtp:Port (Mailpit locally); Smtp:From defaults to BirraPoint's no-reply sender unless configured.
builder.Services.AddEmailSender(
    builder.Configuration.GetSection(SmtpOptions.DefaultSectionName),
    smtp => smtp.From = "BirraPoint <no-reply@birrapoint.local>");

// CompetitionHub + emit-after-commit event dispatcher. Enum payload fields (e.g.
// DispatchProgress's `status`) serialize as their name, not the default int, matching the
// string-enum convention already used for the domain in the database (ADR-0004) and the wire
// examples in contracts/rest-api.md.
builder.Services.AddSignalR()
    .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IEventPublisher, EventPublisher>();

// Job queue + hosted worker (R-06, BuildingBlocks.Jobs, ADR-0037): enqueues and retries wake the worker
// immediately; its periodic safety-net poll (Dispatch:SafetyNetPollInterval) covers any missed signal.
// DispatchProgressObserver relays each persisted state change to the organizers' SignalR group.
builder.Services.AddJobs<JobsDbContext>(builder.Configuration.GetSection("Dispatch"));
builder.Services.AddScoped<IJobObserver, DispatchProgressObserver>();

// Integration events between modules (BuildingBlocks.Messaging, transactional outbox/inbox): each module
// declares its own publishes/subscriptions with ConfigureMessaging next to its other registrations.
builder.Services.AddMessaging(builder.Configuration.GetSection("Messaging"), _ => { });

// Judge provisioning (R-10): Keycloak Admin REST API via a typed HttpClient (client-credentials
// grant against Keycloak:AdminClientId/AdminClientSecret).
builder.Services.AddKeycloakAdmin(builder.Configuration.GetSection("Keycloak"), BirraPointKeycloak.ConfigureAdmin);

// Module registrations: contract implementations plus the module's DispatchJob handlers
// (auto-discovered by DispatchWorker): Organization (SendInvitation, judge account provisioning,
// R-20/US14); Publication (results pipeline GeneratePdfs -> BundleZip -> SendResultEmail,
// FR-036/FR-040/FR-041) registers from the module list above.
foreach (var module in modules)
{
    module.AddServices(builder.Services, builder.Configuration);
}

// The one MassTransit bus (ADR-0045): shared outbox/inbox context, SQL transport, retry, final-fault log. After the
// module list so the consumers the modules declared are registered with it. The legacy dispatcher above stays only to
// drain rows still in the old outboxes.
builder.Services.AddBirraPointMessaging(builder.Configuration);

// The Angular dev server runs on a different origin (:4200) than the API (:5121/:7075) — the
// browser needs this to call REST/hub endpoints directly. Development only; production
// topology (same-origin behind ACA ingress or otherwise) is a Phase 16 decision. No
// AllowCredentials: auth is bearer-token (header or SignalR's ?access_token=), never cookies.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options =>
        options.AddDefaultPolicy(policy => policy
            .WithOrigins("http://localhost:4200")
            .AllowAnyHeader()
            .AllowAnyMethod()));
}

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
    options.Preload = true;
});

var app = builder.Build();

// Production topology: the API runs behind an nginx reverse proxy inside the ACA
// environment (internal-only ingress; TLS terminates at ACA ingress, nginx talks to the API over
// plain HTTP forwarding X-Forwarded-For/Proto/Host). Runs first, before any other middleware that
// reads Request.Scheme/Host. KnownNetworks/KnownProxies are cleared because ACA's internal network
// ranges aren't a stable, publishable value — acceptable here because the API itself has
// internal-only ingress, so only same-environment traffic (i.e. the nginx sidecar app) can reach
// it in the first place. No UseHttpsRedirection: that would redirect nginx's internal plain-HTTP
// calls; ACA ingress is what terminates and enforces HTTPS for external clients.
if (!app.Environment.IsDevelopment())
{
    var forwardedHeadersOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
    };
    forwardedHeadersOptions.KnownIPNetworks.Clear();
    forwardedHeadersOptions.KnownProxies.Clear();
    app.UseForwardedHeaders(forwardedHeadersOptions);

    app.UseHsts();
}

// Must run first so it wraps every downstream middleware/endpoint.
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseCors();
}

app.UseAuthentication();
app.UseAuthorization();

// Enforces the NotifyJudges rate limit (FR-065); all other endpoints are unthrottled.
app.UseRateLimiter();

// /health and /alive endpoints (Development only by default).
app.MapDefaultEndpoints();

// OpenAPI document, gated to Development like the health endpoints above, plus the
// Swagger UI on top of it at /swagger (Swashbuckle UI middleware only — document generation
// stays with the built-in Microsoft.AspNetCore.OpenApi). AllowAnonymous: the fallback policy
// (AuthenticationExtensions.cs) requires an authenticated user on every mapped endpoint by
// default, which would otherwise 401 the doc fetch and break the Swagger UI page.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapSwaggerUI("swagger", options => options.SwaggerEndpoint("/openapi/v1.json", "BirraPoint API v1")).AllowAnonymous();
}

// CompetitionHub: server → client notifications only.
app.MapHub<CompetitionHub>("/hubs/competition");

// Module endpoints: Catalog (read-only BJCP 2021 styles catalog), Organization (competitions wizard, imports, judges),
// Judging (tasting tables, judge workspace, evaluations, monitoring) and Publication (archive download, email status, retry).
foreach (var module in modules)
{
    module.MapEndpoints(app);
}

// EF migrations apply on startup in Development; outside Development, only when
// Database:MigrateOnStartup=true (Terraform sets this on the single long-running API
// replica, so every start of that replica migrates over Neon before serving traffic). Each of the six contexts
// migrates in turn (Jobs, Audit, Catalog, Organization, Judging, Publication); the BJCP seed ships in Catalog's
// baseline. Migrates over the non-pooled ConnectionStrings:dbDirect when configured (Neon's pooled
// ConnectionStrings:db breaks EF's session-scoped migration advisory lock under pgbouncer transaction pooling).
if (StartupMigrations.ShouldMigrate(app.Environment.IsDevelopment(), app.Configuration))
{
    await StartupMigrations.MigrateAllAsync(app.Services, app.Configuration);
}

await app.RunAsync();
