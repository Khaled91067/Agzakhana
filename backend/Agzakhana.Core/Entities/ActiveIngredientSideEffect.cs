namespace Agzakhana.Core.Entities;

public class ActiveIngredientSideEffect
{
    public int ActiveIngredientId { get; set; }
    public ActiveIngredient ActiveIngredient { get; set; } = null!;

    public int SymptomId { get; set; }
    public Symptom Symptom { get; set; } = null!;

    public SideEffectSeverity Severity { get; set; }
}
