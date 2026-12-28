using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.ListMine;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IStyleCatalog styleCatalog,
    IEntryTableAssignments tableAssignments, TimeProvider timeProvider)
    : IRequestHandler<Request, IReadOnlyList<Response>>
{
    public async Task<IReadOnlyList<Response>> Handle(Request request, CancellationToken cancellationToken)
    {
        var entries = await dbContext.OwnedBy(currentUser.Sub)
            .AsNoTracking()
            .Include(e => e.Collaborators)
            .OrderByDescending(e => e.SubmittedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);
        var competitionIds = entries.Select(e => e.CompetitionId).Distinct().ToList();
        var competitions = await dbContext.Competitions
            .AsNoTracking()
            .Where(c => competitionIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var holdsPlace = PlaceHolding.At(timeProvider.GetUtcNow()).Compile();
        var result = new List<Response>(competitionIds.Count);
        // Already newest first, so the groups come out in the order of their latest registration.
        foreach (var group in entries.GroupBy(e => e.CompetitionId))
        {
            var competition = competitions[group.Key];
            var registration = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);
            var beers = group.ToList();
            var canAdd = registration == RegistrationState.Open
                && beers.Count(holdsPlace) < EntryRules.MaxBeersPerBrewer;

            result.Add(new Response(
                competition.Id,
                competition.Name,
                competition.Slug!,
                canAdd,
                await dbContext.EntryViewsAsync(
                    styleCatalog, tableAssignments, competition.Id, registration, beers, timeProvider.GetUtcNow(), cancellationToken)));
        }

        return result;
    }
}
