using BirraPoint.Publication.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Publication.Persistence;

internal sealed class ResultEmailDeliveryConfiguration : IEntityTypeConfiguration<ResultEmailDelivery>
{
    public void Configure(EntityTypeBuilder<ResultEmailDelivery> builder)
    {
        // One delivery per competition and participant: the archive consumer creates the missing ones, so a replay
        // sends no second round (FR-137, FR-140).
        builder.HasIndex(d => new { d.CompetitionId, d.ParticipantId }).IsUnique();
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.LastError).HasMaxLength(2000);
    }
}
