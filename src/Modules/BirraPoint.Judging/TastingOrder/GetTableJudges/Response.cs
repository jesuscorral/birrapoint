using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetTableJudges;

/// <summary>GET /me/tables/{tableId}/judges — the table's other active judges, informational only
/// (no editing capability hangs off this). BjcpRank is free text from the judge-roster import
/// (US14/FR-057), null for a judge created via the plain email-list flow.</summary>
internal sealed record Response(string DisplayName, string? BjcpRank);
