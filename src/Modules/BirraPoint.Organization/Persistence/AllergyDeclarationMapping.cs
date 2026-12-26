using System.Linq.Expressions;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BirraPoint.Organization.Persistence;

/// <summary>The same four columns on every table that holds a declaration, all <c>null</c> when nothing is declared.</summary>
internal static class AllergyDeclarationMapping
{
    public static void HasAllergies<TEntity>(
        this EntityTypeBuilder<TEntity> builder, Expression<Func<TEntity, AllergyDeclaration?>> property)
        where TEntity : class =>
        builder.ComplexProperty(property, allergies =>
        {
            allergies.PrimitiveCollection(a => a.Allergens)
                .HasColumnName("Allergens")
                .ElementType(element => element.HasConversion<string>());
            allergies.Property(a => a.Other).HasColumnName("OtherAllergies").HasMaxLength(AllergyDeclaration.OtherMaxLength);
            allergies.Property(a => a.ConsentAt).HasColumnName("AllergiesConsentAt");
            allergies.Property(a => a.ConsentVersion).HasColumnName("AllergiesConsentVersion").HasMaxLength(20);
        });
}
