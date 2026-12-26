using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class JudgeProfileConfiguration : IEntityTypeConfiguration<JudgeProfile>
{
    public void Configure(EntityTypeBuilder<JudgeProfile> builder)
    {
        builder.Property(p => p.KeycloakUserId).HasMaxLength(255);
        builder.Property(p => p.BjcpRank).HasMaxLength(100);
        builder.Property(p => p.BjcpId).HasMaxLength(50);
        builder.Property(p => p.PreferredCategory).HasMaxLength(200);
        builder.Property(p => p.Preferences).HasMaxLength(2000);
        builder.HasAllergies(p => p.Allergies);

        builder.HasIndex(p => p.KeycloakUserId).IsUnique();
    }
}
