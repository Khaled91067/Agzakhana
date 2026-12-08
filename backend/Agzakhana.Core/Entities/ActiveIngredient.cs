namespace Agzakhana.Core.Entities;

public class ActiveIngredient
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    public ICollection<DrugIngredient> DrugIngredients { get; set; } = new List<DrugIngredient>();
}
