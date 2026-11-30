using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Organization;

namespace BirraPoint.Organization.Competitions.ChangeState;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid Id, CompetitionState Target)
    : ICommand<Response?>;
