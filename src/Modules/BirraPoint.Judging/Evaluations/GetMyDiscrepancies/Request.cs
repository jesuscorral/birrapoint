using BirraPoint.Common.Modules;
using BirraPoint.Judging.Evaluations.Shared.Dtos;

namespace BirraPoint.Judging.Evaluations.GetMyDiscrepancies;

/// <summary>GET /me/tables/{tableId}/discrepancies (contracts/rest-api.md §Judge workspace).
/// Returns null when the caller is not an active member of this table.</summary>
internal sealed record Request(Guid TableId) : IQuery<IReadOnlyList<DiscrepancyView>?>;
