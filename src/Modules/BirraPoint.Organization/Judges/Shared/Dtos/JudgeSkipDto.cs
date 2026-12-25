namespace BirraPoint.Organization.Judges.Shared.Dtos;

/// <summary>Reason is one of "duplicate-in-list" | "already-registered" | "has-application" (contracts/rest-api.md §Judges).</summary>
internal sealed record JudgeSkipDto(string Email, string Reason);
