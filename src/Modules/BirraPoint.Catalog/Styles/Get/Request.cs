using BirraPoint.Common.Modules;

namespace BirraPoint.Catalog.Styles.Get;

/// <summary>GET /styles/{code} (contracts/rest-api.md, Catalog, FR-049). Returns null when
/// no BjcpStyle matches; the endpoint maps that to a plain 404.</summary>
internal sealed record Request(string Code) : IQuery<Response?>;
