using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

/// <summary>FR-017, FR-248: a judge owns an entry as its participant or as a collaborator. The participant is compared by
/// account; a collaborator has none, so by e-mail (case-insensitive). Everything is scoped to one competition.</summary>
internal sealed class ConflictOfInterestChecker(OrganizationDbContext dbContext) : IConflictOfInterestChecker
{
    public async Task<IReadOnlyList<JudgeEntryConflict>> FindConflictsAsync(
        Guid competitionId,
        IReadOnlyCollection<Guid> judgeIds,
        IReadOnlyCollection<Guid> beerEntryIds,
        CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0 || beerEntryIds.Count == 0)
        {
            return [];
        }

        var judges = await LoadJudgesAsync(competitionId, judgeIds, cancellationToken);
        var ownersByEntry = await LoadOwnersAsync(competitionId, beerEntryIds, cancellationToken);

        var conflicts = new List<JudgeEntryConflict>();
        foreach (var judgeId in judgeIds)
        {
            if (!judges.TryGetValue(judgeId, out var judge))
            {
                continue;
            }

            var conflicting = beerEntryIds
                .Where(entryId => ownersByEntry.TryGetValue(entryId, out var owners) && owners.Exists(judge.Is))
                .ToList();
            if (conflicting.Count > 0)
            {
                conflicts.Add(new JudgeEntryConflict(judgeId, conflicting));
            }
        }

        return conflicts;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> GetEntriesOwnedByJudgesAsync(
        Guid competitionId,
        IReadOnlyCollection<Guid> judgeIds,
        CancellationToken cancellationToken = default)
    {
        if (judgeIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlySet<Guid>>();
        }

        var judges = await LoadJudgesAsync(competitionId, judgeIds, cancellationToken);
        var ownersByEntry = await LoadOwnersAsync(competitionId, entryIds: null, cancellationToken);

        return judgeIds.Distinct().ToDictionary(
            id => id,
            id => judges.TryGetValue(id, out var judge)
                ? (IReadOnlySet<Guid>)ownersByEntry.Where(kv => kv.Value.Exists(judge.Is)).Select(kv => kv.Key).ToHashSet()
                : new HashSet<Guid>());
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> GetCoOwnerJudgesAsync(
        Guid competitionId,
        IReadOnlyCollection<Guid> beerEntryIds,
        CancellationToken cancellationToken = default)
    {
        if (beerEntryIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlySet<Guid>>();
        }

        var ownersByEntry = await LoadOwnersAsync(competitionId, beerEntryIds, cancellationToken);
        var judges = await LoadJudgesAsync(competitionId, judgeIds: null, cancellationToken);

        return beerEntryIds.Distinct().ToDictionary(
            id => id,
            id => ownersByEntry.TryGetValue(id, out var owners)
                ? (IReadOnlySet<Guid>)judges.Where(j => owners.Exists(j.Value.Is)).Select(j => j.Key).ToHashSet()
                : new HashSet<Guid>());
    }

    /// <summary>The judges of the competition; a null <paramref name="judgeIds"/> means all of them.</summary>
    private async Task<Dictionary<Guid, Person>> LoadJudgesAsync(
        Guid competitionId, IReadOnlyCollection<Guid>? judgeIds, CancellationToken cancellationToken)
    {
        var ids = judgeIds?.Distinct().ToList();
        return await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.CompetitionId == competitionId && (ids == null || ids.Contains(j.Id)))
            .ToDictionaryAsync(j => j.Id, j => new Person(j.Email, j.KeycloakUserId), cancellationToken);
    }

    /// <summary>Owners (participant plus collaborators) per entry of the competition, in one round trip; a null
    /// <paramref name="entryIds"/> means every entry of the competition.</summary>
    private async Task<Dictionary<Guid, List<Person>>> LoadOwnersAsync(
        Guid competitionId, IReadOnlyCollection<Guid>? entryIds, CancellationToken cancellationToken)
    {
        var ids = entryIds?.Distinct().ToList();
        var entries = dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.CompetitionId == competitionId && e.Status == BeerEntryStatus.Registered
                && (ids == null || ids.Contains(e.Id)));

        var participantRows = entries
            .Join(dbContext.Participants, e => e.ParticipantId, p => p.Id, (e, p) => new { EntryId = e.Id, p.Email, Account = (string?)p.KeycloakUserId });
        var collaboratorRows = entries
            .Join(dbContext.EntryCollaborators, e => e.Id, c => c.BeerEntryId, (e, c) => new { EntryId = e.Id, c.Email, Account = (string?)null });

        var rows = await participantRows.Concat(collaboratorRows).ToListAsync(cancellationToken);

        return rows
            .GroupBy(row => row.EntryId)
            .ToDictionary(group => group.Key, group => group.Select(row => new Person(row.Email, row.Account)).ToList());
    }

    /// <summary>A judge or an owner of an entry; only a collaborator has no account.</summary>
    private sealed record Person(string Email, string? Account)
    {
        public bool Is(Person owner) =>
            owner.Account is not null
                ? string.Equals(Account, owner.Account, StringComparison.Ordinal)
                : string.Equals(Email, owner.Email, StringComparison.OrdinalIgnoreCase);
    }
}
