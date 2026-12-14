using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class DrugConfiguration : IEntityTypeConfiguration<Drug>
{
    public void Configure(EntityTypeBuilder<Drug> builder)
    {
        builder.HasKey(d => d.Id);

        builder.Property(d => d.CommercialNameEn)
            .IsRequired()
            .HasMaxLength(300);

        builder.Property(d => d.CommercialNameAr)
            .IsRequired()
            .HasMaxLength(300);

        builder.Property(d => d.ScientificNameRaw)
            .HasMaxLength(1000);

        builder.Property(d => d.Manufacturer)
            .HasMaxLength(250);

        builder.Property(d => d.DrugClass)
            .HasMaxLength(250);

        builder.Property(d => d.Route)
            .HasMaxLength(100);

        builder.Property(d => d.ReferencePriceEgp)
            .HasPrecision(18, 2);

        builder.Property(d => d.Concentration)
            .HasMaxLength(100);

        builder.Property(d => d.NormalizedIngredientsKey)
            .HasMaxLength(450);

        builder.Property(d => d.ImageUrl)
            .HasMaxLength(500);

        builder.Property(d => d.DosageLabel)
            .HasMaxLength(150);

        builder.HasOne(d => d.Category)
            .WithMany(c => c.Drugs)
            .HasForeignKey(d => d.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(d => d.Brand)
            .WithMany(b => b.Drugs)
            .HasForeignKey(d => d.BrandId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(d => d.CommercialNameEn);
        builder.HasIndex(d => d.CommercialNameAr);
        builder.HasIndex(d => d.CategoryId);
        builder.HasIndex(d => d.BrandId);
        builder.HasIndex(d => new { d.NormalizedIngredientsKey, d.Route, d.Concentration })
            .IncludeProperties(d => new { d.BrandId, d.ReferencePriceEgp, d.HasActiveIngredients });
    }
}
