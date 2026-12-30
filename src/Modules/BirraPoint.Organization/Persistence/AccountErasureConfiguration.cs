using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class AccountErasureConfiguration : IEntityTypeConfiguration<AccountErasure>
{
    public void Configure(EntityTypeBuilder<AccountErasure> builder)
    {
        builder.Property(e => e.KeycloakUserId).HasMaxLength(255);
        builder.Ignore(e => e.Actor);

        // Not unique: an account that stays can be erased more than once.
        builder.HasIndex(e => e.KeycloakUserId);
    }
}
