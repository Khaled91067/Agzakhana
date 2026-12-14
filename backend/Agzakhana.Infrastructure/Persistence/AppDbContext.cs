using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Agzakhana.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Drug> Drugs => Set<Drug>();
    public DbSet<DrugBrand> DrugBrands => Set<DrugBrand>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ActiveIngredient> ActiveIngredients => Set<ActiveIngredient>();
    public DbSet<DrugIngredient> DrugIngredients => Set<DrugIngredient>();
    public DbSet<Symptom> Symptoms => Set<Symptom>();
    public DbSet<ActiveIngredientSideEffect> ActiveIngredientSideEffects => Set<ActiveIngredientSideEffect>();
    public DbSet<Pharmacy> Pharmacies => Set<Pharmacy>();
    public DbSet<PharmacyDrugStock> PharmacyDrugStocks => Set<PharmacyDrugStock>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
