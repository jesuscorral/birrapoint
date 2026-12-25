using MassTransit;

namespace BirraPoint.Organization.JudgeApplications.Jobs;

/// <summary>Background message: email the applicant the decision taken at <paramref name="DecidedAt"/>; a later decision
/// turns it into a no-op (FR-222). Ids only.</summary>
[EntityName("organization.send-application-decision")]
[MessageUrn("birrapoint:organization.send-application-decision:v1")]
internal sealed record SendApplicationDecision(Guid ApplicationId, DateTimeOffset DecidedAt);
