namespace Agzakhana.Core.Entities;

public class ActiveIngredient
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime? SideEffectsMappedAtUtc { get; set; }

    public ICollection<DrugIngredient> DrugIngredients { get; set; } = new List<DrugIngredient>();
    public ICollection<ActiveIngredientSideEffect> SideEffects { get; set; } = new List<ActiveIngredientSideEffect>();
}
