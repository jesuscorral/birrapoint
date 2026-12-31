using BirraPoint.Common.Modules;

namespace BirraPoint.Judging.Monitoring.GetTableProgress;

/// <summary>GET /competitions/{id}/tables/{tableId}/progress (FR-384): who sent what at one table. Null when the table is not
/// of a competition of the caller, which the endpoint answers with a plain 404 (FR-390).</summary>
internal sealed record Request(Guid CompetitionId, Guid TableId) : IQuery<Response?>;
