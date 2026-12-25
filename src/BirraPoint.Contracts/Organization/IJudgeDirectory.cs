namespace BirraPoint.Contracts.Organization;

/// <summary>Read surface over competition judges for other modules: the signed-in judge's identities,
/// display data and competition membership.</summary>
public interface IJudgeDirectory
{
    /// <summary>Every judge record of the signed-in user across competitions (matched by account; a judge added without
    /// one by verified e-mail, the identity backfilled on first use); empty when the caller is not a judge anywhere.</summary>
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

    /// <summary>Ids of the judge records (one per competition) of the identity <paramref name="keycloakUserId"/>: matched
    /// by Keycloak id, or, while the record has none yet, by <paramref name="verifiedEmail"/>. Pass the e-mail only when
    /// the token proves it: anyone can self-register. A null value never matches by e-mail. Read-only: no backfill.</summary>
    Task<IReadOnlyList<Guid>> FindJudgeIdsAsync(
        string keycloakUserId, string? verifiedEmail, CancellationToken cancellationToken = default);

    /// <summary>The subset of <paramref name="judgeIds"/> still judging <paramref name="competitionId"/>, locking those
    /// rows against removal until the caller's open transaction ends. A judge being rejected is waited for.</summary>
    Task<IReadOnlySet<Guid>> LockCompetitionJudgesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> judgeIds, CancellationToken cancellationToken = default);
}
