using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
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
/// (FR-243). The account comes from the token. With a price the beers only hold their places, and the payment page is
/// asked for once that is committed and no lock is held (FR-293).
/// </summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider, BosFlagRecalculator bosFlagRecalculator,
    CheckoutOpener checkoutOpener)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await RegisterAsync(request, cancellationToken) is not { } registration)
        {
            return null;
        }

        var payment = registration.PaymentId is { } paymentId
            ? new RegisteredPayment(paymentId, await checkoutOpener.OpenAsync(paymentId))
            : null;
        return new Response(registration.Entries, payment, registration.Replayed);
    }

    private sealed record Registration(IReadOnlyList<RegisteredEntry> Entries, Guid? PaymentId, bool Replayed);

    private async Task<Registration?> RegisterAsync(Request request, CancellationToken cancellationToken)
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

        var now = timeProvider.GetUtcNow();

        // A repeated send is answered before the window and the limits, which the first one may have changed.
        if (participant is not null
            && await RepeatedAsync(participant.Id, request.SubmissionId, now, cancellationToken) is { } repeated)
        {
            return repeated;
        }

        var entryCount = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competition.Id)
            .CountAsync(PlaceHolding.At(now), cancellationToken);
        EnsureWindowOpen(competition, entryCount);
        var chargedAccount = await EnsurePriceAsync(competition, request.PricePerBeerCents, cancellationToken);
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

        participant.RecordRegistration(sub, details, now, request.Consent!.Version!);

        EntryPayment? payment = null;
        if (chargedAccount is null)
        {
            // Its handler stages the confirmation email with this save (FR-244). Beers with a price are confirmed once paid.
            participant.ConfirmBeers(request.SubmissionId);
        }
        else
        {
            payment = EntryPayment.Reserve(
                competition.Id, participant.Id, request.SubmissionId, competition.PricePerBeerCents!.Value, request.Beers.Count,
                chargedAccount, now);
            dbContext.EntryPayments.Add(payment);
        }

        var entries = await CreateEntriesAsync(competition.Id, participant, payment, request, now, cancellationToken);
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

        return new Registration(
            [.. entries.Select(e => new RegisteredEntry(e.Id, e.BeerName, e.Status))], payment?.Id, Replayed: false);
    }

    /// <summary>What the first send of the form left, or null when there is nothing to answer with.</summary>
    private async Task<Registration?> RepeatedAsync(
        Guid participantId, Guid submissionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var payment = await dbContext.EntryPayments
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.ParticipantId == participantId && p.SubmissionId == submissionId, cancellationToken);
        if (payment is not null && payment.IsAbandonedAt(now))
        {
            // Its page may be stored right now, which takes only the payment's row.
            payment = await dbContext.LockPaymentAsync(payment.Id, cancellationToken);
            if (payment is not null && payment.IsAbandonedAt(now))
            {
                // The first send stopped before its page was opened, and it is too late to open it: start again.
                await dbContext.DiscardAsync(payment, cancellationToken);
                return null;
            }
        }

        var registered = await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.ParticipantId == participantId && e.SubmissionId == submissionId)
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);
        return registered.Count == 0
            ? null
            : new Registration(
                [.. registered.Select(e => new RegisteredEntry(e.Id, e.BeerName, e.StatusAt(now)))], payment?.Id, Replayed: true);
    }

    /// <summary>The account to charge, or null when registering is free. Refuses the form when the brewer saw another price
    /// (FR-294) or the organizer cannot charge now (FR-298).</summary>
    private async Task<string?> EnsurePriceAsync(Competition competition, int? seenCents, CancellationToken cancellationToken)
    {
        if ((seenCents ?? 0) != (competition.PricePerBeerCents ?? 0))
        {
            throw new OrganizationException(
                OrganizationError.PriceChanged,
                "The price changed since the form was loaded.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["pricePerBeerCents"] = competition.PricePerBeerCents });
        }

        if (competition.PricePerBeerCents is null)
        {
            return null;
        }

        return await dbContext.ChargingAccountAsync(competition.OrganizerId, competition.CreatedByUserId, cancellationToken)
            ?? throw new OrganizationException(OrganizationError.PaymentsPaused, "The organizer cannot take payments now.");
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
        var offered = await dbContext.OfferedStylesAsync(competitionId, cancellationToken);

        var failures = new List<ValidationFailure>();
        for (var i = 0; i < beers.Count; i++)
        {
            failures.AddRange(offered.Check(beers[i], $"Beers[{i}]."));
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
            : await dbContext.BeerEntries
                .Where(e => e.ParticipantId == participant.Id)
                .CountAsync(PlaceHolding.At(timeProvider.GetUtcNow()), cancellationToken);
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
        Guid competitionId, Participant participant, EntryPayment? payment, Request request, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var blindCodes = new HashSet<string>(
            await dbContext.BeerEntries.Where(e => e.CompetitionId == competitionId).Select(e => e.BlindCode)
                .ToListAsync(cancellationToken),
            StringComparer.Ordinal);

        var entries = new List<BeerEntry>(request.Beers!.Count);
        foreach (var beer in request.Beers)
        {
            var data = BeerInput.From(beer, [currentUser.Email, participant.Email]);
            var entry = new BeerEntry
            {
                CompetitionId = competitionId,
                ParticipantId = participant.Id,
                BeerName = data.BeerName,
                StyleCode = data.StyleCode,
                BlindCode = BlindCodeGenerator.GenerateUnique(blindCodes, Random.Shared),
                CompetitionCategoryId = data.CategoryId,
                SubmittedAt = now,
                SubmissionId = request.SubmissionId,
                Status = payment is null ? BeerEntryStatus.Registered : BeerEntryStatus.PendingPayment,
                PaymentId = payment?.Id,
                ReservedUntil = payment?.ReservedUntil,
                AbvPercent = data.AbvPercent,
                BrewDate = data.BrewDate,
                BottlingDate = data.BottlingDate,
                Malts = data.Malts,
                Hops = data.Hops,
                Yeast = data.Yeast,
                OtherIngredients = data.OtherIngredients,
                EntryInstructions = data.EntryInstructions,
            };

            foreach (var email in data.CollaboratorEmails)
            {
                entry.Collaborators.Add(new EntryCollaborator { BeerEntryId = entry.Id, Email = email });
            }

            entries.Add(entry);
        }

        dbContext.BeerEntries.AddRange(entries);
        return entries;
    }
}
