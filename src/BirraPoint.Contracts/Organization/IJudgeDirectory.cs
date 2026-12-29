namespace BirraPoint.Contracts.Organization;

/// <summary>Read surface over competition judges for other modules: the signed-in judge's identities,
/// display data and competition membership.</summary>
public interface IJudgeDirectory
{
    /// <summary>Every judge record of the signed-in user across competitions, matched by account
    /// only (FR-328); empty when the caller is not a judge anywhere.</summary>
    Task<IReadOnlyList<JudgeSummary>> GetSignedInJudgesAsync(CancellationToken cancellationToken = default);

    /// <summary>Display names keyed by judge id; unknown ids are absent.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default);

    /// <summary>Summaries of the given judges ordered by display name with the database collation (accented
    /// Spanish names sort correctly); unknown ids are absent.</summary>
    Task<IReadOnlyList<JudgeSummary>> GetSummariesAsync(
        IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default);

    /// <summary>The subset of <paramref name="judgeIds"/> that are judges of <paramref name="competitionId"/>.</summary>
    Task<IReadOnlySet<Guid>> GetCompetitionJudgeIdsAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default);

    /// <summary>Ids of the judge records (one per competition) of the account <paramref name="keycloakUserId"/>.</summary>
    Task<IReadOnlyList<Guid>> FindJudgeIdsAsync(
        string keycloakUserId, CancellationToken cancellationToken = default);

    /// <summary>The subset of <paramref name="judgeIds"/> still judging <paramref name="competitionId"/>, locking those
    /// rows against removal until the caller's open transaction ends. A judge being rejected is waited for.</summary>
    Task<IReadOnlySet<Guid>> LockCompetitionJudgesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default);
}
