namespace BirraPoint.Contracts.Organization;

/// <summary>Port owned by Organization, implemented by Publication: the results of finished competitions, when one of
/// their people erases their data.</summary>
public interface IStoredResults
{
    /// <summary>Those of the given finished competitions whose results are still being produced or sent (FR-355). One where
    /// something failed for good is not among them.</summary>
    Task<IReadOnlySet<Guid>> GetInProgressAsync(
        IReadOnlyCollection<Guid> competitionIds, CancellationToken cancellationToken = default);

    /// <summary>Removes, in the caller's transaction, the deliveries to the participant and the documents that name the
    /// judge, which are made again afterwards without the name and without emailing anybody (FR-359).</summary>
    Task ForgetAsync(
        Guid competitionId, Guid? judgeId, Guid? participantId, CancellationToken cancellationToken = default);
}
