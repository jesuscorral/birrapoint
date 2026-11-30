namespace BirraPoint.Judging.Evaluations.Correct;

internal sealed record Response(Guid EvaluationId, int Total, decimal ConsolidatedMean);
