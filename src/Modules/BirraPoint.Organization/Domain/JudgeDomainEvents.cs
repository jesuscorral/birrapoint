using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>The organizer accepted or rejected an application, or changed that decision (FR-222).</summary>
internal sealed record JudgeApplicationDecided(Guid ApplicationId, DateTimeOffset DecidedAt) : IDomainEvent;
