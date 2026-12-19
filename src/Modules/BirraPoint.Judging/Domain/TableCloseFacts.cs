namespace BirraPoint.Judging.Domain;

/// <summary>
/// What a table needs to know to decide whether it can close (FR-032, FR-033), loaded by the handler because it spans other
/// aggregates and Organization's contracts: the table's active judges and samples, the (judge, sample) pairs already
/// submitted, the samples with an open discrepancy and the blind code of every sample; plus the consolidated means the
/// closing announces (FR-042), computed once by the caller.
/// </summary>
internal sealed record TableCloseFacts(
    IReadOnlyCollection<Guid> ActiveJudgeIds,
    IReadOnlyCollection<Guid> SampleBeerEntryIds,
    IReadOnlyCollection<(Guid JudgeId, Guid BeerEntryId)> SubmittedPairs,
    IReadOnlyCollection<Guid> OpenDiscrepancyEntryIds,
    IReadOnlyDictionary<Guid, string> BlindCodeByEntryId,
    IReadOnlyList<ConsolidatedScore>? ConsolidatedScores = null);
