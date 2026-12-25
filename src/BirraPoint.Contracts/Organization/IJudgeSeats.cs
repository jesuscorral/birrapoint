namespace BirraPoint.Contracts.Organization;

/// <summary>Port owned by Organization, implemented by Judging: where a judge sits, because a seated judge cannot be
/// rejected (FR-221). Reads persisted state only.</summary>
public interface IJudgeSeats
{
    /// <summary>The tables of <paramref name="competitionId"/> where the judge holds an active seat.</summary>
    Task<IReadOnlyList<JudgeSeat>> GetSeatedTablesAsync(
        Guid competitionId, Guid judgeId, CancellationToken cancellationToken = default);
}

public sealed record JudgeSeat(Guid TableId, string TableName);
