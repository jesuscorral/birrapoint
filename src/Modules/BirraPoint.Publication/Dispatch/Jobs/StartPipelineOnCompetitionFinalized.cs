using BirraPoint.Common.Messaging;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// Starts the results pipeline when a competition is finalized (FR-036, FR-136): creates the pipeline row and publishes
/// <see cref="GeneratePdfs"/> in the consumer's own transaction. A competition that no longer exists, or one that already has a
/// pipeline (the event delivered again under a new id), starts nothing; two such deliveries racing both try to insert and the
/// loser fails on the key and then finds the row on its retry.
/// </summary>
internal sealed class StartPipelineOnCompetitionFinalized(PublicationDbContext dbContext, ICompetitionAccess competitionAccess, IOutboxPublisher background)
    : IConsumer<CompetitionFinalized>
{
    public async Task Consume(ConsumeContext<CompetitionFinalized> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var competitionId = context.Message.CompetitionId;

        if (await competitionAccess.GetAsync(competitionId, context.CancellationToken) is null
            || await dbContext.ResultsPipelines.AnyAsync(p => p.CompetitionId == competitionId, context.CancellationToken))
        {
            return;
        }

        dbContext.ResultsPipelines.Add(ResultsPipeline.Start(competitionId));
        await background.PublishAsync(new GeneratePdfs(competitionId), context.CancellationToken);
        await dbContext.SaveChangesAsync(context.CancellationToken);
    }
}
