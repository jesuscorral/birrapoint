using BuildingBlocks.Messaging;
using MassTransit;

namespace BirraPoint.Contracts.Organization.IntegrationEvents;

/// <summary>Published by Organization in the transaction that corrects a judge's email (FR-082). Carries no
/// email: receivers recompute from current state (FR-085).</summary>
[IntegrationEvent("organization.judge-email-changed", 1)]
[EntityName("organization.judge-email-changed")]
[MessageUrn("birrapoint:organization.judge-email-changed:v1")]
public sealed record JudgeEmailChanged(Guid CompetitionId, Guid JudgeId);
