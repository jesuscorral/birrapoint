using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Accounts.Shared;

/// <summary>Whose data goes. <paramref name="Email"/> is the one of the token; the rows can hold older ones.</summary>
internal sealed record ErasedPerson(string Sub, string? Email, bool KeepsAccount);

/// <summary>
/// Removes a person from every table, in the caller's transaction and under its locks (ADR-0058). A row that scores, seats
/// or payments point to stays without the person; everything that is only theirs is deleted. Nothing here may write the
/// account id or any erased value anywhere, audit log included.
/// </summary>
internal sealed class PersonEraser(
    OrganizationDbContext dbContext, IAuditWriter auditWriter, ISeatRelease seatRelease, IStoredResults storedResults,
    IConflictOfInterestChecker conflictChecker, BosFlagRecalculator bosFlagRecalculator, PaymentCanceller canceller,
    TimeProvider timeProvider)
{
    public async Task EraseAsync(
        ErasedPerson person, IReadOnlyList<Participation> participations, IReadOnlyDictionary<Guid, string?> closedPages,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var erasure = new AccountErasure(person.Sub, person.KeepsAccount, now);
        dbContext.AccountErasures.Add(erasure);

        var rows = await LoadAsync(person.Sub, cancellationToken);
        await CancelPaymentsAsync(rows.Payments, closedPages, erasure.Actor, now, cancellationToken);

        var ownedByJudge = new Dictionary<Guid, IReadOnlySet<Guid>>();
        foreach (var participation in participations)
        {
            var id = participation.CompetitionId;
            var judge = rows.Judges.Find(j => j.CompetitionId == id);
            if (participation.CanLeave)
            {
                if (judge is not null)
                {
                    // Which entries they owned can only be asked while the row is still there.
                    ownedByJudge[id] = (await conflictChecker.GetEntriesOwnedByJudgesAsync(id, [judge.Id], cancellationToken))[judge.Id];
                }

                await LeaveAsync(id, judge, [.. rows.Beers.Where(e => e.CompetitionId == id)], now, cancellationToken);
            }
            else
            {
                judge?.Erase();
                if (participation.State == CompetitionState.Finalized)
                {
                    var participant = rows.Participants.Find(p => p.CompetitionId == id);
                    await storedResults.ForgetAsync(id, judge?.Id, participant?.Id, cancellationToken);
                }
            }

            rows.Applications.Find(a => a.CompetitionId == id)?.Erase(participation.State);
        }

        await RemoveFromBeersOfOthersAsync(EmailsOf(person, rows), [.. rows.Beers.Select(e => e.Id)], cancellationToken);
        rows.Beers.ForEach(beer => beer.EraseTexts());
        rows.Payments.ForEach(payment => payment.ErasePage());
        rows.Participants.ForEach(participant => participant.Erase());
        await dbContext.JudgeProfiles.Where(p => p.KeycloakUserId == person.Sub).ExecuteDeleteAsync(cancellationToken);
        await dbContext.BrewerProfiles.Where(p => p.KeycloakUserId == person.Sub).ExecuteDeleteAsync(cancellationToken);

        // The actions of an organizer still need an author (FR-360).
        if (!person.KeepsAccount)
        {
            await auditWriter.ReplaceActorAsync(person.Sub, erasure.Actor, cancellationToken);
        }

        auditWriter.RecordAs(erasure.Actor, "PersonalDataErased", nameof(AccountErasure), erasure.Id.ToString());
        await dbContext.SaveChangesAsync(cancellationToken);

        // It reads the stored judges, so they must be gone by now.
        foreach (var (competitionId, entryIds) in ownedByJudge)
        {
            await bosFlagRecalculator.RecalculateAsync(competitionId, entryIds, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private sealed record PersonRows(
        List<Judge> Judges, List<JudgeApplication> Applications, List<Participant> Participants, List<BeerEntry> Beers,
        List<EntryPayment> Payments);

    /// <summary>The judge and beer rows are locked, in the order of a table being saved, before anything is read: that table
    /// is either seen here or refused.</summary>
    private async Task<PersonRows> LoadAsync(string sub, CancellationToken cancellationToken)
    {
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM organization.\"Judges\" WHERE \"KeycloakUserId\" = {sub} ORDER BY \"Id\" FOR UPDATE", cancellationToken);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            SELECT 1 FROM organization."BeerEntries" WHERE "ParticipantId" IN
                (SELECT "Id" FROM organization."Participants" WHERE "KeycloakUserId" = {sub})
            ORDER BY "Id" FOR UPDATE
            """,
            cancellationToken);

        return new PersonRows(
            await dbContext.Judges.Where(j => j.KeycloakUserId == sub).ToListAsync(cancellationToken),
            await dbContext.JudgeApplications.Where(a => a.KeycloakUserId == sub).ToListAsync(cancellationToken),
            await dbContext.Participants.Where(p => p.KeycloakUserId == sub).ToListAsync(cancellationToken),
            await dbContext.OwnedBy(sub).Include(e => e.Collaborators).ToListAsync(cancellationToken),
            await LockPaymentsAsync(sub, cancellationToken));
    }

    private async Task<List<EntryPayment>> LockPaymentsAsync(string sub, CancellationToken cancellationToken)
    {
        var payments = new List<EntryPayment>();
        foreach (var id in await dbContext.PaymentsOf(sub).Select(p => p.Id).Order().ToListAsync(cancellationToken))
        {
            if (await dbContext.LockPaymentAsync(id, cancellationToken) is { } payment)
            {
                payments.Add(payment);
            }
        }

        return payments;
    }

    private async Task CancelPaymentsAsync(
        List<EntryPayment> payments, IReadOnlyDictionary<Guid, string?> closedPages, string actor, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (var payment in payments.Where(p => p.StatusAt(now) == EntryPaymentStatus.Pending || closedPages.ContainsKey(p.Id)))
        {
            if (await canceller.CancelAsync(payment, closedPages.GetValueOrDefault(payment.Id), cancellationToken) is { } withdrawnBeers)
            {
                auditWriter.RecordAs(
                    actor, "EntryPaymentCancelled", nameof(EntryPayment), payment.Id.ToString(),
                    after: new { WithdrawnBeers = withdrawnBeers });
            }
        }
    }

    /// <summary>The person is out, as if the organizer had rejected them and they had withdrawn each beer (FR-356).</summary>
    private async Task LeaveAsync(
        Guid competitionId, Judge? judge, List<BeerEntry> beers, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await seatRelease.ReleaseAsync(competitionId, judge?.Id, [.. beers.Select(e => e.Id)], cancellationToken);
        foreach (var beer in beers.Where(e => e.StatusAt(now) is BeerEntryStatus.Registered or BeerEntryStatus.PendingPayment))
        {
            beer.Withdraw();
        }

        if (judge is not null)
        {
            dbContext.Judges.Remove(judge);
        }
    }

    private static string[] EmailsOf(ErasedPerson person, PersonRows rows) =>
    [
        .. rows.Judges.Select(j => j.Email)
            .Concat(rows.Applications.Select(a => a.Email))
            .Concat(rows.Participants.Select(p => p.Email))
            .Append(person.Email ?? string.Empty)
            .Where(email => email.Length > 0)
            .Select(email => email.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Case-insensitive, compared in PostgreSQL.</summary>
    private Task<int> RemoveFromBeersOfOthersAsync(string[] emails, IReadOnlyCollection<Guid> ownBeers, CancellationToken cancellationToken)
    {
#pragma warning disable CA1304, CA1308, CA1311, MA0011 // The left side is translated to SQL lower(), where no culture applies.
        var lowered = emails.Select(email => email.ToLowerInvariant()).ToList();
        return dbContext.EntryCollaborators
            .Where(c => lowered.Contains(c.Email.ToLower()) && !ownBeers.Contains(c.BeerEntryId))
            .ExecuteDeleteAsync(cancellationToken);
#pragma warning restore CA1304, CA1308, CA1311, MA0011
    }
}
