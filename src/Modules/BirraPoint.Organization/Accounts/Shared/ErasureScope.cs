using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Accounts.Shared;

/// <summary>What an account has in one competition.</summary>
internal sealed record Participation(
    Guid CompetitionId, string Name, CompetitionState State, bool IsJudge, bool HasApplied, int LiveBeers, int RegisteredBeers, int PaidBeers)
{
    /// <summary>The person can still leave it (FR-356).</summary>
    public bool CanLeave => !JudgeApplication.SelectionClosed(State);

    /// <summary>There is something to leave.</summary>
    public bool Counts => IsJudge || HasApplied || LiveBeers > 0;
}

/// <summary>A competition that prevents the erasure (FR-355).</summary>
internal sealed record ErasureBlock(Guid Id, string Name, string Reason);

/// <summary>What an erasure would reach, read the same way for the preview and for the erasure itself.</summary>
internal sealed class ErasureScope(OrganizationDbContext dbContext, IStoredResults storedResults, TimeProvider timeProvider)
{
    private const string InEvaluation = "InEvaluation";
    private const string SendingResults = "SendingResults";

    /// <summary>Every competition where the account appears, by id.</summary>
    public async Task<IReadOnlyList<Participation>> ReadAsync(string sub, CancellationToken cancellationToken)
    {
        var judging = await dbContext.Judges.AsNoTracking()
            .Where(j => j.KeycloakUserId == sub)
            .Select(j => j.CompetitionId)
            .ToListAsync(cancellationToken);
        var applications = await dbContext.JudgeApplications.AsNoTracking()
            .Where(a => a.KeycloakUserId == sub)
            .Select(a => new { a.CompetitionId, a.Status })
            .ToDictionaryAsync(a => a.CompetitionId, a => a.Status, cancellationToken);
        var participants = await dbContext.Participants.AsNoTracking()
            .Where(p => p.KeycloakUserId == sub)
            .ToDictionaryAsync(p => p.CompetitionId, p => p.Id, cancellationToken);
        var participantIds = participants.Values.ToList();
        var beers = await dbContext.BeerEntries.AsNoTracking()
            .Where(e => participantIds.Contains(e.ParticipantId))
            .ToListAsync(cancellationToken);
        var paid = await dbContext.EntryPayments.AsNoTracking()
            .Where(p => participantIds.Contains(p.ParticipantId) && p.Status == EntryPaymentStatus.Paid)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        var ids = judging.Concat(applications.Keys).Concat(participants.Keys).Distinct().ToList();
        var competitions = await dbContext.Competitions.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Name, c.State })
            .ToListAsync(cancellationToken);

        var now = timeProvider.GetUtcNow();
        return
        [
            .. competitions.Select(c =>
            {
                var own = beers.Where(e => e.CompetitionId == c.Id).ToList();
                return new Participation(
                    c.Id, c.Name, c.State,
                    judging.Contains(c.Id),
                    applications.TryGetValue(c.Id, out var status) && status is JudgeApplicationStatus.Pending or JudgeApplicationStatus.Accepted,
                    own.Count(e => e.StatusAt(now) is BeerEntryStatus.Registered or BeerEntryStatus.PendingPayment),
                    own.Count(e => e.Status == BeerEntryStatus.Registered),
                    own.Count(e => e.Status == BeerEntryStatus.Registered && e.PaymentId is { } payment && paid.Contains(payment)));
            }),
        ];
    }

    /// <summary>Those where the person is an accepted judge or has a registered beer, from the start of the evaluation until
    /// the results are sent.</summary>
    public async Task<IReadOnlyList<ErasureBlock>> BlockedByAsync(
        IReadOnlyList<Participation> participations, CancellationToken cancellationToken)
    {
        var started = participations.Where(p => !p.CanLeave && (p.IsJudge || p.RegisteredBeers > 0)).ToList();
        var sending = await storedResults.GetInProgressAsync(
            [.. started.Where(p => p.State == CompetitionState.Finalized).Select(p => p.CompetitionId)], cancellationToken);
        return
        [
            .. started
                .Where(p => p.State == CompetitionState.InEvaluation || sending.Contains(p.CompetitionId))
                .Select(p => new ErasureBlock(
                    p.CompetitionId, p.Name, p.State == CompetitionState.InEvaluation ? InEvaluation : SendingResults)),
        ];
    }

    /// <summary>Whether the account is also an organizer's (FR-352). The token can be older than the role, so what the
    /// account owns counts too: a competition must never lose its organizer.</summary>
    public async Task<bool> KeepsAccountAsync(string sub, IReadOnlyList<string> roles, CancellationToken cancellationToken) =>
        roles.Contains(Common.Security.Policies.Organizer, StringComparer.Ordinal)
        || await dbContext.Organizers.AnyAsync(o => o.KeycloakUserId == sub, cancellationToken)
        || await dbContext.Competitions.AnyAsync(c => c.CreatedByUserId == sub, cancellationToken);
}
