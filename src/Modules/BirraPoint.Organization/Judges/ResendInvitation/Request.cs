using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Judges.ResendInvitation;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, Guid JudgeId) : ICommand<Response?>;
