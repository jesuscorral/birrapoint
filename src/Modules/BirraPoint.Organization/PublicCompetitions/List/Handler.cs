using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BirraPoint.Organization.PublicCompetitions.Shared;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.PublicCompetitions.List;

internal sealed class Handler(OrganizationDbContext dbContext, TimeProvider timeProvider)
    : IRequestHandler<Request, IReadOnlyList<Response>>
{
    public async Task<IReadOnlyList<Response>> Handle(Request request, CancellationToken cancellationToken)
    {
        var holdsPlace = PlaceHolding.At(timeProvider.GetUtcNow());
        var published = await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.State != CompetitionState.Draft)
            .Select(c => new
            {
                c.Slug,
                c.Name,
                c.Venue,
                c.StartDate,
                c.EndDate,
                c.LogoUrl,
                c.StartRegistration,
                c.EndRegistration,
                c.State,
                c.EntryLimit,
                EntryCount = dbContext.BeerEntries.Where(e => e.CompetitionId == c.Id).Count(holdsPlace),
            })
            .ToListAsync(cancellationToken);

        var today = RegistrationWindow.Today(timeProvider);
        return
        [
            .. published
                .Select(c => new Response(
                    c.Slug!,
                    c.Name,
                    c.Venue,
                    c.StartDate,
                    c.EndDate,
                    PublicLogo.HttpsOnly(c.LogoUrl),
                    c.StartRegistration,
                    c.EndRegistration,
                    RegistrationWindow.StateOn(today, c.State, c.StartRegistration, c.EndRegistration, c.EntryLimit, c.EntryCount)))
                .OrderBy(c => c.RegistrationState)
                .ThenBy(c => c.StartDate)
                .ThenBy(c => c.Slug, StringComparer.Ordinal),
        ];
    }
}
