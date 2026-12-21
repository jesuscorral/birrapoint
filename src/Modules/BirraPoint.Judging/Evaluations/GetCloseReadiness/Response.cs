namespace BirraPoint.Judging.Evaluations.GetCloseReadiness;

/// <summary>Whether the table can close now and, if not, every reason. Judge-facing: blind codes only, no entrant fields and
/// no judge identity (FR-019, FR-177).</summary>
internal sealed record Response(bool CanClose, IReadOnlyList<Reason> Reasons);

/// <summary><paramref name="Code"/> is the last segment of the URN the close command would answer with.</summary>
internal sealed record Reason(string Code, IReadOnlyList<string> BlindCodes);
