namespace BirraPoint.Organization.Judges.Notify;

internal sealed record NotifiedJudgeDto(Guid Id, string Email);

internal sealed record Response(IReadOnlyList<NotifiedJudgeDto> Queued);
