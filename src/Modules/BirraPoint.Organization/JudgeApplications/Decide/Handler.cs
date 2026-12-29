using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.Decide;

/// <summary>Accepting gives the competition a judge and rejecting takes it away (FR-220, FR-224), with the Best of Show
/// flags of that person's entries in the same transaction (FR-226).</summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IAuditWriter auditWriter, IJudgeSeats judgeSeats,
    BosFlagRecalculator bosFlagRecalculator, IConflictOfInterestChecker conflictChecker,
    TimeProvider timeProvider)
    : IRequestHandler<Request, bool>
{
    public async Task<bool> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var competition = await dbContext.LockOwnedCompetitionAsync(request.CompetitionId, currentUser.Sub, cancellationToken);
        if (competition is null)
        {
            return false;
        }

        var application = await dbContext.JudgeApplications.SingleOrDefaultAsync(
            a => a.Id == request.ApplicationId && a.CompetitionId == competition.Id, cancellationToken);
        if (application is null)
        {
            return false;
        }

        var previous = application.Status;
        var decision = Enum.Parse<JudgeApplicationStatus>(request.Decision!);
        if (!application.Decide(decision, competition.State, timeProvider.GetUtcNow()))
        {
            return true;
        }

        // Ids and statuses only: the judge's own text stays out of the audit log (FR-222).
        auditWriter.Record(
            "JudgeApplicationDecided",
            nameof(JudgeApplication),
            application.Id.ToString(),
            before: new { Status = previous.ToString() },
            after: new { Status = application.Status.ToString() });

        if (decision == JudgeApplicationStatus.Accepted)
        {
            await AcceptAsync(application, cancellationToken);
        }
        else
        {
            await RejectAsync(application, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task AcceptAsync(JudgeApplication application, CancellationToken cancellationToken)
    {
        var judge = await dbContext.FindByAccountAsync(application, cancellationToken);
        if (judge is null)
        {
            // The judge with this email is another account's, who keeps their record and seats. Nothing has been saved
            // yet, so throwing leaves the decision, its audit record and its email undone.
            if (await dbContext.IsEmailTakenAsync(application, cancellationToken))
            {
                throw new OrganizationException(
                    OrganizationError.InvalidStateTransition,
                    "An accepted judge of this competition already uses this email address.");
            }

            judge = Judge.FromApplication(application);
            dbContext.Judges.Add(judge);
        }
        else
        {
            judge.UpdateFrom(application);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await bosFlagRecalculator.RecalculateForJudgesAsync(application.CompetitionId, [judge.Id], cancellationToken);
    }

    /// <summary>A judge who sits at a table stays (FR-221). The row is locked before the seats are read, so a table
    /// being saved with them is either seen here or refused.</summary>
    private async Task RejectAsync(JudgeApplication application, CancellationToken cancellationToken)
    {
        var judge = await dbContext.LockByAccountAsync(application, cancellationToken);
        if (judge is null)
        {
            return;
        }

        var tables = await judgeSeats.GetSeatedTablesAsync(application.CompetitionId, judge.Id, cancellationToken);
        if (tables.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.JudgeSeated,
                $"The judge sits at: {string.Join(", ", tables.Select(t => t.TableName))}. Take them off the table first.",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["tables"] = tables
                        .Select(t => new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = t.TableId, ["name"] = t.TableName })
                        .ToList(),
                });
        }

        // Which entries they owned can only be asked while the row is still there.
        var owned = await conflictChecker.GetEntriesOwnedByJudgesAsync(
            application.CompetitionId, [judge.Id], cancellationToken);

        dbContext.Judges.Remove(judge);
        await dbContext.SaveChangesAsync(cancellationToken);
        await bosFlagRecalculator.RecalculateAsync(
            application.CompetitionId, owned[judge.Id], cancellationToken);
    }
}
