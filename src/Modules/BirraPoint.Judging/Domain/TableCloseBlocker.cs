using BirraPoint.Judging.Errors;

namespace BirraPoint.Judging.Domain;

/// <summary>One reason a table cannot close (FR-032, FR-033) and the samples it concerns, by blind code; empty when it
/// concerns none in particular.</summary>
internal sealed record TableCloseBlocker(JudgingError Error, IReadOnlyList<string> BlindCodes)
{
    /// <summary>The error the close command answers with (contracts/rest-api.md §Error catalog).</summary>
    public JudgingException ToException() => Error switch
    {
        JudgingError.EvaluationsIncomplete => new JudgingException(
            Error,
            "Not every active judge has submitted every sample at this table.",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["missing"] = BlindCodes }),
        JudgingError.DiscrepancyOpen => new JudgingException(
            Error,
            "This table has unresolved discrepancy alerts.",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["blindCodes"] = BlindCodes }),
        _ => new JudgingException(Error, "This table cannot be closed yet."),
    };
}
