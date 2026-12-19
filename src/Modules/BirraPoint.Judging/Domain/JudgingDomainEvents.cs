using BirraPoint.Common.Domain;

namespace BirraPoint.Judging.Domain;

/// <summary>Judges were added to or taken off a table by an organizer edit (FR-017, FR-018).</summary>
internal sealed record TableJudgesChangedEvent(
    Guid CompetitionId, Guid TableId, IReadOnlyList<Guid> AddedJudgeIds, IReadOnlyList<Guid> RemovedJudgeIds) : IDomainEvent;

/// <summary>A judge fixed the tasting order (FR-020); <paramref name="OrderedBeerEntryIds"/> is the sequence.</summary>
internal sealed record TableOrderFixed(
    Guid CompetitionId, Guid TableId, Guid FixedByJudgeId, IReadOnlyList<Guid> OrderedBeerEntryIds) : IDomainEvent;

/// <summary>The consolidated mean of one sample, by blind code (FR-042); `{ blindCode, mean }` on the wire.</summary>
internal sealed record ConsolidatedScore(string BlindCode, decimal Mean);

/// <summary>A table closed (FR-033); <paramref name="ConsolidatedScores"/> are the means computed once when closing, for the
/// response and the organizers' push alike (FR-042).</summary>
internal sealed record TableClosed(Guid CompetitionId, Guid TableId, IReadOnlyList<ConsolidatedScore> ConsolidatedScores) : IDomainEvent;

/// <summary>A judge was removed from a table during evaluation (FR-039).</summary>
internal sealed record JudgeRemoved(Guid CompetitionId, Guid TableId, Guid JudgeId) : IDomainEvent;

/// <summary>A judge submitted an evaluation (FR-029).</summary>
internal sealed record EvaluationCompleted(Guid TableId, Guid EvaluationId, Guid BeerEntryId, Guid JudgeId) : IDomainEvent;

/// <summary>The organizer corrected an evaluation (FR-035).</summary>
internal sealed record EvaluationCorrectedEvent(Guid TableId, Guid EvaluationId, Guid BeerEntryId) : IDomainEvent;

/// <summary>A sample has (or keeps) an open discrepancy involving these judges (FR-031).</summary>
internal sealed record DiscrepancyRaised(
    Guid AlertId, Guid TableId, Guid BeerEntryId, IReadOnlyCollection<Guid> InvolvedJudgeIds) : IDomainEvent;

/// <summary>The discrepancy of a sample is resolved (FR-031).</summary>
internal sealed record DiscrepancyResolved(Guid AlertId, Guid TableId, Guid BeerEntryId) : IDomainEvent;
