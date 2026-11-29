using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared.Dtos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.TastingOrder.GetTableSamples;

/// <summary>GET /me/tables/{tableId}/samples (contracts/rest-api.md §Judge workspace). Returns
/// null when the caller is not an active member of this table — the endpoint maps that to a
/// plain 404 (never reveals whether the table exists).</summary>
internal sealed record Request(Guid TableId) : IQuery<IReadOnlyList<JudgeSampleDto>?>;
