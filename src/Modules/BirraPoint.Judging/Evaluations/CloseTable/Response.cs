using BirraPoint.Judging.Domain;

namespace BirraPoint.Judging.Evaluations.CloseTable;

/// <summary>FR-042's per-sample consolidated scores, `{ blindCode, mean }` like the organizer-group TableClosed payload in
/// contracts/signalr-hub.md.</summary>
internal sealed record Response(IReadOnlyList<ConsolidatedScore> ConsolidatedScores);
