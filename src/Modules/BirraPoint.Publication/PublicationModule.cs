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
    /// <summary>Registers the results dispatch pipeline handlers (GeneratePdfs, BundleZip, SendResultEmail),
    /// each enqueuing the next on success, the results refresh after a correction, and the module's
    /// integration event subscriptions.</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddBirraPointDbContext<PublicationDbContext>();
        services.AddScoped<ResultsArchiveBuilder>();
        services.AddScoped<IJobHandler, GeneratePdfsHandler>();
        services.AddScoped<IJobHandler, BundleZipHandler>();
        services.AddScoped<IJobHandler, SendResultEmailHandler>();
        services.AddScoped<IJobHandler, RefreshResultsHandler>();
        services.AddScoped<ResultsPipelineStaging>();
        services.AddBirraPointConsumer<StageGeneratePdfsOnCompetitionFinalized>();
        services.AddBirraPointConsumer<StageRefreshOnEvaluationCorrected>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Dispatch.Setup.MapEndpoints(endpoints);
    }
}
