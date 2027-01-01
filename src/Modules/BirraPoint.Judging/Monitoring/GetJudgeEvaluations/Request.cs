using BirraPoint.Common.Modules;

namespace BirraPoint.Judging.Monitoring.GetJudgeEvaluations;

/// <summary>GET /competitions/{id}/tables/{tableId}/judges/{judgeId}/evaluations (FR-385): what one judge wrote at one table,
/// read-only. Null, a plain 404, when the table is not of a competition of the caller or the judge never sat at it (FR-390).</summary>
internal sealed record Request(Guid CompetitionId, Guid TableId, Guid JudgeId) : IQuery<Response?>;
