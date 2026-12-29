using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>A registration form was accepted (FR-244).</summary>
internal sealed record BeerEntriesRegistered(Guid ParticipantId, Guid SubmissionId) : IDomainEvent;
