using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.Register;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competition = await dbContext.Competitions
            .FirstOrDefaultAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var existingEmails = new HashSet<string>(
            await dbContext.Judges
                .Where(j => j.CompetitionId == competition.Id)
                .Select(j => j.Email)
                .ToListAsync(cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        var plan = JudgeRegistrationPlanner.Plan(request.Emails, existingEmails);

        var createdJudges = new List<Judge>();
        foreach (var email in plan.ToCreate)
        {
            var judge = new Judge
            {
                CompetitionId = competition.Id,
                Email = email,
                DisplayName = email[..email.IndexOf('@', StringComparison.Ordinal)],
            };
            dbContext.Judges.Add(judge);
            dbContext.Invitations.Add(new Invitation { JudgeId = judge.Id });
            judge.RequestAccount();
            createdJudges.Add(judge);
        }

        // The domain events stage one ProvisionJudgeAccount message per judge (Keycloak account, no email) in the same
        // transaction; SendInvitation is queued only by the explicit "Notify judges" action (R-20, FR-059, FR-140).
        await dbContext.SaveChangesAsync(cancellationToken);

        return new Response(
            createdJudges.Select(j => new CreatedJudgeDto(j.Id, j.Email)).ToList(),
            plan.Skipped);
    }
}
