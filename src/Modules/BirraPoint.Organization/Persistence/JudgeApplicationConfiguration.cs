using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class JudgeApplicationConfiguration : IEntityTypeConfiguration<JudgeApplication>
{
    public void Configure(EntityTypeBuilder<JudgeApplication> builder)
    {
        builder.Property(a => a.KeycloakUserId).HasMaxLength(255);
        builder.Property(a => a.Email).HasMaxLength(320);
        builder.Property(a => a.DisplayName).HasMaxLength(200);
        builder.Property(a => a.BjcpRank).HasMaxLength(100);
        builder.Property(a => a.BjcpId).HasMaxLength(50);
        builder.Property(a => a.PreferredCategory).HasMaxLength(200);
        builder.Property(a => a.Preferences).HasMaxLength(2000);
        builder.HasAllergies(a => a.Allergies);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);

        // FR-217: one application per account and competition.
        builder.HasIndex(a => new { a.CompetitionId, a.KeycloakUserId }).IsUnique();
        builder.HasIndex(a => a.KeycloakUserId);

        builder.HasOne<Competition>()
            .WithMany()
            .HasForeignKey(a => a.CompetitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
