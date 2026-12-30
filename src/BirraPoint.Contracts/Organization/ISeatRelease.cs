namespace BirraPoint.Contracts.Organization;

/// <summary>Port owned by Organization, implemented by Judging: takes a person who erased their data off the tables of a
/// competition that has not reached the evaluation (FR-356). It writes in the caller's transaction. The caller holds the
/// rows of the judge and the beers, so no table being saved can seat them again.</summary>
public interface ISeatRelease
{
    Task ReleaseAsync(
        Guid competitionId, Guid? judgeId, IReadOnlyCollection<Guid> beerEntryIds, CancellationToken cancellationToken = default);
}
