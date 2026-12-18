using BuildingBlocks.Messaging;
using MassTransit;

namespace BirraPoint.Contracts.Organization.IntegrationEvents;

/// <summary>Published by Organization in the transaction that finalizes a competition (FR-036, FR-076).
/// Identifiers only (FR-085); receivers read the current state themselves.</summary>
[IntegrationEvent("organization.competition-finalized", 1)]
[EntityName("organization.competition-finalized")]
[MessageUrn("birrapoint:organization.competition-finalized:v1")]
public sealed record CompetitionFinalized(Guid CompetitionId);
