using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.SetAllergies;

/// <summary>Replaces the declaration of the application, of its judge and of the account (FR-255). It leaves no audit
/// entry, which would keep health data or reveal that it exists (FR-260).</summary>
internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IRequestHandler<Request, bool>
{
    public async Task<bool> Handle(Request request, CancellationToken cancellationToken)
    {
        var sub = currentUser.Sub;
        var competitionId = await dbContext.JudgeApplications
            .AsNoTracking()
            .Where(a => a.Id == request.ApplicationId && a.KeycloakUserId == sub)
            .Select(a => (Guid?)a.CompetitionId)
            .SingleOrDefaultAsync(cancellationToken);
        if (competitionId is null)
        {
            return false;
        }

        // Under the competition lock, so a decision or the start of the evaluation is either seen here or sees this.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var competition = (await dbContext.LockCompetitionAsync(competitionId.Value, cancellationToken))!;

        // The profile is shared by the account's applications in every competition, as when applying.
        await dbContext.LockJudgeProfileAsync(sub, cancellationToken);

        // No longer theirs when they erased their data meanwhile.
        var application = await dbContext.JudgeApplications.SingleOrDefaultAsync(
            a => a.Id == request.ApplicationId && a.KeycloakUserId == sub, cancellationToken);
        if (application is null)
        {
            return false;
        }

        var declaration = AllergiesBody.ToDeclaration(request.Allergies, timeProvider.GetUtcNow());
        application.SetAllergies(declaration, competition.State);

        var judge = await dbContext.FindByAccountAsync(application, cancellationToken);
        judge?.SetAllergies(declaration);

        var profile = await dbContext.JudgeProfiles.SingleOrDefaultAsync(p => p.KeycloakUserId == sub, cancellationToken);
        profile?.SetAllergies(declaration);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
