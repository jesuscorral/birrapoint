using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Competitions.List;

internal sealed record Request : IQuery<IReadOnlyList<CompetitionSummaryDto>>;
