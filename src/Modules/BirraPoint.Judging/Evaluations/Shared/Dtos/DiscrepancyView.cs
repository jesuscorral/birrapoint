namespace BirraPoint.Judging.Evaluations.Shared.Dtos;

/// <summary>contracts/rest-api.md §Judge workspace `{ alertId, blindCode, totals: [...] }`.</summary>
internal sealed record DiscrepancyView(Guid AlertId, string BlindCode, IReadOnlyList<DiscrepancyTotalDto> Totals);
