namespace BirraPoint.Organization.Domain;

internal enum EntryPaymentStatus
{
    Pending,
    Paid,
    Expired,
    Cancelled,

    /// <summary>Charged, but its beers could not be registered: the organizer returns the money by hand (FR-318).</summary>
    RefundDue,
}
