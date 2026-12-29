using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.ListRegistrations;

/// <summary>Every entry of a competition for its organizer (FR-338). Null when not found or not owned.</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<IReadOnlyList<Response>?>;
