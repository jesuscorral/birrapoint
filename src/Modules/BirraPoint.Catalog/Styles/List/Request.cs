using BirraPoint.Common.Modules;

namespace BirraPoint.Catalog.Styles.List;

internal sealed record Request : IQuery<IReadOnlyList<Response>>;
