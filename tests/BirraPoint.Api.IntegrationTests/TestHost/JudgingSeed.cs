using BirraPoint.Judging.Domain;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// Builds Judging aggregates for test seeding through their own methods: an evaluation is a submitted sheet, a closed table
/// went through <c>Close</c> (FR-104, FR-105: state only changes through the aggregate's methods).
/// </summary>
internal static class JudgingSeed
{
    public const string LongComment = "This comment is long enough to satisfy the minimum length rule.";

    /// <summary>A submitted, confirmed sheet by <paramref name="judgeId"/> for <paramref name="beerEntryId"/> at the table
    /// (reopened when <paramref name="status"/> is <see cref="EvaluationStatus.PendingConsensus"/>).</summary>
    public static Evaluation Evaluation(
        Guid tableId, Guid judgeId, Guid beerEntryId,
        int aroma = 10, int appearance = 2, int flavor = 15, int mouthfeel = 4, int overall = 8,
        string? descriptorsJson = null, string? feedback = null, EvaluationStatus status = EvaluationStatus.Confirmed,
        string comment = LongComment)
    {
        var evaluation = new Evaluation(tableId, judgeId, beerEntryId);
        evaluation.Submit(
            new EvaluationScores(aroma, appearance, flavor, mouthfeel, overall),
            new EvaluationComments(comment, comment, comment, comment, comment),
            descriptorsJson,
            feedback,
            [beerEntryId],
            [],
            DateTimeOffset.UtcNow);

        if (status == EvaluationStatus.PendingConsensus)
        {
            evaluation.Reopen();
        }

        // Seeds stand for data that already exists, not for actions: the events the methods raised must not run their side effects.
        evaluation.ClearDomainEvents();
        return evaluation;
    }

    /// <summary>Closes the table as a table with nothing outstanding would (no judges, samples or open discrepancies to wait for).</summary>
    public static void Close(TastingTable table)
    {
        table.Close(new TableCloseFacts([], [], [], [], new Dictionary<Guid, string>()), DateTimeOffset.UtcNow);
        table.ClearDomainEvents();
    }

    /// <summary>Fixes the tasting order as POST .../order would, without the HTTP round trip; the table's samples must be loaded.</summary>
    public static void FixOrder(TastingTable table, Guid judgeId, IReadOnlyList<Guid> orderedEntryIds)
    {
        table.FixOrder(judgeId, orderedEntryIds, BirraPoint.Contracts.Organization.CompetitionState.Active, null, DateTimeOffset.UtcNow);
        table.ClearDomainEvents();
    }
}
