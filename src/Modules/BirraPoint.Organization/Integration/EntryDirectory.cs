using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

/// <summary>Projects only anonymous columns into the query (BR-01/FR-019): no entrant field is ever read.</summary>
internal sealed class EntryDirectory(OrganizationDbContext dbContext, SharedTransaction sharedTransaction) : IEntryDirectory
{
    public async Task<IReadOnlyDictionary<Guid, EntrySampleInfo>> GetSamplesAsync(
        IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default)
    {
        if (entryIds.Count == 0)
        {
            return new Dictionary<Guid, EntrySampleInfo>();
        }

        var ids = entryIds.Distinct().ToList();
        return await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .Select(e => new EntrySampleInfo(
                e.Id,
                e.CompetitionId,
                e.BlindCode,
                e.StyleCode,
                e.AbvPercent,
                e.EntryInstructions,
                e.NotValidForBos,
                dbContext.CompetitionCategories
                    .Where(c => c.Id == e.CompetitionCategoryId)
                    .Select(c => c.Name)
                    .FirstOrDefault()))
            .ToDictionaryAsync(e => e.Id, cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> GetCompetitionEntryIdsAsync(
        Guid competitionId, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default)
    {
        if (entryIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = entryIds.Distinct().ToList();
        return (await dbContext.BeerEntries
                .AsNoTracking()
                .Where(e => e.CompetitionId == competitionId && e.Status == BeerEntryStatus.Registered && ids.Contains(e.Id))
                .Select(e => e.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> LockCompetitionEntriesAsync(
        Guid competitionId, IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default)
    {
        if (entryIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        // Held by the caller's transaction until it commits, so a beer cannot be withdrawn or edited between this read
        // and it being placed (FR-273). A row that was being withdrawn is checked again once that commits.
        sharedTransaction.Enlist(dbContext);
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Entry rows can only be locked inside a transaction.");
        }

        var ids = entryIds.Distinct().ToArray();
        var registered = nameof(BeerEntryStatus.Registered);
        return (await dbContext.Database
                .SqlQuery<Guid>(
                    $"SELECT \"Id\" AS \"Value\" FROM organization.\"BeerEntries\" WHERE \"CompetitionId\" = {competitionId} AND \"Id\" = ANY({ids}) AND \"Status\" = {registered} ORDER BY \"Id\" FOR SHARE")
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }
}
