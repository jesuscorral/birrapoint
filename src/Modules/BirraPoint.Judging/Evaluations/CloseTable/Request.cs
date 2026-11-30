using BirraPoint.Common.Modules;

namespace BirraPoint.Judging.Evaluations.CloseTable;

/// <summary>POST /me/tables/{tableId}/close (contracts/rest-api.md §Judge workspace,
/// FR-033/FR-042). Returns null when the caller is not an active member of this table — the
/// endpoint maps that to a plain 404, same convention as the Submit and FixOrder slices.</summary>
internal sealed record Request(Guid TableId) : ICommand<Response?>;
