using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>A judge was registered and needs a Keycloak account (FR-140); handled in the same unit of work, before the commit.</summary>
internal sealed record JudgeAccountRequested(Guid CompetitionId, Guid JudgeId) : IDomainEvent;

/// <summary>A judge the competition already had was linked to their account (FR-248).</summary>
internal sealed record JudgeAccountLinked(Guid CompetitionId, Guid JudgeId) : IDomainEvent;

/// <summary>An invitation email was queued for sending, by Notify or a resend (FR-140).</summary>
internal sealed record InvitationSendQueued(Guid CompetitionId, Guid JudgeId, DateTimeOffset QueuedAt) : IDomainEvent;

/// <summary>The organizer accepted or rejected an application, or changed that decision (FR-222).</summary>
internal sealed record JudgeApplicationDecided(Guid ApplicationId, DateTimeOffset DecidedAt) : IDomainEvent;
