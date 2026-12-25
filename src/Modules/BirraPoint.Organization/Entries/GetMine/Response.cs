using BirraPoint.Organization.Entries.Shared;

namespace BirraPoint.Organization.Entries.GetMine;

internal sealed record Response(
    string CompetitionName,
    string CompetitionSlug,
    EntryResponse Entry,
    Guid? CategoryId,
    IReadOnlyList<CategoryResponse> Categories,
    LimitsResponse Limits);
