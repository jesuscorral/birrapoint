using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Judges.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.ConsolidateJudges;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, BosFlagRecalculator bosFlagRecalculator)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var competition = await dbContext.LockOwnedCompetitionAsync(request.CompetitionId, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var batch = await dbContext.JudgeImportBatches
            .Include(b => b.Rows)
            .FirstOrDefaultAsync(b => b.Id == request.ImportId && b.CompetitionId == competition.Id, cancellationToken);

        if (batch is null)
        {
            return null;
        }

        if (batch.Status != JudgeImportBatchStatus.Pending)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                "This judge import has already been consolidated.");
        }

        var unresolvedRowNumbers = batch.Rows
            .Where(row => row.Status == JudgeImportRowStatus.Invalid)
            .Select(row => row.RowNumber)
            .OrderBy(rowNumber => rowNumber)
            .ToList();

        if (unresolvedRowNumbers.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.UnresolvedImportRows,
                "The judge import has unresolved rows that must be corrected or excluded before consolidation.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["rowNumbers"] = unresolvedRowNumbers });
        }

        var existingJudges = await dbContext.Judges
            .Where(j => j.CompetitionId == competition.Id)
            .ToListAsync(cancellationToken);
        var judgesByEmail = existingJudges.ToDictionary(j => j.Email, StringComparer.OrdinalIgnoreCase);

        var existingJudgeIds = existingJudges.Select(j => j.Id).ToHashSet();
        var invitationStatusByJudgeId = await dbContext.Invitations
            .Where(i => existingJudgeIds.Contains(i.JudgeId))
            .ToDictionaryAsync(i => i.JudgeId, i => i.Status, cancellationToken);
        var judgeIdsWithInvitation = new HashSet<Guid>(invitationStatusByJudgeId.Keys);

        var validRows = batch.Rows.Where(r => r.Status == JudgeImportRowStatus.Valid).OrderBy(r => r.RowNumber).ToList();
        var applicationEmails = await dbContext.ApplicationEmailsAsync(
            competition.Id, validRows.Select(r => r.Email!), cancellationToken);

        var createdJudges = new List<ConsolidatedJudgeDto>();
        var updatedJudges = new List<ConsolidatedJudgeDto>();
        var skippedJudges = new List<JudgeSkipDto>();
        var judgesToProvision = new List<Judge>();
        var seenEmailsInBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in validRows)
        {
            var email = row.Email!;
            var isFirstOccurrenceInBatch = seenEmailsInBatch.Add(email);
            var appliedOnTheirOwn = false;

            if (judgesByEmail.TryGetValue(email, out var judge))
            {
                // Last-import-wins within this competition — same policy as beer-entry
                // Participant matching (the ConsolidateBeers slice). Duplicate emails within the same
                // file resolve to a single upsert (FR-058): the later row's values win since rows
                // are processed in RowNumber order.
                judge.DisplayName = row.Name!;
                judge.BjcpRank = row.BjcpRank;
                judge.BjcpId = row.BjcpId;
                judge.PreferredCategory = row.PreferredCategory;
                judge.Preferences = row.Preferences;

                // A judge who applied has their own account and no invitation: the roster never invites them (FR-224).
                appliedOnTheirOwn = judge.KeycloakUserId is not null && !judgeIdsWithInvitation.Contains(judge.Id);

                if (isFirstOccurrenceInBatch)
                {
                    updatedJudges.Add(new ConsolidatedJudgeDto(judge.Id, judge.Email));

                    // Belt-and-suspenders optimization: skip enqueueing entirely for a judge whose
                    // invitation has already left Pending (already Sent/Failed via SendInvitation),
                    // since ProvisionJudgeAccountHandler would just no-op it anyway. The handler-level
                    // guard is the actual fix — this only avoids a pointless DispatchJob row.
                    var invitationStillPending = !invitationStatusByJudgeId.TryGetValue(judge.Id, out var status)
                        || status == InvitationStatus.Pending;
                    if (invitationStillPending && !appliedOnTheirOwn)
                    {
                        judgesToProvision.Add(judge);
                    }
                }
                else
                {
                    skippedJudges.Add(new JudgeSkipDto(email, "duplicate-in-list"));
                }
            }
            else if (applicationEmails.Contains(email))
            {
                // No judge record yet: the organizer decides on the application, the roster adds nobody (FR-220).
                skippedJudges.Add(new JudgeSkipDto(email, isFirstOccurrenceInBatch ? "has-application" : "duplicate-in-list"));
                continue;
            }
            else
            {
                judge = new Judge
                {
                    CompetitionId = competition.Id,
                    Email = email,
                    DisplayName = row.Name!,
                    BjcpRank = row.BjcpRank,
                    BjcpId = row.BjcpId,
                    PreferredCategory = row.PreferredCategory,
                    Preferences = row.Preferences,
                };
                dbContext.Judges.Add(judge);
                judgesByEmail[email] = judge;
                createdJudges.Add(new ConsolidatedJudgeDto(judge.Id, judge.Email));
                judgesToProvision.Add(judge);
            }

            if (!appliedOnTheirOwn && judgeIdsWithInvitation.Add(judge.Id))
            {
                dbContext.Invitations.Add(new Invitation { JudgeId = judge.Id });
            }
        }

        var excludedCount = batch.Rows.Count(r => r.Status == JudgeImportRowStatus.Excluded);
        batch.Status = JudgeImportBatchStatus.Consolidated;

        // One ProvisionJudgeAccount message per judge, staged by the domain events in this transaction (Keycloak account,
        // never an email: R-20, FR-057, FR-140).
        foreach (var judge in judgesToProvision)
        {
            judge.RequestAccount();
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        // A judge added here counts as accepted, so their entries leave Best of Show at once (FR-226).
        await bosFlagRecalculator.RecalculateForJudgesAsync(competition.Id, [.. createdJudges.Select(j => j.Id)], cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Response(createdJudges, updatedJudges, excludedCount, skippedJudges);
    }
}
