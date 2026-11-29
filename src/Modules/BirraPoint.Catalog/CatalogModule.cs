using BirraPoint.Catalog.Integration;
using BirraPoint.Catalog.Persistence;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Catalog;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Catalog;

/// <summary>The Catalog module: the read-only BJCP 2021 styles catalog (FR-049) and its public contract implementation.</summary>
public sealed class CatalogModule : IModule
{
    /// <summary>Registers the module's data context and its public contract implementations (scoped: they use the
    /// module's scoped context).</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddBirraPointDbContext<CatalogDbContext>();
        services.AddScoped<IStyleCatalog, StyleCatalog>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Styles.Setup.MapEndpoints(endpoints);
    }
}
