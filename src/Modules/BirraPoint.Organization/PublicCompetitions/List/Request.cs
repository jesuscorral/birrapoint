using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.PublicCompetitions.List;

internal sealed record Request : IQuery<IReadOnlyList<Response>>;
