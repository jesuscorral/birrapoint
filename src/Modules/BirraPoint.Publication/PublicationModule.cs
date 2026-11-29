using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Publication.Features.Dispatch.CommonComponents;
using BirraPoint.Publication.Features.Dispatch.Features.DispatchScoreSheet;
using BirraPoint.Publication.Features.Dispatch.Features.RefreshResults;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Jobs;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Publication;

public static class PublicationModule
{
    /// <summary>Name of Publication's inbox (the schema-qualified table is mapped in the module's context).</summary>
    internal const string Messaging = "Publication";

    /// <summary>Registers the results dispatch pipeline handlers (GeneratePdfs, BundleZip, SendResultEmail),
    /// each enqueuing the next on success, the results refresh after a correction, and the module's
    /// integration event subscriptions.</summary>
    public static IServiceCollection AddPublicationModule(this IServiceCollection services)
    {
        services.AddBirraPointDbContext<PublicationDbContext>();
        services.AddScoped<ResultsArchiveBuilder>();
        services.AddScoped<IJobHandler, GeneratePdfsHandler>();
        services.AddScoped<IJobHandler, BundleZipHandler>();
        services.AddScoped<IJobHandler, SendResultEmailHandler>();
        services.AddScoped<IJobHandler, RefreshResultsHandler>();

        services.ConfigureMessaging(messaging => messaging
            .Inbox<PublicationDbContext>(Messaging)
            .Subscribe<CompetitionFinalized, StageGeneratePdfsOnCompetitionFinalized>(Messaging)
            .Subscribe<EvaluationCorrected, StageRefreshOnEvaluationCorrected>(Messaging));
        return services;
    }
}
