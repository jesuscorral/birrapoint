using System.Net;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.EmailSender;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>
/// FR-041: emails a participant every PDF score sheet of their own entries and records the delivery. It acts only on a
/// <c>Pending</c> or <c>Running</c> delivery: a <c>Completed</c> one was already sent (the recorded status is the guard against a
/// redelivery) and a <c>Failed</c> one is final, left to <c>POST /dispatch/retries</c>, which publishes a fresh message. No stamp
/// is needed to ignore an older message after a retry because a delivery can only be retried once its retries are exhausted and
/// the earlier message has left for the error queue. A participant or competition that no longer exists completes without effect.
/// A crash between the SMTP send and the commit sends again on redelivery (the same window as before, ADR-0047).
/// </summary>
internal sealed class SendResultEmailConsumer(
    PublicationDbContext dbContext,
    ICompetitionAccess competitionAccess,
    IResultRecipients resultRecipients,
    IEmailSender emailSender,
    DispatchStepRecorder recorder,
    DispatchProgressNotifier notifier) : IConsumer<SendResultEmail>
{
    public async Task Consume(ConsumeContext<SendResultEmail> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var competitionId = context.Message.CompetitionId;
        var participantId = context.Message.ParticipantId;

        var delivery = await dbContext.ResultEmailDeliveries.SingleOrDefaultAsync(
            d => d.CompetitionId == competitionId && d.ParticipantId == participantId, cancellationToken);
        if (delivery is not { Status: DispatchStatus.Pending or DispatchStatus.Running })
        {
            return;
        }

        var recipient = await resultRecipients.GetRecipientAsync(participantId, cancellationToken);
        var competition = await competitionAccess.GetAsync(competitionId, cancellationToken);
        if (recipient is null || competition is null)
        {
            return;
        }

        await recorder.StartDeliveryAsync(competitionId, participantId);

        try
        {
            var entries = await resultRecipients.GetParticipantEntriesAsync(participantId, cancellationToken);
            var entryIds = entries.Select(e => e.EntryId).ToList();
            var pdfByEntryId = await dbContext.GeneratedScoreSheets
                .AsNoTracking()
                .Where(s => entryIds.Contains(s.BeerEntryId))
                .Select(s => new { s.BeerEntryId, s.PdfBytes })
                .ToDictionaryAsync(s => s.BeerEntryId, s => s.PdfBytes, cancellationToken);
            if (await IsBeingRebuiltAsync(competitionId, cancellationToken))
            {
                throw new InvalidOperationException("The score sheets are being made again.");
            }

            var attachments = entries
                .Where(e => pdfByEntryId.ContainsKey(e.EntryId))
                .Select(e => new EmailAttachment($"{e.StyleCode}_{e.BlindCode}.pdf", pdfByEntryId[e.EntryId], "application/pdf"))
                .ToList();

            var (subject, body) = BuildResultEmail(competition.Name);
            await emailSender.SendWithAttachmentsAsync(recipient.Email, subject, body, attachments, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await recorder.RecordDeliveryFailureAsync(context, competitionId, participantId, ex);
            throw;
        }

        // Outside the try on purpose (ADR-0047): the failure write above updates this same row on another connection.
        // The delivery was loaded before the running write, so it still reads Pending here; completing is valid from both.
        delivery.MarkCompleted(DateTimeOffset.UtcNow);
        await dbContext.SaveChangesAsync(cancellationToken);
        notifier.Notify(competitionId, nameof(SendResultEmail), DispatchStatus.Completed);
    }

    /// <summary>The documents that named an erased judge were removed and are not there yet (FR-359): an email sent now would
    /// go without its sheets.</summary>
    private async Task<bool> IsBeingRebuiltAsync(Guid competitionId, CancellationToken cancellationToken) =>
        await dbContext.ResultsPipelines.AnyAsync(
            p => p.CompetitionId == competitionId && p.ArchiveStatus == DispatchStatus.Completed, cancellationToken)
        && !await dbContext.ResultsArchives.AnyAsync(a => a.CompetitionId == competitionId, cancellationToken);

    private static (string Subject, string Body) BuildResultEmail(string competitionName)
    {
        var subject = $"Your BirraPoint results for {competitionName}";
        var body = $"""
            <p>Thank you for entering <strong>{WebUtility.HtmlEncode(competitionName)}</strong>.</p>
            <p>Your evaluation sheets are attached as PDF files.</p>
            """;
        return (subject, body);
    }
}
