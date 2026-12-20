using BirraPoint.Common.Persistence;
using BirraPoint.Publication.Domain;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Persistence;

/// <summary>The <c>publication</c> schema: generated score sheets and results archives (FR-076-FR-080) and the state of the
/// results pipeline and of each result email (FR-137). <c>CompetitionId</c>, <c>ParticipantId</c> and <c>BeerEntryId</c> are
/// plain ids of Organization's data, never foreign keys (FR-093).</summary>
internal sealed class PublicationDbContext(DbContextOptions<PublicationDbContext> options, SharedTransaction? sharedTransaction = null)
    : BirraPointDbContext(options, DbSchemas.Publication, sharedTransaction)
{
    public DbSet<GeneratedScoreSheet> GeneratedScoreSheets => Set<GeneratedScoreSheet>();

    public DbSet<ResultsArchive> ResultsArchives => Set<ResultsArchive>();

    public DbSet<ResultsPipeline> ResultsPipelines => Set<ResultsPipeline>();

    public DbSet<ResultEmailDelivery> ResultEmailDeliveries => Set<ResultEmailDelivery>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ApplyConfigurationsOf(modelBuilder, "BirraPoint.Publication.Persistence");
    }
}
