namespace BirraPoint.Organization.Domain;

/// <summary>A category and style that registered beers hold.</summary>
internal sealed record CategoryStyleUse(Guid CategoryId, string StyleCode);
