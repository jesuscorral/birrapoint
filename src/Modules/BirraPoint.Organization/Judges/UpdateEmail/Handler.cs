using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Keycloak.Admin;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Judges.UpdateEmail;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IKeycloakAdminClient keycloakAdminClient,
    IConflictOfInterestChecker conflictChecker, BosFlagRecalculator bosFlagRecalculator)
    : IRequestHandler<Request, JudgeProfileDto?>
{
    public async Task<JudgeProfileDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var competition = await dbContext.LockOwnedCompetitionAsync(request.CompetitionId, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var judge = await dbContext.Judges
            .FirstOrDefaultAsync(j => j.Id == request.JudgeId && j.CompetitionId == competition.Id, cancellationToken);

        if (judge is null)
        {
            return null;
        }

        if (judge.KeycloakUserId is not null)
        {
            throw new OrganizationException(
                OrganizationError.JudgeAlreadyActive,
                "This judge has already logged in; the email can no longer be corrected here.");
        }

        // FR-082: the new address may own entries the old one did not (and the reverse), which changes the
        // Best of Show flags (FR-018). They are recomputed here, in the same transaction as the email change,
        // from the entries owned before and after; the event lets Judging alert the organizers afterwards.
        var ownedBefore = await conflictChecker.GetEntriesOwnedByJudgesAsync(competition.Id, [judge.Id], cancellationToken);

        var oldEmail = judge.Email;
        judge.ChangeEmail(request.Email);
        await dbContext.SaveChangesAsync(cancellationToken);

        var ownedAfter = await conflictChecker.GetEntriesOwnedByJudgesAsync(competition.Id, [judge.Id], cancellationToken);
        var affectedEntryIds = ownedBefore.Values.Concat(ownedAfter.Values).SelectMany(entries => entries).ToHashSet();
        await bosFlagRecalculator.RecalculateAsync(competition.Id, affectedEntryIds, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Side effect after the transaction above commits: an external call that cannot join it. No-op if the
        // Keycloak account for oldEmail doesn't exist yet: the pending SendInvitation job reads
        // Judge.Email fresh when it eventually runs, so it will provision the corrected address
        // directly instead of needing an update here.
        await keycloakAdminClient.UpdateUserEmailAsync(oldEmail, request.Email, cancellationToken);

        var invitation = await dbContext.Invitations.FirstAsync(i => i.JudgeId == judge.Id, cancellationToken);

        return new JudgeProfileDto(
            judge.Id, judge.Email, judge.DisplayName,
            judge.BjcpRank, judge.BjcpId, judge.PreferredCategory, judge.Preferences,
            // Only a judge without an account gets here, and such a judge has never declared anything.
            Allergies: null,
            invitation.Status, invitation.Attempts, invitation.LastError, invitation.SentAt);
    }
}
