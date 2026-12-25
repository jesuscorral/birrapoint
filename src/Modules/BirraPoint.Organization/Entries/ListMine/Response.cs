using BirraPoint.Organization.Entries.Shared;

namespace BirraPoint.Organization.Entries.ListMine;

internal sealed record Response(
    Guid CompetitionId, string CompetitionName, string CompetitionSlug, bool CanAdd, IReadOnlyList<EntryResponse> Entries);
