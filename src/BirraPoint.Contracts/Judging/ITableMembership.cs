namespace BirraPoint.Contracts.Judging;

/// <summary>Judge seating on tasting tables for other modules and the realtime hub.</summary>
public interface ITableMembership
{
    /// <summary>True when a judge record of the account <paramref name="keycloakUserId"/> holds an active (not removed) seat on
    /// the table. An unknown table is simply not a membership.</summary>
    Task<bool> IsActiveMemberAsync(
        Guid tableId, string keycloakUserId, CancellationToken cancellationToken = default);
}
