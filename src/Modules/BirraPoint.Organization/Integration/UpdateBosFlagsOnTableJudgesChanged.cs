using BirraPoint.Contracts.Judging.IntegrationEvents;
using MassTransit;

namespace BirraPoint.Organization.Integration;

/// <summary>Organization's reaction to a changed table judge set (FR-018): the Best of Show flags are recomputed in the
/// consumer's own transaction, together with its inbox row.</summary>
internal sealed class UpdateBosFlagsOnTableJudgesChanged(BosFlagsOnTableJudgesChanged reaction) : IConsumer<TableJudgesChanged>
{
    public Task Consume(ConsumeContext<TableJudgesChanged> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return reaction.ApplyAsync(context.Message, context.CancellationToken);
    }
}
