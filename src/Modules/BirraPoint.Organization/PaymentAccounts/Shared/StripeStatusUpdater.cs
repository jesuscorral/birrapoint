using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Payments;

namespace BirraPoint.Organization.PaymentAccounts.Shared;

/// <summary>Brings the stored status up to date with Stripe. The row is locked before Stripe is asked, so of two updates
/// at once the last one to be stored is also the last one to be read (FR-282).</summary>
internal sealed class StripeStatusUpdater(OrganizationDbContext dbContext, IPaymentGateway gateway, IAuditWriter auditWriter)
{
    /// <summary>Call it inside a transaction, which the caller commits. Fails with <see cref="PaymentException"/>.</summary>
    /// <param name="organizerId">An organizer with a connected account.</param>
    /// <param name="actor">Who asked, for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<Organizer> UpdateAsync(Guid organizerId, string actor, CancellationToken cancellationToken)
    {
        var organizer = await dbContext.LockOrganizerAsync(organizerId, cancellationToken);
        var status = await gateway.GetAccountStatusAsync(organizer.StripeAccountId!, cancellationToken);

        if (organizer.UpdateStripeStatus(status.DetailsSubmitted, status.ChargesEnabled))
        {
            auditWriter.RecordAs(
                actor, "StripeChargesChanged", nameof(Organizer), organizer.Id.ToString(),
                before: new { chargesEnabled = !status.ChargesEnabled }, after: new { chargesEnabled = status.ChargesEnabled });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return organizer;
    }
}
