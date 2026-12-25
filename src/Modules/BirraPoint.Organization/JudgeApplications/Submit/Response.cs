using BirraPoint.Organization.Domain;

namespace BirraPoint.Organization.JudgeApplications.Submit;

internal sealed record Response(Guid Id, JudgeApplicationStatus Status);
