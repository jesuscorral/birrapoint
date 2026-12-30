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

        var rows = await LoadAsync(person, cancellationToken);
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

        await RemoveFromBeersOfOthersAsync(rows.Emails, [.. rows.Beers.Select(e => e.Id)], cancellationToken);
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
        List<EntryPayment> Payments, string[] Emails);

    /// <summary>The judge and beer rows are locked before the beers are read, in the order of a table being saved: that table
    /// is either seen here or refused. The beers where they collaborate are locked with their own, all by id, because they are
    /// written later.</summary>
    private async Task<PersonRows> LoadAsync(ErasedPerson person, CancellationToken cancellationToken)
    {
        var sub = person.Sub;
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM organization.\"Judges\" WHERE \"KeycloakUserId\" = {sub} ORDER BY \"Id\" FOR UPDATE", cancellationToken);
        var judges = await dbContext.Judges.Where(j => j.KeycloakUserId == sub).ToListAsync(cancellationToken);
        var applications = await dbContext.JudgeApplications.Where(a => a.KeycloakUserId == sub).ToListAsync(cancellationToken);
        var participants = await dbContext.Participants.Where(p => p.KeycloakUserId == sub).ToListAsync(cancellationToken);
        var emails = EmailsOf(person, judges, applications, participants);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            SELECT 1 FROM organization."BeerEntries" WHERE "ParticipantId" IN
                    (SELECT "Id" FROM organization."Participants" WHERE "KeycloakUserId" = {sub})
                OR "Id" IN (SELECT "BeerEntryId" FROM organization."EntryCollaborators" WHERE lower("Email") = ANY({emails}))
            ORDER BY "Id" FOR UPDATE
            """,
            cancellationToken);

        return new PersonRows(
            judges, applications, participants,
            await dbContext.OwnedBy(sub).Include(e => e.Collaborators).ToListAsync(cancellationToken),
            await LockPaymentsAsync(sub, cancellationToken),
            emails);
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

    /// <summary>Every address known of the person, in lower case.</summary>
#pragma warning disable CA1308 // Compared with SQL lower().
    private static string[] EmailsOf(
        ErasedPerson person, List<Judge> judges, List<JudgeApplication> applications, List<Participant> participants) =>
    [
        .. judges.Select(j => j.Email)
            .Concat(applications.Select(a => a.Email))
            .Concat(participants.Select(p => p.Email))
            .Append(person.Email ?? string.Empty)
            .Select(email => email.Trim().ToLowerInvariant())
            .Where(email => email.Length > 0)
            .Distinct(StringComparer.Ordinal),
    ];
#pragma warning restore CA1308

    /// <summary>Case-insensitive, compared in PostgreSQL. The version grows, so a form that the owner already had open
    /// cannot store the address again (FR-268).</summary>
    private async Task RemoveFromBeersOfOthersAsync(
        string[] emails, IReadOnlyCollection<Guid> ownBeers, CancellationToken cancellationToken)
    {
#pragma warning disable CA1304, CA1311, MA0011 // Translated to SQL lower(), where no culture applies.
        var theirs = dbContext.EntryCollaborators
            .Where(c => emails.Contains(c.Email.ToLower()) && !ownBeers.Contains(c.BeerEntryId));
#pragma warning restore CA1304, CA1311, MA0011
        await dbContext.BeerEntries
            .Where(e => theirs.Any(c => c.BeerEntryId == e.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Version, e => e.Version + 1), cancellationToken);
        await theirs.ExecuteDeleteAsync(cancellationToken);
    }
}
