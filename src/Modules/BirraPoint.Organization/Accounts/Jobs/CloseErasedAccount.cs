using MassTransit;

namespace BirraPoint.Organization.Accounts.Jobs;

/// <summary>Background message: close the Keycloak account of an erasure and, later, forget its id (FR-352, FR-353). It
/// carries the erasure and never the account.</summary>
[EntityName("organization.close-erased-account")]
[MessageUrn("birrapoint:organization.close-erased-account:v1")]
internal sealed record CloseErasedAccount(Guid ErasureId);
