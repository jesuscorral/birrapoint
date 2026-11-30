using BirraPoint.Organization.Judges.Shared.Dtos;

namespace BirraPoint.Organization.Judges.Register;

internal sealed record CreatedJudgeDto(Guid Id, string Email);

internal sealed record Response(IReadOnlyList<CreatedJudgeDto> Created, IReadOnlyList<JudgeSkipDto> Skipped);
