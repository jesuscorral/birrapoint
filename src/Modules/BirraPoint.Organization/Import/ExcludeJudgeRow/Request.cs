using BirraPoint.Common.Modules;
using BirraPoint.Organization.Import.Shared.Dtos;

namespace BirraPoint.Organization.Import.ExcludeJudgeRow;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, Guid ImportId, int RowNumber) : ICommand<JudgeImportRowDto?>;
