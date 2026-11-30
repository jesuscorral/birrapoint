using BirraPoint.Common.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Persistence;

internal sealed class JudgingDbContextDesignTimeFactory : DesignTimeDbContextFactory<JudgingDbContext>
{
    protected override JudgingDbContext Create(DbContextOptions<JudgingDbContext> options) => new(options);
}
