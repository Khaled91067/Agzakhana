namespace Agzakhana.Core.Entities;

public class Drug
{
    public int Id { get; set; }
    public string CommercialNameEn { get; set; } = string.Empty;
    public string CommercialNameAr { get; set; } = string.Empty;
    public string? ScientificNameRaw { get; set; }
    public string? Manufacturer { get; set; }
    public string? DrugClass { get; set; }
    public string? Route { get; set; }
    public decimal? ReferencePriceEgp { get; set; }
    public string? Concentration { get; set; }
    public string? NormalizedIngredientsKey { get; set; }
    public bool HasActiveIngredients { get; set; }
    public string? ImageUrl { get; set; }
    public int? CategoryId { get; set; }
    public int? BrandId { get; set; }
    public string? DosageLabel { get; set; }

    public Category? Category { get; set; }
    public DrugBrand? Brand { get; set; }
    public ICollection<DrugIngredient> DrugIngredients { get; set; } = new List<DrugIngredient>();
    public ICollection<PharmacyDrugStock> PharmacyStocks { get; set; } = new List<PharmacyDrugStock>();
}
