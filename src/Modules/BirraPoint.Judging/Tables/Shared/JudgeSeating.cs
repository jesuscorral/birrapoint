using BirraPoint.Contracts.Organization;
using FluentValidation;
using FluentValidation.Results;

namespace BirraPoint.Judging.Tables.Shared;

internal static class JudgeSeating
{
    public const string NotJudgesMessage = "One or more judges do not belong to this competition.";

    /// <summary>Takes the judges' rows for the rest of the caller's transaction and refuses those rejected since the
    /// request was validated, so a rejected judge never stays seated (FR-221).</summary>
    public static async Task EnsureStillJudgesAsync(
        IJudgeDirectory judgeDirectory, Guid competitionId, IReadOnlyList<Guid> judgeIds, CancellationToken cancellationToken)
    {
        var present = await judgeDirectory.LockCompetitionJudgesAsync(competitionId, judgeIds, cancellationToken);
        if (judgeIds.Any(id => !present.Contains(id)))
        {
            throw new ValidationException([new ValidationFailure("JudgeIds", NotJudgesMessage)]);
        }
    }
}
