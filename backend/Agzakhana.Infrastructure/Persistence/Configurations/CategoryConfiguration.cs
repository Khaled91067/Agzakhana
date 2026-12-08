using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Agzakhana.Infrastructure.Persistence.Configurations;

public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Slug)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(c => c.NameEn)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(c => c.NameAr)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(c => c.Icon)
            .IsRequired()
            .HasMaxLength(50);

        builder.HasIndex(c => c.Slug)
            .IsUnique();

        builder.HasData(
            new Category { Id = 1, Slug = "pain-fever", NameEn = "Pain & Fever", NameAr = "مسكنات وخافض حرارة", Icon = "pain", DisplayOrder = 1 },
            new Category { Id = 2, Slug = "antibiotics", NameEn = "Antibiotics", NameAr = "مضادات حيوية", Icon = "antibiotic", DisplayOrder = 2 },
            new Category { Id = 3, Slug = "cold-flu", NameEn = "Cold & Flu", NameAr = "برد وإنفلونزا", Icon = "cold", DisplayOrder = 3 },
            new Category { Id = 4, Slug = "cardiovascular", NameEn = "Heart & Blood Pressure", NameAr = "القلب والضغط", Icon = "heart", DisplayOrder = 4 },
            new Category { Id = 5, Slug = "diabetes", NameEn = "Diabetes", NameAr = "السكر", Icon = "diabetes", DisplayOrder = 5 },
            new Category { Id = 6, Slug = "gastrointestinal", NameEn = "Stomach & Digestion", NameAr = "المعدة والهضم", Icon = "stomach", DisplayOrder = 6 },
            new Category { Id = 7, Slug = "vitamins", NameEn = "Vitamins & Supplements", NameAr = "فيتامينات ومكملات", Icon = "vitamins", DisplayOrder = 7 },
            new Category { Id = 8, Slug = "dermatology", NameEn = "Skin & Dermatology", NameAr = "جلدية", Icon = "skin", DisplayOrder = 8 },
            new Category { Id = 9, Slug = "respiratory", NameEn = "Respiratory & Allergy", NameAr = "صدر وحساسية", Icon = "respiratory", DisplayOrder = 9 },
            new Category { Id = 10, Slug = "eye-ear", NameEn = "Eye & Ear", NameAr = "عيون وأذن", Icon = "eye", DisplayOrder = 10 },
            new Category { Id = 11, Slug = "neurology", NameEn = "Neurology & Mental Health", NameAr = "مخ وأعصاب", Icon = "neurology", DisplayOrder = 11 },
            new Category { Id = 12, Slug = "other", NameEn = "Other", NameAr = "أخرى", Icon = "other", DisplayOrder = 12 }
        );
    }
}
