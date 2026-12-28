using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.GetForm;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IStyleCatalog styleCatalog, TimeProvider timeProvider)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var holdsPlace = PlaceHolding.At(timeProvider.GetUtcNow());
        var competition = await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.Slug == request.Slug && c.State != CompetitionState.Draft)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.State,
                c.StartRegistration,
                c.EndRegistration,
                c.EntryLimit,
                c.PricePerBeerCents,
                c.OrganizerId,
                c.CreatedByUserId,
                EntryCount = dbContext.BeerEntries.Where(e => e.CompetitionId == c.Id).Count(holdsPlace),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var sub = currentUser.Sub;
        var profile = await dbContext.BrewerProfiles
            .AsNoTracking()
            .Where(p => p.KeycloakUserId == sub)
            .Select(p => new BrewerResponse(p.FullName, p.AcceMemberNumber, p.DateOfBirth, p.Phone))
            .SingleOrDefaultAsync(cancellationToken);

        var categories = await dbContext.CategoryOptionsAsync(styleCatalog, competition.Id, cancellationToken);
        var own = await OwnEntryCountAsync(competition.Id, cancellationToken);

        var paused = competition.PricePerBeerCents is not null
            && await dbContext.ChargingAccountAsync(competition.OrganizerId, competition.CreatedByUserId, cancellationToken) is null;

        return new Response(
            competition.Name,
            RegistrationWindow.StateOn(
                RegistrationWindow.Today(timeProvider), competition.State, competition.StartRegistration,
                competition.EndRegistration, competition.EntryLimit, competition.EntryCount),
            categories,
            competition.EntryLimit is { } limit ? Math.Max(0, limit - competition.EntryCount) : null,
            Math.Max(0, EntryRules.MaxBeersPerBrewer - own),
            LimitsResponse.Current,
            PrivacyText.CurrentVersion,
            currentUser.Email,
            competition.PricePerBeerCents,
            paused,
            profile ?? new BrewerResponse(null, null, null, null));
    }

    /// <summary>The caller's beers in the competition. An imported participant counts only once the account has proved the
    /// address is its own, the condition under which a registration would link them (FR-247).</summary>
    private async Task<int> OwnEntryCountAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        var sub = currentUser.Sub;
#pragma warning disable CA1304, CA1311, CA1862, MA0011 // Translated to SQL lower(), where no culture applies.
        var email = currentUser.EmailVerified ? currentUser.Email?.ToLower() : null;
        var participants = dbContext.Participants
            .Where(p => p.CompetitionId == competitionId
                && (p.KeycloakUserId == sub
                    || (email != null && p.KeycloakUserId == null && p.Email.ToLower() == email
                        && !dbContext.Participants.Any(own => own.CompetitionId == competitionId && own.KeycloakUserId == sub))));
#pragma warning restore CA1304, CA1311, CA1862, MA0011

        return await dbContext.BeerEntries
            .Where(e => participants.Any(p => p.Id == e.ParticipantId))
            .CountAsync(PlaceHolding.At(timeProvider.GetUtcNow()), cancellationToken);
    }
}
