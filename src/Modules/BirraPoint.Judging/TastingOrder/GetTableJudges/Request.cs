using BirraPoint.Common.Modules;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetTableJudges;

/// <summary>GET /me/tables/{tableId}/judges (contracts/rest-api.md §Judge workspace). Returns
/// null when the caller is not an active member of this table — the endpoint maps that to a
/// plain 404 (never reveals whether the table exists), same convention as GetTableSamples.</summary>
internal sealed record Request(Guid TableId) : IQuery<IReadOnlyList<Response>?>;
