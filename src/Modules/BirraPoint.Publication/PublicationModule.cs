using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Publication.Dispatch.Jobs;
using BirraPoint.Publication.Dispatch.Shared;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Jobs;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Publication;

/// <summary>The Publication module: the results pipeline (score sheets, ZIP archive, result emails), its status and
/// retry endpoints, and the integration events that start and refresh it.</summary>
public sealed class PublicationModule : IModule
{
    /// <summary>Registers the results pipeline consumers (generate sheets, bundle the archive, send each result email, refresh
    /// after a correction), each publishing the next step through the outbox, and the module's integration event
    /// subscriptions that start and refresh it.</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddBirraPointDbContext<PublicationDbContext>();
        services.AddScoped<ResultsArchiveBuilder>();
        services.AddScoped<DispatchProgressNotifier>();
        services.AddScoped<DispatchStepRecorder>();
        services.AddBirraPointConsumer<StartPipelineOnCompetitionFinalized, StartPipelineOnCompetitionFinalizedDefinition>();
        services.AddBirraPointConsumer<RequestRefreshOnEvaluationCorrected, RequestRefreshOnEvaluationCorrectedDefinition>();
        services.AddBirraPointConsumer<GeneratePdfsConsumer>();
        services.AddBirraPointConsumer<BundleZipConsumer>();
        services.AddBirraPointConsumer<SendResultEmailConsumer>();
        services.AddBirraPointConsumer<RefreshResultsConsumer>();

        // Jobs left in the legacy queue at deployment drain into the consumers above (FR-142).
        services.AddScoped<IJobHandler, GeneratePdfsForwarder>();
        services.AddScoped<IJobHandler, BundleZipForwarder>();
        services.AddScoped<IJobHandler, SendResultEmailForwarder>();
        services.AddScoped<IJobHandler, RefreshResultsForwarder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Dispatch.Setup.MapEndpoints(endpoints);
    }
}
