using BirraPoint.Publication.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Publication.Persistence;

internal sealed class GeneratedScoreSheetConfiguration : IEntityTypeConfiguration<GeneratedScoreSheet>
{
    public void Configure(EntityTypeBuilder<GeneratedScoreSheet> builder)
    {
        // Upsert-by-BeerEntryId lookup key (a job retry must not create duplicate rows).
        builder.HasIndex(s => s.BeerEntryId).IsUnique();
    }
}
