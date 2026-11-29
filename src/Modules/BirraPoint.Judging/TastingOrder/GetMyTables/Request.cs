using BirraPoint.Common.Modules;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetMyTables;

/// <summary>GET /me/tables (contracts/rest-api.md §Judge workspace) — every table the caller is
/// actively assigned to, across every competition that has left Draft (FR-020/US6).</summary>
internal sealed record Request : IQuery<IReadOnlyList<Response>>;
