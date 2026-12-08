using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class DrugIngredientConfiguration : IEntityTypeConfiguration<DrugIngredient>
{
    public void Configure(EntityTypeBuilder<DrugIngredient> builder)
    {
        builder.HasKey(di => new { di.DrugId, di.ActiveIngredientId });

        builder.HasOne(di => di.Drug)
            .WithMany(d => d.DrugIngredients)
            .HasForeignKey(di => di.DrugId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(di => di.ActiveIngredient)
            .WithMany(a => a.DrugIngredients)
            .HasForeignKey(di => di.ActiveIngredientId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
