using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.JudgeApplications.ListMine;

internal sealed record Request : IQuery<IReadOnlyList<Response>>;
