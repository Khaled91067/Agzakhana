using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class ActiveIngredientSideEffectConfiguration : IEntityTypeConfiguration<ActiveIngredientSideEffect>
{
    public void Configure(EntityTypeBuilder<ActiveIngredientSideEffect> builder)
    {
        builder.HasKey(x => new { x.ActiveIngredientId, x.SymptomId });

        builder.Property(x => x.Severity)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(x => x.SymptomId);

        builder.HasOne(x => x.ActiveIngredient)
            .WithMany(a => a.SideEffects)
            .HasForeignKey(x => x.ActiveIngredientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.Symptom)
            .WithMany(s => s.ActiveIngredientSideEffects)
            .HasForeignKey(x => x.SymptomId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
