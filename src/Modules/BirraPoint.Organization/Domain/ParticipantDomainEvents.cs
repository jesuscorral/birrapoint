using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>A registration form was accepted (FR-244).</summary>
internal sealed record BeerEntriesRegistered(Guid ParticipantId, Guid SubmissionId) : IDomainEvent;

/// <summary>A participant was linked to an account or changed address, so judges may own other beers than before
/// (FR-248). Stays inside the module: the account and address are not published.</summary>
internal sealed record ParticipantOwnershipChanged(Guid CompetitionId, string? KeycloakUserId, string Email) : IDomainEvent;
