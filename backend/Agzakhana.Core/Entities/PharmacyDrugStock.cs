namespace Agzakhana.Core.Entities;

public class PharmacyDrugStock
{
    public int Id { get; set; }
    public int DrugId { get; set; }
    public Drug Drug { get; set; } = null!;

    public int PharmacyId { get; set; }
    public Pharmacy Pharmacy { get; set; } = null!;

    public bool IsAvailable { get; set; }
    public decimal? LivePriceEgp { get; set; }
    public string? ProductUrl { get; set; }
    public DateTime LastCheckedAt { get; set; }
}
