using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;

namespace BirraPoint.Organization.Domain;

/// <summary>A competition moved to its next state (FR-006); handled in the same unit of work, before the commit (FR-130).</summary>
internal sealed record CompetitionStateChanged(Guid CompetitionId, CompetitionState State) : IDomainEvent;

/// <summary>A competition reached <see cref="CompetitionState.Finalized"/> (FR-036), raised after <see cref="CompetitionStateChanged"/>.</summary>
internal sealed record CompetitionFinalizedEvent(Guid CompetitionId) : IDomainEvent;

/// <summary>A judge's email was corrected (FR-082).</summary>
internal sealed record JudgeEmailChangedEvent(Guid CompetitionId, Guid JudgeId) : IDomainEvent;
