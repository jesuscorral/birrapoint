using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

internal sealed class EntryPaymentConfiguration : IEntityTypeConfiguration<EntryPayment>
{
    public void Configure(EntityTypeBuilder<EntryPayment> builder)
    {
        builder.Property(p => p.Currency).HasMaxLength(3);
        builder.Property(p => p.StripeAccountId).HasMaxLength(255);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.CheckoutId).HasMaxLength(255);
        builder.Property(p => p.PaymentIntentId).HasMaxLength(255);
        builder.Ignore(p => p.TotalCents);
        builder.Ignore(p => p.IsSettled);

        builder.HasIndex(p => new { p.ParticipantId, p.SubmissionId }).IsUnique();
        builder.HasIndex(p => p.CheckoutId).IsUnique();

        builder.HasOne<Competition>().WithMany().HasForeignKey(p => p.CompetitionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Participant>().WithMany().HasForeignKey(p => p.ParticipantId).OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t => t.HasCheckConstraint("CK_EntryPayments_Amount", "\"UnitPriceCents\" > 0 AND \"Quantity\" > 0"));
    }
}
