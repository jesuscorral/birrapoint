using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Judges.Shared.Dtos;

namespace BirraPoint.Organization.JudgeApplications.GetForm;

internal sealed record Response(
    string CompetitionName,
    RegistrationState RegistrationState,
    bool CanApply,
    ProfileResponse Profile,
    string AllergiesConsentVersion,
    ApplicationResponse? Application);

internal sealed record ProfileResponse(string? BjcpRank, string? BjcpId, string? PreferredCategory, string? Preferences, AllergiesDto? Allergies);

internal sealed record ApplicationResponse(
    Guid Id, JudgeApplicationStatus Status, bool SelectionClosed, DateTimeOffset SubmittedAt, DateTimeOffset? DecidedAt);
