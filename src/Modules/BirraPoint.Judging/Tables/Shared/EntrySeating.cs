using BirraPoint.Contracts.Organization;
using FluentValidation;
using FluentValidation.Results;

namespace BirraPoint.Judging.Tables.Shared;

internal static class EntrySeating
{
    public const string NotAssignableMessage =
        "One or more beer entries do not belong to this competition or are already assigned to another table.";

    /// <summary>Takes the entries' rows for the rest of the caller's transaction, after the judges' rows, and refuses those
    /// withdrawn since the request was validated, so a withdrawn beer is never seated (FR-273).</summary>
    public static async Task EnsureStillEntriesAsync(
        IEntryDirectory entryDirectory, Guid competitionId, IReadOnlyList<Guid> beerEntryIds, CancellationToken cancellationToken)
    {
        var present = await entryDirectory.LockCompetitionEntriesAsync(competitionId, beerEntryIds, cancellationToken);
        if (beerEntryIds.Any(id => !present.Contains(id)))
        {
            throw new ValidationException([new ValidationFailure("BeerEntryIds", NotAssignableMessage)]);
        }
    }
}
