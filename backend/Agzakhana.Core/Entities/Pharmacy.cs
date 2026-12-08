namespace Agzakhana.Core.Entities;

public class Pharmacy
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ScraperKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public decimal DeliveryFeeEgp { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<PharmacyDrugStock> DrugStocks { get; set; } = new List<PharmacyDrugStock>();
}
