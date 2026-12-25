using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class BrewerProfileConfiguration : IEntityTypeConfiguration<BrewerProfile>
{
    public void Configure(EntityTypeBuilder<BrewerProfile> builder)
    {
        builder.Property(p => p.KeycloakUserId).HasMaxLength(255);
        builder.Property(p => p.FullName).HasMaxLength(EntryRules.FullNameMaxLength);
        builder.Property(p => p.AcceMemberNumber).HasMaxLength(EntryRules.AcceMemberNumberMaxLength);
        builder.Property(p => p.Phone).HasMaxLength(EntryRules.PhoneMaxLength);

        builder.HasIndex(p => p.KeycloakUserId).IsUnique();
    }
}
