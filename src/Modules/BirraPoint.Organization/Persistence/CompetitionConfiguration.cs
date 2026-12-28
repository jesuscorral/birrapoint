using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class CompetitionConfiguration : IEntityTypeConfiguration<Competition>
{
    public void Configure(EntityTypeBuilder<Competition> builder)
    {
        builder.Property(c => c.Name).HasMaxLength(200);
        builder.Property(c => c.Venue).HasMaxLength(200);
        builder.Property(c => c.Description).HasMaxLength(2000);
        builder.Property(c => c.LogoUrl).HasMaxLength(500);
        builder.Property(c => c.Slug).HasMaxLength(100);
        builder.HasIndex(c => c.Slug).IsUnique();
        builder.Property(c => c.CreatedByUserId).HasMaxLength(255);
        builder.Property(c => c.State).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<Organizer>()
            .WithMany()
            .HasForeignKey(c => c.OrganizerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Competitions_EndDate", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint(
                "CK_Competitions_RegistrationWindow",
                "\"StartRegistration\" IS NULL OR \"EndRegistration\" IS NULL OR \"EndRegistration\" >= \"StartRegistration\"");
            t.HasCheckConstraint("CK_Competitions_EntryLimit", "\"EntryLimit\" IS NULL OR \"EntryLimit\" > 0");
            t.HasCheckConstraint(
                "CK_Competitions_PricePerBeerCents", "\"PricePerBeerCents\" IS NULL OR \"PricePerBeerCents\" BETWEEN 50 AND 50000");
            t.HasCheckConstraint("CK_Competitions_Slug", "\"State\" = 'Draft' OR \"Slug\" IS NOT NULL");
        });
    }
}
