using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class JudgeConfiguration : IEntityTypeConfiguration<Judge>
{
    public void Configure(EntityTypeBuilder<Judge> builder)
    {
        builder.Property(j => j.Email).HasMaxLength(320);
        builder.Property(j => j.KeycloakUserId).HasMaxLength(255);
        builder.Property(j => j.DisplayName).HasMaxLength(200);
        builder.Property(j => j.BjcpRank).HasMaxLength(100);
        builder.Property(j => j.BjcpId).HasMaxLength(50);
        builder.Property(j => j.PreferredCategory).HasMaxLength(200);
        builder.Property(j => j.Preferences).HasMaxLength(2000);
        builder.HasAllergies(j => j.Allergies);

        builder.HasIndex(j => new { j.CompetitionId, j.Email }).IsUnique();
        builder.HasIndex(j => new { j.CompetitionId, j.KeycloakUserId }).IsUnique().HasFilter("\"KeycloakUserId\" IS NOT NULL");

        builder.HasOne<Competition>()
            .WithMany()
            .HasForeignKey(j => j.CompetitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
