using BirraPoint.Judging.Evaluations.Shared.Dtos;

namespace BirraPoint.Judging.Evaluations.Adjust;

internal sealed record Response(Guid EvaluationId, string Status, int Total, DiscrepancyView? Discrepancy);
