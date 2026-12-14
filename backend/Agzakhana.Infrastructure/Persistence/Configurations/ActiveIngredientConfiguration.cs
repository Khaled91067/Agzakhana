using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class ActiveIngredientConfiguration : IEntityTypeConfiguration<ActiveIngredient>
{
    public void Configure(EntityTypeBuilder<ActiveIngredient> builder)
    {
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Name)
            .IsRequired()
            .HasMaxLength(250);

        builder.HasIndex(a => a.Name)
            .IsUnique();

        builder.HasIndex(a => a.SideEffectsMappedAtUtc);
    }
}
