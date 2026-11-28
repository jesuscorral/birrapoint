using BirraPoint.Catalog.Integration;
using BirraPoint.Catalog.Persistence;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Catalog;

public static class CatalogModule
{
    /// <summary>Registers the module's public contract implementations (scoped: they use the module's scoped context).</summary>
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddBirraPointDbContext<CatalogDbContext>();
        services.AddScoped<IStyleCatalog, StyleCatalog>();
        return services;
    }
}
