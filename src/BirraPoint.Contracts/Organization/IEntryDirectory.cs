namespace BirraPoint.Contracts.Organization;

/// <summary>Anonymous read surface over competition entries for tasting tables (BR-01/FR-019).</summary>
public interface IEntryDirectory
{
    /// <summary>Sample data keyed by entry id; unknown ids are absent.</summary>
    Task<IReadOnlyDictionary<Guid, EntrySampleInfo>> GetSamplesAsync(
        IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default);

    /// <summary>The subset of <paramref name="entryIds"/> that are entries of <paramref name="competitionId"/>. A withdrawn
    /// entry is not one (FR-272).</summary>
    Task<IReadOnlySet<Guid>> GetCompetitionEntryIdsAsync(
        Guid competitionId, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default);

    /// <summary>Like <see cref="GetCompetitionEntryIdsAsync"/>, and locks those entries in the caller's transaction, ordered
    /// by id, so they stay entries until it ends (FR-273).</summary>
    Task<IReadOnlySet<Guid>> LockCompetitionEntriesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default);
}
