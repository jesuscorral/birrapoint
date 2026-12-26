using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.ListMine;

/// <summary>The caller's beers by competition (FR-262).</summary>
internal sealed record Request : IQuery<IReadOnlyList<Response>>;
