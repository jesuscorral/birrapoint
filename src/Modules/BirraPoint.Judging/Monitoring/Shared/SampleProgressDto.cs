namespace BirraPoint.Judging.Monitoring.Shared;

/// <summary>A beer of a table with how many of its active judges have evaluated it (FR-382). Blind code and style only
/// (FR-389).</summary>
internal sealed record SampleProgressDto(
    Guid BeerEntryId, string BlindCode, string StyleCode, string StyleName, int? SequenceOrder,
    int Completed, int Expected, bool HasOpenDiscrepancy);
