using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Judging;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Integration;
using BirraPoint.Judging.Monitoring.Shared;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Judging.TastingOrder.Shared;
using BuildingBlocks.ProblemDetails;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Judging;

/// <summary>The Judging module: tasting tables, the judge workspace (blind samples, fixed order), evaluations with
/// discrepancy consensus, table closing and the organizer monitoring dashboard, plus the module's public contract
/// implementations and integration events.</summary>
public sealed class JudgingModule : IModule
{
    /// <summary>Registers the module's public contract implementations (scoped: they use the module's scoped context)
    /// and its integration events: what it publishes and what it subscribes to.</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddProblemDetailsMapping(map => map.Map<JudgingException>(JudgingException.ToProblem));
        services.AddBirraPointDbContext<JudgingDbContext>();
        services.AddScoped<ICompetitionFinalizationGuard, CompetitionFinalizationGuard>();
        services.AddScoped<IEntryTableAssignments, EntryTableAssignments>();
        services.AddScoped<IStoredEvaluations, StoredEvaluations>();
        services.AddScoped<IJudgeSeats, JudgeSeats>();
        services.AddScoped<ISeatRelease, SeatRelease>();
        services.AddScoped<ITableMembership, TableMembership>();

        services.AddScoped<JudgeTableAccess>();
        services.AddScoped<JudgeSampleProjector>();
        services.AddScoped<TableProjector>();
        services.AddScoped<DiscrepancyViewBuilder>();
        services.AddScoped<TableCloseFactsLoader>();
        services.AddScoped<TableSamplesReader>();
        services.AddScoped<TableProgressReader>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Tables.Setup.MapEndpoints(endpoints);
        TastingOrder.Setup.MapEndpoints(endpoints);
        Evaluations.Setup.MapEndpoints(endpoints);
        Monitoring.Setup.MapEndpoints(endpoints);
    }
}
