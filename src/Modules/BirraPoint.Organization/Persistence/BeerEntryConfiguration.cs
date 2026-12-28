using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class BeerEntryConfiguration : IEntityTypeConfiguration<BeerEntry>
{
    public void Configure(EntityTypeBuilder<BeerEntry> builder)
    {
        builder.Property(e => e.BeerName).HasMaxLength(200);
        builder.Property(e => e.StyleCode).HasMaxLength(20);
        builder.Property(e => e.BlindCode).HasMaxLength(10);
        builder.Property(e => e.AbvPercent).HasColumnType("decimal(4,2)");
        builder.Property(e => e.Malts).HasMaxLength(1000);
        builder.Property(e => e.Hops).HasMaxLength(1000);
        builder.Property(e => e.Yeast).HasMaxLength(1000);
        builder.Property(e => e.OtherIngredients).HasMaxLength(1000);
        builder.Property(e => e.EntryInstructions).HasMaxLength(1000);

        // The database default covers the entries that existed before the column (ADR-0052).
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BeerEntryStatus.Registered);
        builder.HasIndex(e => e.SubmissionId);

        builder.HasIndex(e => new { e.CompetitionId, e.BlindCode }).IsUnique();

        // Index kept from the dropped foreign key: lookups by the plain id (FR-093).
        builder.HasIndex(e => e.StyleCode);

        builder.HasOne<Competition>()
            .WithMany()
            .HasForeignKey(e => e.CompetitionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Participant>()
            .WithMany()
            .HasForeignKey(e => e.ParticipantId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict (not Cascade): a category that entries reference must not be deleted from under
        // them. The aggregate refuses it first (FR-250); the key is the backstop.
        builder.HasOne<CompetitionCategory>()
            .WithMany()
            .HasForeignKey(e => e.CompetitionCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // Not Restrict: deleting a competition removes its payments and its beers in the same statement.
        builder.HasOne<EntryPayment>()
            .WithMany()
            .HasForeignKey(e => e.PaymentId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(e => e.Collaborators)
            .WithOne()
            .HasForeignKey(c => c.BeerEntryId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
