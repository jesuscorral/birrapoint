using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Identity;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Judges.Jobs;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using BuildingBlocks.ProblemDetails;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Organization;

/// <summary>The Organization module: the competitions wizard and lifecycle, beer-entry and judge-roster import, judge
/// registration and invitations, plus the module's public contract implementations and integration events.</summary>
public sealed class OrganizationModule : IModule
{
    /// <summary>Name of Organization's legacy outbox and inbox (drained until it is removed) (the schema-qualified tables are mapped in the module's context).</summary>
    internal const string Messaging = "Organization";

    /// <summary>Registers the module's public contract implementations (scoped: they use the module's scoped context).</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddProblemDetailsMapping(map => map.Map<OrganizationException>(OrganizationException.ToProblem));
        services.AddBirraPointDbContext<OrganizationDbContext>();
        services.AddScoped<IJudgeResolver, JudgeResolver>();
        services.AddScoped<IOrganizerResolver, OrganizerResolver>();
        services.AddScoped<IConflictOfInterestChecker, ConflictOfInterestChecker>();
        services.AddScoped<IJudgeDirectory, JudgeDirectory>();
        services.AddScoped<ICompetitionAccess, CompetitionAccess>();
        services.AddScoped<IEntryDirectory, EntryDirectory>();
        services.AddScoped<IResultRecipients, ResultRecipients>();
        services.AddScoped<BosFlagRecalculator>();
        services.AddScoped<BosFlagsOnTableJudgesChanged>();
        services.AddBirraPointConsumer<UpdateBosFlagsOnTableJudgesChanged>();

        // SendInvitation is enqueued only by the explicit "Notify judges" action; account provisioning
        // is enqueued eagerly by RegisterJudges and ConsolidateJudgeImport (R-20/US14).
        services.AddScoped<IJobHandler, SendInvitationHandler>();
        services.AddScoped<IJobHandler, ProvisionJudgeAccountHandler>();

        services.ConfigureMessaging(messaging => messaging
            .Outbox<OrganizationDbContext>(Messaging)
            .Inbox<OrganizationDbContext>(Messaging)
            .Publishes<CompetitionFinalized>(Messaging)
            .Publishes<JudgeEmailChanged>(Messaging)
            .Subscribe<TableJudgesChanged, LegacyUpdateBosFlagsOnTableJudgesChanged>(Messaging));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Competitions.Setup.MapEndpoints(endpoints);
        Import.Setup.MapEndpoints(endpoints);
        Judges.Setup.MapEndpoints(endpoints);
    }
}
