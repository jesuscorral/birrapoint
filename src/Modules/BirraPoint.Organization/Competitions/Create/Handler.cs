using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Identity;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;

namespace BirraPoint.Organization.Competitions.Create;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IOrganizerResolver organizerResolver, IAuditWriter auditWriter)
    : IRequestHandler<Request, CompetitionDetailDto>
{
    public async Task<CompetitionDetailDto> Handle(Request request, CancellationToken cancellationToken)
    {
        // Resolve-or-create the caller's Organizer row (self-registration means it may not exist
        // yet on this, its first authenticated write). CreatedByUserId below stays the source of
        // truth for every existing ownership check; OrganizerId is additive (see Competition).
        var organizer = await organizerResolver.ResolveOrCreateAsync(
            currentUser.Sub, currentUser.Email, currentUser.EmailVerified, currentUser.GivenName, currentUser.FamilyName, cancellationToken);

        var competition = new Competition(
            new CompetitionDetails(
                request.Name, request.Venue, request.StartDate, request.EndDate, request.Description, request.LogoUrl,
                request.EntryLimit, request.RegistrationStart, request.RegistrationEnd, request.PricePerBeerCents),
            currentUser.Sub,
            organizer.Id,
            organizer.CanCharge);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.Competitions.Add(competition);
        auditWriter.RecordPriceChange(competition, previous: null);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return CompetitionDetailDto.FromEntity(competition);
    }
}
