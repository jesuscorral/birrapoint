using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.GetMine;

/// <summary>One of the caller's beers with what editing it needs (FR-263). Null when the account has no such beer.</summary>
internal sealed record Request(Guid EntryId) : IQuery<Response?>;
