namespace BirraPoint.Judging.Monitoring.GetProgress;

/// <summary>Per-table snapshot. Completed/expected/percent use the exact same formula as
/// SubmitEvaluation.ComputeTableProgressAsync so this fetched row and a live-updated one via
/// EvaluationCompleted never disagree.</summary>
internal sealed record Response(Guid TableId, string Name, string State, int Completed, int Expected, int Percent);
