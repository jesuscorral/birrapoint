namespace BirraPoint.Organization.Domain;

/// <summary>State of an entry (ADR-0052). Withdrawn is final; an expired beer is registered only by a late confirmation (FR-317).</summary>
internal enum BeerEntryStatus
{
    Registered,
    Withdrawn,

    /// <summary>Holds its place until <see cref="BeerEntry.ReservedUntil"/> (FR-299).</summary>
    PendingPayment,

    Expired,
}
