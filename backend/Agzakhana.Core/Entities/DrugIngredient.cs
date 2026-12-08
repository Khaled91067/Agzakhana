namespace Agzakhana.Core.Entities;

public class DrugIngredient
{
    public int DrugId { get; set; }
    public Drug Drug { get; set; } = null!;

    public int ActiveIngredientId { get; set; }
    public ActiveIngredient ActiveIngredient { get; set; } = null!;
}
