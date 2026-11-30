namespace BirraPoint.Organization.Competitions.ListEntries;

internal sealed record EntryDto(
    Guid Id,
    string BlindCode,
    string StyleCode,
    string StyleName,
    decimal? AbvLow,
    decimal? AbvHigh,
    decimal AbvPercent,
    string? BeerName,
    bool NotValidForBos,
    Guid? TastingTableId,
    string? TastingTableName,
    string? CompetitionCategoryName,
    string? BjcpCategoryNumber,
    string? BjcpCategoryName);
