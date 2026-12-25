using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.JudgeApplications.GetForm;

internal sealed record Response(
    string CompetitionName,
    RegistrationState RegistrationState,
    bool CanApply,
    ProfileResponse Profile,
    ApplicationResponse? Application);

internal sealed record ProfileResponse(string? BjcpRank, string? BjcpId, string? PreferredCategory, string? Preferences);

internal sealed record ApplicationResponse(
    Guid Id, JudgeApplicationStatus Status, bool SelectionClosed, DateTimeOffset SubmittedAt, DateTimeOffset? DecidedAt);
