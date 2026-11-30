namespace BirraPoint.Organization.Competitions.Shared.Dtos;

internal sealed record CompetitionCategoryDto(Guid Id, string Name, int DisplayOrder, IReadOnlyList<string> StyleCodes);
