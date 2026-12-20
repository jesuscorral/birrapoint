using BirraPoint.Publication.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Publication.Persistence;

internal sealed class ResultsPipelineConfiguration : IEntityTypeConfiguration<ResultsPipeline>
{
    public void Configure(EntityTypeBuilder<ResultsPipeline> builder)
    {
        // One row per competition; the creating consumer relies on the key to stay a no-op when a second finalized
        // message with another id arrives (FR-136).
        builder.HasKey(p => p.CompetitionId);
        builder.Property(p => p.CompetitionId).ValueGeneratedNever();
        builder.Property(p => p.SheetsStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.ArchiveStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.PendingRefreshEntryIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'");
    }
}
