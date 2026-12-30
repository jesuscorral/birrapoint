using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.EntryPayments.Jobs;

/// <summary>Sends one refund notice (FR-319). Redeliveries are absorbed by the consumer inbox, and a failing SMTP server
/// is retried by the bus; the payment stays to be returned either way.</summary>
internal sealed class SendRefundNoticeConsumer(OrganizationDbContext dbContext, IEmailSender emailSender) : IConsumer<SendRefundNotice>
{
    public async Task Consume(ConsumeContext<SendRefundNotice> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var paymentId = context.Message.PaymentId;

        var payment = await dbContext.EntryPayments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is not { Status: EntryPaymentStatus.RefundDue })
        {
            return;
        }

        var brewer = await dbContext.Participants
            .AsNoTracking()
            .Where(p => p.Id == payment.ParticipantId)
            .Join(dbContext.Competitions, p => p.CompetitionId, c => c.Id, (p, c) => new { p.Name, p.Email, p.KeycloakUserId, Competition = c.Name })
            .SingleAsync(cancellationToken);
        var erased = ErasedIdentity.Is(brewer.KeycloakUserId);
        if (erased && context.Message.Recipient == RefundNoticeRecipient.Brewer)
        {
            return;
        }

        var beers = await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.PaymentId == paymentId)
            .OrderBy(e => e.Id)
            .Select(e => e.BeerName ?? "Sin nombre")
            .ToListAsync(cancellationToken);
        var notice = new RefundNotice(
            brewer.Competition, brewer.Name, ErasedIdentity.VisibleEmail(brewer.KeycloakUserId, brewer.Email), beers, payment.TotalCents);

        if (context.Message.Recipient == RefundNoticeRecipient.Brewer)
        {
            var (subject, body) = RefundNoticeEmails.ForBrewer(notice);
            await emailSender.SendAsync(brewer.Email, subject, body, cancellationToken);
        }
        else
        {
            // Whoever holds the account that was charged is the one who can return the money.
            var organizer = await dbContext.Organizers
                .Where(o => o.StripeAccountId == payment.StripeAccountId)
                .Select(o => o.Email)
                .SingleAsync(cancellationToken);
            var (subject, body) = RefundNoticeEmails.ForOrganizer(notice, payment.PaymentIntentId);
            await emailSender.SendAsync(organizer, subject, body, cancellationToken);
        }
    }
}
