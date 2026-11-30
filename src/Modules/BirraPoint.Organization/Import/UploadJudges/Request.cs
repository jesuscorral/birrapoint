using BirraPoint.Common.Modules;
using BirraPoint.Organization.Import.Shared.Dtos;
using Microsoft.AspNetCore.Http;

namespace BirraPoint.Organization.Import.UploadJudges;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, IFormFile File) : ICommand<JudgeImportBatchDto?>;
