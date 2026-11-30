namespace BirraPoint.Judging.Evaluations.CloseTable;

/// <summary>Wire shape for FR-042's per-sample consolidated score — matches the organizer-group
/// TableClosed payload in contracts/signalr-hub.md (`{ blindCode, mean }`).</summary>
internal sealed record ConsolidatedScoreDto(string BlindCode, decimal Mean);

internal sealed record Response(IReadOnlyList<ConsolidatedScoreDto> ConsolidatedScores);
