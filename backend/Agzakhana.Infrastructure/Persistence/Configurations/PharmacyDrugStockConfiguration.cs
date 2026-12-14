using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class PharmacyDrugStockConfiguration : IEntityTypeConfiguration<PharmacyDrugStock>
{
    public void Configure(EntityTypeBuilder<PharmacyDrugStock> builder)
    {
        builder.HasKey(s => s.Id);

        builder.Property(s => s.LivePriceEgp)
            .HasPrecision(18, 2);

        builder.Property(s => s.ProductUrl)
            .HasMaxLength(500);

        builder.HasIndex(s => new { s.DrugId, s.PharmacyId })
            .IsUnique()
            .IncludeProperties(s => s.IsAvailable);

        builder.HasOne(s => s.Drug)
            .WithMany(d => d.PharmacyStocks)
            .HasForeignKey(s => s.DrugId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.Pharmacy)
            .WithMany(p => p.DrugStocks)
            .HasForeignKey(s => s.PharmacyId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
