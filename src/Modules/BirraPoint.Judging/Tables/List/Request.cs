using BirraPoint.Common.Modules;
using BirraPoint.Judging.Tables.Shared.Dtos;

namespace BirraPoint.Judging.Tables.List;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<IReadOnlyList<TableDto>?>;
