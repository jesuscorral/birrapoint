using MassTransit;

namespace BirraPoint.Organization.Judges.Jobs;

/// <summary>Background message: create (or reuse) the judge's Keycloak account, without sending an email (R-20, FR-140). Ids only.</summary>
[EntityName("organization.provision-judge-account")]
[MessageUrn("birrapoint:organization.provision-judge-account:v1")]
internal sealed record ProvisionJudgeAccount(Guid JudgeId);

/// <summary>Background message: send the judge's invitation email; consumed only while the invitation's send is queued
/// (FR-140, FR-141). Ids only.</summary>
[EntityName("organization.send-invitation")]
[MessageUrn("birrapoint:organization.send-invitation:v1")]
internal sealed record SendInvitation(Guid CompetitionId, Guid JudgeId);
