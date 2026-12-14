using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class SymptomConfiguration : IEntityTypeConfiguration<Symptom>
{
    public void Configure(EntityTypeBuilder<Symptom> builder)
    {
        builder.HasKey(s => s.Id);

        builder.Property(s => s.Code)
            .IsRequired()
            .HasMaxLength(80);

        builder.Property(s => s.NameEn)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(s => s.NameAr)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(s => s.SynonymsEn)
            .HasMaxLength(600);

        builder.Property(s => s.SynonymsAr)
            .HasMaxLength(600);

        builder.Property(s => s.BodySystem)
            .IsRequired()
            .HasMaxLength(60);

        builder.Property(s => s.IsCriticalRedFlag)
            .HasDefaultValue(false);

        builder.HasIndex(s => s.Code)
            .IsUnique();

        builder.HasIndex(s => s.BodySystem);
        builder.HasIndex(s => s.IsCriticalRedFlag);
        builder.HasIndex(s => s.NameEn);
        builder.HasIndex(s => s.NameAr);
    }
}
