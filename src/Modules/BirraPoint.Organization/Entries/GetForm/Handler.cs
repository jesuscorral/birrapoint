using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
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
                EntryCount = dbContext.BeerEntries.Count(e => e.CompetitionId == c.Id),
                Categories = dbContext.CompetitionCategories
                    .Where(category => category.CompetitionId == c.Id && category.Styles.Any())
                    .OrderBy(category => category.DisplayOrder)
                    .Select(category => new
                    {
                        category.Id,
                        category.Name,
                        StyleCodes = category.Styles.OrderBy(s => s.StyleCode).Select(s => s.StyleCode).ToList(),
                    })
                    .ToList(),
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

        var styles = await styleCatalog.GetByCodesAsync(
            [.. competition.Categories.SelectMany(c => c.StyleCodes)], cancellationToken);
        var own = await OwnEntryCountAsync(competition.Id, cancellationToken);

        return new Response(
            competition.Name,
            RegistrationWindow.StateOn(
                RegistrationWindow.Today(timeProvider), competition.State, competition.StartRegistration,
                competition.EndRegistration, competition.EntryLimit, competition.EntryCount),
            [
                .. competition.Categories.Select(category => new CategoryResponse(
                    category.Id,
                    category.Name,
                    [.. category.StyleCodes.Select(code => new StyleResponse(code, styles.TryGetValue(code, out var style) ? style.Name : code))])),
            ],
            competition.EntryLimit is { } limit ? Math.Max(0, limit - competition.EntryCount) : null,
            Math.Max(0, EntryRules.MaxBeersPerBrewer - own),
            LimitsResponse.Current,
            PrivacyText.CurrentVersion,
            currentUser.Email,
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
            .CountAsync(e => participants.Any(p => p.Id == e.ParticipantId), cancellationToken);
    }
}
