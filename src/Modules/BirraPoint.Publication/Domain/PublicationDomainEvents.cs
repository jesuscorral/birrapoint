using BirraPoint.Common.Domain;

namespace BirraPoint.Publication.Domain;

/// <summary>The organizer asked to send a failed result email again (FR-137); handled in the same unit of work, before the
/// commit, which stages the send message in the outbox.</summary>
internal sealed record ResultEmailRetryRequested(Guid CompetitionId, Guid ParticipantId) : IDomainEvent;
