using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class ParticipantConfiguration : IEntityTypeConfiguration<Participant>
{
    public void Configure(EntityTypeBuilder<Participant> builder)
    {
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.Email).HasMaxLength(320);
        builder.Property(p => p.AcceMemberNumber).HasMaxLength(50);
        builder.Property(p => p.Phone).HasMaxLength(30);

        builder.Property(p => p.KeycloakUserId).HasMaxLength(255);
        builder.Property(p => p.ConsentVersion).HasMaxLength(20);

        builder.HasIndex(p => new { p.CompetitionId, p.Email }).IsUnique();

        // One participant per account and competition (FR-247); imported ones have no account, and nulls never clash.
        builder.HasIndex(p => new { p.CompetitionId, p.KeycloakUserId }).IsUnique();

        builder.HasOne<Competition>()
            .WithMany()
            .HasForeignKey(p => p.CompetitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
