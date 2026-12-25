using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Register;

/// <summary>
/// Registers every beer of a form or none (FR-240). The competition's row lock is taken before anything is read, so
/// simultaneous forms cannot pass the entry limit (FR-241), repeat a blind code or register one submission twice
/// (FR-243). The account comes from the token.
/// </summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider, BosFlagRecalculator bosFlagRecalculator)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var competition = await dbContext.LockCompetitionBySlugAsync(request.Slug!, cancellationToken);

        if (competition is null || competition.State == CompetitionState.Draft)
        {
            return null;
        }

        var sub = currentUser.Sub;

        // The profile is shared by the account's registrations in every competition, which the competition lock does not
        // order. Always taken after that lock.
        var profileKey = "organization.brewer-profile:" + sub;
        await dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({profileKey}))", cancellationToken);

        var participant = await dbContext.Participants
            .SingleOrDefaultAsync(p => p.CompetitionId == competition.Id && p.KeycloakUserId == sub, cancellationToken);

        // A repeated send is answered before the window and the limits, which the first one may have changed.
        if (participant is not null)
        {
            var registered = await dbContext.BeerEntries
                .AsNoTracking()
                .Where(e => e.ParticipantId == participant.Id && e.SubmissionId == request.SubmissionId)
                .OrderBy(e => e.Id)
                .Select(e => new RegisteredEntry(e.Id, e.BeerName, e.Status))
                .ToListAsync(cancellationToken);
            if (registered.Count > 0)
            {
                return new Response(registered, Replayed: true);
            }
        }

        var entryCount = await dbContext.BeerEntries.CountAsync(e => e.CompetitionId == competition.Id, cancellationToken);
        EnsureWindowOpen(competition, entryCount);
        await EnsureStylesOfferedAsync(competition.Id, request.Beers!, cancellationToken);

        var isNew = participant is null;
        participant ??= await FindByEmailAsync(competition.Id, cancellationToken);
        await EnsureRoomAsync(competition, entryCount, participant, request.Beers!.Count, cancellationToken);

        if (participant is null)
        {
            participant = Participant.ForAccount(competition.Id, sub, AccountEmail());
            dbContext.Participants.Add(participant);
        }
        else if (!isNew)
        {
            await FollowAccountEmailAsync(participant, cancellationToken);
        }

        var brewer = request.Brewer!;
        var details = new BrewerDetails(
            brewer.FullName!.Trim(), Optional(brewer.AcceMemberNumber), brewer.DateOfBirth, Optional(brewer.Phone));
        await SaveProfileAsync(details, cancellationToken);

        var now = timeProvider.GetUtcNow();
        participant.RecordRegistration(sub, details, now, request.Consent!.Version!, request.SubmissionId);

        var entries = await CreateEntriesAsync(competition.Id, participant, request, now, cancellationToken);

        // The participant raised the registration; its handler stages the confirmation email with this save (FR-244).
        await dbContext.SaveChangesAsync(cancellationToken);

        // An entry of an accepted judge is not valid for Best of Show from the start (FR-226). Linking or re-addressing the
        // participant changes whose the earlier entries are too (FR-248), so all of them are recomputed.
        var participantEntryIds = await dbContext.BeerEntries
            .Where(e => e.ParticipantId == participant.Id)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
        await bosFlagRecalculator.RecalculateAsync(competition.Id, participantEntryIds, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Response([.. entries.Select(e => new RegisteredEntry(e.Id, e.BeerName, e.Status))], Replayed: false);
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void EnsureWindowOpen(Competition competition, int entryCount)
    {
        var state = RegistrationWindow.StateOn(
            RegistrationWindow.Today(timeProvider), competition.State, competition.StartRegistration,
            competition.EndRegistration, competition.EntryLimit, entryCount);

        // A full competition passes: it is refused with the places left, by EnsureRoomAsync.
        if (!state.IsWindowOpen())
        {
            throw OrganizationException.RegistrationClosed(state, "The registration of this competition is not open.");
        }
    }

    private async Task EnsureStylesOfferedAsync(
        Guid competitionId, IReadOnlyList<BeerBody> beers, CancellationToken cancellationToken)
    {
        var offered = (await dbContext.CompetitionCategoryStyles
                .AsNoTracking()
                .Where(s => s.CompetitionId == competitionId)
                .Select(s => new { s.CompetitionCategoryId, s.StyleCode })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CompetitionCategoryId, s => s.StyleCode);

        var failures = new List<ValidationFailure>();
        for (var i = 0; i < beers.Count; i++)
        {
            var categoryId = beers[i].CategoryId!.Value;
            if (!offered.Contains(categoryId))
            {
                failures.Add(new ValidationFailure($"Beers[{i}].CategoryId", "This category is no longer offered."));
            }
            else if (!offered[categoryId].Contains(beers[i].StyleCode, StringComparer.Ordinal))
            {
                failures.Add(new ValidationFailure($"Beers[{i}].StyleCode", "This style is not allowed in the category."));
            }
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }

    /// <summary>The participant the organizer imported with the account's address, if any. Only an account that has
    /// verified the address takes it over, and never one that is already another account's (FR-247).</summary>
    private async Task<Participant?> FindByEmailAsync(Guid competitionId, CancellationToken cancellationToken)
    {
#pragma warning disable CA1304, CA1311, CA1862, MA0011 // Translated to SQL lower(), where no culture applies.
        var email = AccountEmail().ToLower();
        var match = await dbContext.Participants
            .Where(p => p.CompetitionId == competitionId && p.Email.ToLower() == email)
            .OrderBy(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);
#pragma warning restore CA1304, CA1311, CA1862, MA0011

        if (match is not null && (!currentUser.EmailVerified || match.KeycloakUserId is not null))
        {
            throw new OrganizationException(
                OrganizationError.EmailNotVerified,
                "This address already has beers in the competition and the account cannot claim them.");
        }

        return match;
    }

    private async Task EnsureRoomAsync(
        Competition competition, int entryCount, Participant? participant, int requested, CancellationToken cancellationToken)
    {
        var inCompetition = competition.EntryLimit is { } limit ? Math.Max(0, limit - entryCount) : int.MaxValue;
        var own = participant is null
            ? 0
            : await dbContext.BeerEntries.CountAsync(e => e.ParticipantId == participant.Id, cancellationToken);
        var forBrewer = Math.Max(0, EntryRules.MaxBeersPerBrewer - own);

        var available = Math.Min(inCompetition, forBrewer);
        if (requested > available)
        {
            throw new OrganizationException(
                OrganizationError.EntryLimitReached,
                $"Only {available} more beers can be registered.",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["scope"] = inCompetition <= forBrewer ? "competition" : "brewer",
                    ["available"] = available,
                });
        }
    }

    private string AccountEmail() =>
        currentUser.Email ?? throw new ValidationException([new ValidationFailure("Email", "The account has no email address.")]);

    /// <summary>The address comes from the account (FR-236); a verified change is followed unless another participant of
    /// the competition already holds it.</summary>
    private async Task FollowAccountEmailAsync(Participant participant, CancellationToken cancellationToken)
    {
        if (!currentUser.EmailVerified || currentUser.Email is not { } current
            || string.Equals(current, participant.Email, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

#pragma warning disable CA1304, CA1311, CA1862, MA0011 // Translated to SQL lower(), where no culture applies.
        var lowered = current.ToLower();
        var taken = await dbContext.Participants.AnyAsync(
            p => p.CompetitionId == participant.CompetitionId && p.Id != participant.Id && p.Email.ToLower() == lowered,
            cancellationToken);
#pragma warning restore CA1304, CA1311, CA1862, MA0011

        if (!taken)
        {
            participant.ChangeEmail(current);
        }
    }

    private async Task SaveProfileAsync(BrewerDetails details, CancellationToken cancellationToken)
    {
        var sub = currentUser.Sub;
        var profile = await dbContext.BrewerProfiles.SingleOrDefaultAsync(p => p.KeycloakUserId == sub, cancellationToken);
        if (profile is null)
        {
            dbContext.BrewerProfiles.Add(new BrewerProfile(sub, details));
        }
        else
        {
            profile.Update(details);
        }
    }

    private async Task<List<BeerEntry>> CreateEntriesAsync(
        Guid competitionId, Participant participant, Request request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var blindCodes = new HashSet<string>(
            await dbContext.BeerEntries.Where(e => e.CompetitionId == competitionId).Select(e => e.BlindCode)
                .ToListAsync(cancellationToken),
            StringComparer.Ordinal);

        var entries = new List<BeerEntry>(request.Beers!.Count);
        foreach (var beer in request.Beers)
        {
            var entry = new BeerEntry
            {
                CompetitionId = competitionId,
                ParticipantId = participant.Id,
                BeerName = beer.BeerName!.Trim(),
                StyleCode = beer.StyleCode!,
                BlindCode = BlindCodeGenerator.GenerateUnique(blindCodes, Random.Shared),
                CompetitionCategoryId = beer.CategoryId,
                SubmittedAt = now,
                SubmissionId = request.SubmissionId,
                AbvPercent = beer.AbvPercent!.Value,
                BrewDate = beer.BrewDate,
                BottlingDate = beer.BottlingDate,
                Malts = Optional(beer.Malts),
                Hops = Optional(beer.Hops),
                Yeast = Optional(beer.Yeast),
                OtherIngredients = Optional(beer.OtherIngredients),
                EntryInstructions = Optional(beer.EntryInstructions),
            };

            foreach (var email in EntryRules.NormalizeCollaborators(beer.CollaboratorEmails, [currentUser.Email, participant.Email]))
            {
                entry.Collaborators.Add(new EntryCollaborator { BeerEntryId = entry.Id, Email = email });
            }

            entries.Add(entry);
        }

        dbContext.BeerEntries.AddRange(entries);
        return entries;
    }
}
