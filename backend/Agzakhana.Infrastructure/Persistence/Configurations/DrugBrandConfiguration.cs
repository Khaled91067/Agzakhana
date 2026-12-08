using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class DrugBrandConfiguration : IEntityTypeConfiguration<DrugBrand>
{
    public void Configure(EntityTypeBuilder<DrugBrand> builder)
    {
        builder.HasKey(b => b.Id);

        builder.Property(b => b.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(b => b.NameAr)
            .HasMaxLength(200);

        builder.Property(b => b.Slug)
            .IsRequired()
            .HasMaxLength(220);

        builder.HasOne(b => b.Category)
            .WithMany()
            .HasForeignKey(b => b.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(b => b.Slug)
            .IsUnique();

        builder.HasIndex(b => new { b.CategoryId, b.Name });
    }
}
