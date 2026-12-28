using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Shared;

internal static class EntryPaymentQueries
{
    /// <summary>The payments of one account (FR-306): anything else is as if it did not exist.</summary>
    public static IQueryable<EntryPayment> PaymentsOf(this OrganizationDbContext dbContext, string keycloakUserId) =>
        dbContext.EntryPayments.Where(payment =>
            dbContext.Participants.Any(p => p.Id == payment.ParticipantId && p.KeycloakUserId == keycloakUserId));

    /// <summary>Takes the payment's row, in the caller's transaction. A caller that also changes the beers takes the
    /// competition's row first, like everything else that does.</summary>
    public static Task<EntryPayment?> LockPaymentAsync(
        this OrganizationDbContext dbContext, Guid paymentId, CancellationToken cancellationToken) =>
        dbContext.EntryPayments
            .FromSqlInterpolated($"SELECT * FROM organization.\"EntryPayments\" WHERE \"Id\" = {paymentId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Deletes a payment that never had a page, and its beers (FR-297).</summary>
    public static async Task DiscardAsync(this OrganizationDbContext dbContext, EntryPayment payment, CancellationToken cancellationToken)
    {
        await dbContext.BeerEntries.Where(e => e.PaymentId == payment.Id).ExecuteDeleteAsync(cancellationToken);
        await dbContext.EntryPayments.Where(p => p.Id == payment.Id).ExecuteDeleteAsync(cancellationToken);
    }
}
