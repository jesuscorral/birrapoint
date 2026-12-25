using MassTransit;

namespace BirraPoint.Contracts.Organization.IntegrationEvents;

/// <summary>Published by Organization when linking an account, or changing a participant's account or address, may have
/// changed which beers a judge owns (FR-248). Identifiers only: receivers recompute from current state.</summary>
[EntityName("organization.judge-ownership-changed")]
[MessageUrn("birrapoint:organization.judge-ownership-changed:v1")]
public sealed record JudgeOwnershipChanged(Guid CompetitionId, Guid JudgeId);
