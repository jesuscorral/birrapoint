using BirraPoint.Common.Modules;

namespace BirraPoint.Judging.Evaluations.GetCloseReadiness;

/// <summary>GET /me/tables/{tableId}/close-readiness (contracts/rest-api.md §Judge workspace, FR-176).
/// Returns null when the caller is not an active member of this table.</summary>
internal sealed record Request(Guid TableId) : IQuery<Response?>;
