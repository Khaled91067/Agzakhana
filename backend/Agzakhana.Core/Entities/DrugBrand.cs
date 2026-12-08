namespace Agzakhana.Core.Entities;

public class DrugBrand
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string Slug { get; set; } = string.Empty;
    public int? CategoryId { get; set; }

    public Category? Category { get; set; }
    public ICollection<Drug> Drugs { get; set; } = new List<Drug>();
}
