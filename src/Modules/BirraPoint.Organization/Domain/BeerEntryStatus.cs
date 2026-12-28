namespace BirraPoint.Organization.Domain;

/// <summary>State of an entry (ADR-0052). Expired and withdrawn are final.</summary>
internal enum BeerEntryStatus
{
    Registered,
    Withdrawn,

    /// <summary>Holds its place until <see cref="BeerEntry.ReservedUntil"/> (FR-299).</summary>
    PendingPayment,

    Expired,
}
