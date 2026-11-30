using BirraPoint.Common.Modules;

namespace BirraPoint.Judging.Monitoring.GetProgress;

/// <summary>GET /competitions/{id}/progress (contracts/rest-api.md §Monitoring &amp; audit):
/// initial dashboard state, deltas afterwards arrive via the EvaluationCompleted SignalR event.
/// Returns null when not found or not owned by the caller — the endpoint maps that to a plain 404
/// (same convention as the other organizer reads).</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<IReadOnlyList<Response>?>;
