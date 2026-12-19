using BirraPoint.Common.Domain;

namespace BirraPoint.Judging.Domain;

/// <summary>
/// At most one open alert per (TastingTableId, BeerEntryId) — partial unique index.
/// Involved judges are derived at read time (> 7 points apart, FR-031).
/// </summary>
internal class DiscrepancyAlert : Entity
{
    /// <summary>Totals more than this many points apart, for the same sample, are a discrepancy
    /// (FR-031). Exactly 7 apart is still consensus.</summary>
    public const int Threshold = 7;

    // For EF Core only.
    private DiscrepancyAlert()
    {
    }

    public Guid TastingTableId { get; private set; }

    public Guid BeerEntryId { get; private set; }

    public DiscrepancyStatus Status { get; private set; } = DiscrepancyStatus.Open;

    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>A new open alert for one sample of a table.</summary>
    public static DiscrepancyAlert Open(Guid tastingTableId, Guid beerEntryId) =>
        new() { TastingTableId = tastingTableId, BeerEntryId = beerEntryId };

    /// <summary>A new open alert for one sample of a table, with the judges it involves (FR-031).</summary>
    public static DiscrepancyAlert Open(Guid tastingTableId, Guid beerEntryId, IReadOnlyCollection<Guid> involvedJudgeIds)
    {
        ArgumentNullException.ThrowIfNull(involvedJudgeIds);
        var alert = Open(tastingTableId, beerEntryId);
        alert.Raise(new DiscrepancyRaised(alert.Id, tastingTableId, beerEntryId, [.. involvedJudgeIds]));
        return alert;
    }

    /// <summary>The alert stays open after a new total: the judges it involves are announced again (FR-031).</summary>
    public void Reassess(IReadOnlyCollection<Guid> involvedJudgeIds)
    {
        ArgumentNullException.ThrowIfNull(involvedJudgeIds);
        Raise(new DiscrepancyRaised(Id, TastingTableId, BeerEntryId, [.. involvedJudgeIds]));
    }

    /// <summary>Closes the alert once no judge is involved any more (FR-031).</summary>
    public void Resolve(DateTimeOffset resolvedAt)
    {
        Status = DiscrepancyStatus.Resolved;
        ResolvedAt = resolvedAt;
        Raise(new DiscrepancyResolved(Id, TastingTableId, BeerEntryId));
    }

    /// <summary>
    /// A judge is involved iff their total differs by more than <see cref="Threshold"/> from at
    /// least one other judge's total for the same sample — not every judge is necessarily
    /// involved just because the group's overall spread is large (spec edge case, ≥3 judges).
    /// </summary>
    public static IReadOnlySet<Guid> ComputeInvolvedJudgeIds(IReadOnlyDictionary<Guid, int> totalsByJudge)
    {
        ArgumentNullException.ThrowIfNull(totalsByJudge);

        var involved = new HashSet<Guid>();
        var entries = totalsByJudge.ToList();

        for (var i = 0; i < entries.Count; i++)
        {
            for (var j = i + 1; j < entries.Count; j++)
            {
                if (Math.Abs(entries[i].Value - entries[j].Value) > Threshold)
                {
                    involved.Add(entries[i].Key);
                    involved.Add(entries[j].Key);
                }
            }
        }

        return involved;
    }
}
