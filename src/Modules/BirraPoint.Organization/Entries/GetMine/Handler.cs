using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.GetMine;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IStyleCatalog styleCatalog,
    IEntryTableAssignments tableAssignments, TimeProvider timeProvider)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var entry = await dbContext.OwnedBy(currentUser.Sub)
            .AsNoTracking()
            .Include(e => e.Collaborators)
            .SingleOrDefaultAsync(e => e.Id == request.EntryId, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        var competition = await dbContext.Competitions
            .AsNoTracking()
            .SingleAsync(c => c.Id == entry.CompetitionId, cancellationToken);
        var registration = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);
        var views = await dbContext.EntryViewsAsync(
            styleCatalog, tableAssignments, competition.Id, registration, [entry], timeProvider.GetUtcNow(), cancellationToken);

        return new Response(
            competition.Name,
            competition.Slug!,
            views[0],
            entry.CompetitionCategoryId,
            await dbContext.CategoryOptionsAsync(styleCatalog, competition.Id, cancellationToken),
            LimitsResponse.Current);
    }
}
