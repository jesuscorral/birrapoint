using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Import.Shared;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.ConsolidateBeers;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser, BosFlagRecalculator bosFlagRecalculator)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // The same row lock a brewer's registration takes: both create participants and blind codes (FR-013, FR-241).
        var competition = await dbContext.LockOwnedCompetitionAsync(request.CompetitionId, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var batch = await dbContext.BeerImportBatches
            .Include(b => b.Rows)
            .FirstOrDefaultAsync(b => b.Id == request.ImportId && b.CompetitionId == competition.Id, cancellationToken);

        if (batch is null)
        {
            return null;
        }

        if (batch.Status != BeerImportBatchStatus.Pending)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                "This import has already been consolidated.");
        }

        var unresolvedRowNumbers = batch.Rows
            .Where(row => row.Status is BeerImportRowStatus.StyleMismatch or BeerImportRowStatus.CategoryMismatch
                or BeerImportRowStatus.CategoryStyleMismatch or BeerImportRowStatus.Invalid)
            .Select(row => row.RowNumber)
            .OrderBy(rowNumber => rowNumber)
            .ToList();

        if (unresolvedRowNumbers.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.UnresolvedImportRows,
                "The import has unresolved rows that must be corrected or excluded before consolidation.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["rowNumbers"] = unresolvedRowNumbers });
        }

        var participantsByEmail = (await dbContext.Participants
                .Where(p => p.CompetitionId == competition.Id)
                .ToListAsync(cancellationToken))
            .ToDictionary(p => p.Email, StringComparer.OrdinalIgnoreCase);

        var existingBlindCodes = new HashSet<string>(await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competition.Id)
            .Select(e => e.BlindCode)
            .ToListAsync(cancellationToken), StringComparer.Ordinal);

        var random = Random.Shared;
        var createdEntries = new List<ConsolidatedEntryDto>();

        foreach (var row in batch.Rows.Where(r => r.Status == BeerImportRowStatus.Valid).OrderBy(r => r.RowNumber))
        {
            if (participantsByEmail.TryGetValue(row.ParticipantEmail!, out var participant))
            {
                // Last-import-wins within this competition (still per-competition scoped — a
                // different competition's Participant row for the same email is untouched).
                participant.Name = row.ParticipantName!;
                participant.AcceMemberNumber = row.AcceMemberNumberText;
                participant.DateOfBirth = row.DateOfBirth;
                participant.Phone = row.Phone;
            }
            else
            {
                participant = new Participant
                {
                    CompetitionId = competition.Id,
                    Name = row.ParticipantName!,
                    Email = row.ParticipantEmail!,
                    AcceMemberNumber = row.AcceMemberNumberText,
                    DateOfBirth = row.DateOfBirth,
                    Phone = row.Phone,
                };
                dbContext.Participants.Add(participant);
                participantsByEmail[row.ParticipantEmail!] = participant;
            }

            var blindCode = BlindCodeGenerator.GenerateUnique(existingBlindCodes, random);

            var entry = new BeerEntry
            {
                CompetitionId = competition.Id,
                ParticipantId = participant.Id,
                BeerName = row.BeerName,
                StyleCode = row.ResolvedStyleCode!,
                BlindCode = blindCode,
                CompetitionCategoryId = row.ResolvedCompetitionCategoryId!.Value,
                SubmittedAt = row.SubmittedAt!.Value,
                AbvPercent = row.AbvPercent!.Value,
                BrewDate = row.BrewDate,
                BottlingDate = row.BottlingDate,
                Malts = row.Malts,
                Hops = row.Hops,
                Yeast = row.Yeast,
                OtherIngredients = row.OtherIngredients,
                EntryInstructions = row.EntryInstructions,
            };

            dbContext.BeerEntries.Add(entry);
            createdEntries.Add(new ConsolidatedEntryDto(entry.Id, entry.BlindCode, entry.StyleCode));
        }

        var excludedCount = batch.Rows.Count(r => r.Status == BeerImportRowStatus.Excluded);
        batch.Status = BeerImportBatchStatus.Consolidated;

        await dbContext.SaveChangesAsync(cancellationToken);

        // An entry of an accepted judge is not valid for Best of Show from the start (FR-226).
        await bosFlagRecalculator.RecalculateAsync(competition.Id, [.. createdEntries.Select(e => e.Id)], cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Response(createdEntries.Count, excludedCount, createdEntries);
    }
}
