using BirraPoint.Organization.Domain;
using BuildingBlocks.Audit;

namespace BirraPoint.Organization.Competitions.Shared;

internal static class PriceAudit
{
    /// <summary>Stages the audit record of a change of price (FR-307); nothing when it stays the same.</summary>
    public static void RecordPriceChange(this IAuditWriter auditWriter, Competition competition, int? previous)
    {
        if (competition.PricePerBeerCents == previous)
        {
            return;
        }

        auditWriter.Record(
            "CompetitionPriceChanged", nameof(Competition), competition.Id.ToString(),
            before: new { PricePerBeerCents = previous }, after: new { competition.PricePerBeerCents });
    }
}
