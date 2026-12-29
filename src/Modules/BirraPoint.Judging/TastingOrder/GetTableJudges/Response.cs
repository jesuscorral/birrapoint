namespace BirraPoint.Judging.TastingOrder.GetTableJudges;

/// <summary>GET /me/tables/{tableId}/judges — the table's other active judges, informational only
/// (no editing capability hangs off this). BjcpRank is free text from the judge's
/// application, null when they left it empty.</summary>
internal sealed record Response(string DisplayName, string? BjcpRank);
