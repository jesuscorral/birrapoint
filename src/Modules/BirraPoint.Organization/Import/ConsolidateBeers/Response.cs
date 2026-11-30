namespace BirraPoint.Organization.Import.ConsolidateBeers;

internal sealed record ConsolidatedEntryDto(Guid Id, string BlindCode, string StyleCode);

internal sealed record Response(int Imported, int Excluded, IReadOnlyList<ConsolidatedEntryDto> Entries);
