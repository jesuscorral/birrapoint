namespace BirraPoint.Organization.Entries.Shared;

/// <summary>The payment of an entry as its organizer sees it: the states of a payment, plus having none (FR-339).</summary>
internal enum OrganizerPaymentStatus
{
    Free,
    Pending,
    Paid,
    Expired,
    Cancelled,
    RefundDue,
}
