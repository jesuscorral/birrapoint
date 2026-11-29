using BirraPoint.Common.Modules;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Evaluations.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.GetMyDiscrepancies;

/// <summary>GET /me/tables/{tableId}/discrepancies (contracts/rest-api.md §Judge workspace).
/// Returns null when the caller is not an active member of this table.</summary>
internal sealed record Request(Guid TableId) : IQuery<IReadOnlyList<DiscrepancyView>?>;
