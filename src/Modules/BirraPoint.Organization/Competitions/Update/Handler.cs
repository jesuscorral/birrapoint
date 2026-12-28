using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.Update;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IAuditWriter auditWriter, TimeProvider timeProvider)
    : IRequestHandler<Request, CompetitionDetailDto?>
{
    public async Task<CompetitionDetailDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The same row lock a registration takes, so no beer can appear while the price changes (FR-291).
        var competition = await dbContext.LockOwnedCompetitionAsync(request.Id, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var previousPrice = competition.PricePerBeerCents;
        var hasBeers = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competition.Id)
            .AnyAsync(PlaceHolding.At(timeProvider.GetUtcNow()), cancellationToken);
        var details = new CompetitionDetails(
            request.Name, request.Venue, request.StartDate, request.EndDate, request.Description, request.LogoUrl,
            request.EntryLimit, request.RegistrationStart, request.RegistrationEnd, request.PricePerBeerCents);
        competition.Update(details, await dbContext.CanChargeAsync(competition, cancellationToken), hasBeers);

        auditWriter.RecordPriceChange(competition, previousPrice);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return CompetitionDetailDto.FromEntity(competition);
    }
}
