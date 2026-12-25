using MassTransit;

namespace BirraPoint.Organization.Entries.Jobs;

/// <summary>Background message: email the brewer the beers of one registration form (FR-244). Ids only.</summary>
[EntityName("organization.send-entry-confirmation")]
[MessageUrn("birrapoint:organization.send-entry-confirmation:v1")]
internal sealed record SendEntryConfirmation(Guid ParticipantId, Guid SubmissionId);
