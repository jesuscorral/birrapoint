using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.Withdraw;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser) : IRequestHandler<Request, bool>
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

        // Under the competition lock, so a decision made at the same time is either seen here or sees the withdrawal.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.LockCompetitionAsync(competitionId.Value, cancellationToken);
        var application = await dbContext.JudgeApplications.SingleAsync(a => a.Id == request.ApplicationId, cancellationToken);

        application.Withdraw();

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
