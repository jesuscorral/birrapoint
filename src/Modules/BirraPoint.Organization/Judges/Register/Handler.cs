using BirraPoint.Common.Domain;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Jobs;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.Register;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IJobQueue dispatchJobQueue)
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
            createdJudges.Add(judge);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        // Enqueued only after the SaveChangesAsync above commits (same convention as every other
        // IJobQueue/IEventPublisher call — see the Competitions/ChangeState slice). ProvisionJudgeAccount only
        // (Keycloak account creation, no email) — SendInvitation is now enqueued exclusively by
        // the explicit "Notify judges" action (R-20/Session 2026-08-02, FR-059).
        foreach (var judge in createdJudges)
        {
            await dispatchJobQueue.EnqueueAsync(
                competition.Id, DispatchJobType.ProvisionJudgeAccount, new { JudgeId = judge.Id }, cancellationToken);
        }

        return new Response(
            createdJudges.Select(j => new CreatedJudgeDto(j.Id, j.Email)).ToList(),
            plan.Skipped);
    }
}
