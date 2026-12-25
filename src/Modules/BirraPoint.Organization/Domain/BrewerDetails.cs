namespace BirraPoint.Organization.Domain;

/// <summary>What a brewer declares about themself (FR-236), kept on the account and copied to each competition (FR-246).</summary>
internal sealed record BrewerDetails(string FullName, string? AcceMemberNumber, DateOnly? DateOfBirth, string? Phone);
