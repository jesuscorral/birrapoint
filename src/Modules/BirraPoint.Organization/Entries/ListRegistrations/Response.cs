using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;

namespace BirraPoint.Organization.Entries.ListRegistrations;

internal sealed record Response(
    Guid Id,
    string BlindCode,
    string BrewerName,
    string BrewerEmail,
    string? BeerName,
    string? CategoryName,
    string StyleCode,
    string StyleName,
    BeerEntryStatus Status,
    OrganizerPaymentStatus PaymentStatus);
