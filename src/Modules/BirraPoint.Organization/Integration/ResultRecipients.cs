using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Integration;

internal sealed class ResultRecipients(OrganizationDbContext dbContext) : IResultRecipients
{
    public async Task<IReadOnlyList<ResultEntry>> GetEntriesAsync(Guid competitionId, CancellationToken cancellationToken = default) =>
        await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.CompetitionId == competitionId && e.Status == BeerEntryStatus.Registered)
            .Select(e => new ResultEntry(e.Id, e.ParticipantId, e.BlindCode, e.StyleCode))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ResultEntry>> GetParticipantEntriesAsync(Guid participantId, CancellationToken cancellationToken = default) =>
        await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.ParticipantId == participantId && e.Status == BeerEntryStatus.Registered)
            .Select(e => new ResultEntry(e.Id, e.ParticipantId, e.BlindCode, e.StyleCode))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ResultRecipient>> GetRecipientsAsync(Guid competitionId, CancellationToken cancellationToken = default) =>
        await dbContext.Participants
            .AsNoTracking()
            .Where(p => p.CompetitionId == competitionId && !p.KeycloakUserId.StartsWith(ErasedIdentity.AccountPrefix)
                && dbContext.BeerEntries.Any(e => e.ParticipantId == p.Id && e.Status == BeerEntryStatus.Registered))
            .Select(p => new ResultRecipient(p.Id, p.Email))
            .ToListAsync(cancellationToken);

    public Task<ResultRecipient?> GetRecipientAsync(Guid participantId, CancellationToken cancellationToken = default) =>
        dbContext.Participants
            .AsNoTracking()
            .Where(p => p.Id == participantId && !p.KeycloakUserId.StartsWith(ErasedIdentity.AccountPrefix))
            .Select(p => new ResultRecipient(p.Id, p.Email))
            .FirstOrDefaultAsync(cancellationToken);
}
