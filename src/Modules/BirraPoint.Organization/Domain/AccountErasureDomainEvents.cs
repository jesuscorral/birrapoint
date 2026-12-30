using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>A person erased their data and their account is still to be closed (FR-352).</summary>
internal sealed record AccountErased(Guid ErasureId) : IDomainEvent;
