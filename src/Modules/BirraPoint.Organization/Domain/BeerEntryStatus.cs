namespace BirraPoint.Organization.Domain;

/// <summary>State of an entry (ADR-0052). Only free registrations and imports exist so far.</summary>
internal enum BeerEntryStatus
{
    Registered,
    Withdrawn,
}
