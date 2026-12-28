using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BirraPoint.Organization.PublicCompetitions.Shared;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.PublicCompetitions.GetBySlug;

internal sealed class Handler(OrganizationDbContext dbContext, IStyleCatalog styleCatalog, TimeProvider timeProvider)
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
                c.Slug,
                c.Name,
                c.Venue,
                c.StartDate,
                c.EndDate,
                c.LogoUrl,
                c.StartRegistration,
                c.EndRegistration,
                c.State,
                c.Description,
                c.EntryLimit,
                c.PricePerBeerCents,
                EntryCount = dbContext.BeerEntries.Where(e => e.CompetitionId == c.Id).Count(holdsPlace),
                Categories = dbContext.CompetitionCategories
                    .Where(category => category.CompetitionId == c.Id)
                    .OrderBy(category => category.DisplayOrder)
                    .Select(category => new
                    {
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

        var styles = await styleCatalog.GetByCodesAsync(
            [.. competition.Categories.SelectMany(c => c.StyleCodes)], cancellationToken);

        return new Response(
            competition.Slug!,
            competition.Name,
            competition.Venue,
            competition.StartDate,
            competition.EndDate,
            PublicLogo.HttpsOnly(competition.LogoUrl),
            competition.StartRegistration,
            competition.EndRegistration,
            RegistrationWindow.StateOn(
                RegistrationWindow.Today(timeProvider), competition.State, competition.StartRegistration,
                competition.EndRegistration, competition.EntryLimit, competition.EntryCount),
            competition.Description,
            [
                .. competition.Categories.Select(category => new CategoryResponse(
                    category.Name,
                    [.. category.StyleCodes.Select(code => new StyleResponse(code, styles.TryGetValue(code, out var style) ? style.Name : code))])),
            ],
            competition.EntryLimit,
            competition.PricePerBeerCents);
    }
}
