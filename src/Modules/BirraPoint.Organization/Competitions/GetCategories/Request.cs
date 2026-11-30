using BirraPoint.Common.Modules;
using BirraPoint.Organization.Competitions.Shared.Dtos;

namespace BirraPoint.Organization.Competitions.GetCategories;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<CompetitionCategoriesDto?>;
