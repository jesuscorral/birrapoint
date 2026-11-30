using BirraPoint.Common.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Persistence;

internal sealed class OrganizationDbContextDesignTimeFactory : DesignTimeDbContextFactory<OrganizationDbContext>
{
    protected override OrganizationDbContext Create(DbContextOptions<OrganizationDbContext> options) => new(options);
}
