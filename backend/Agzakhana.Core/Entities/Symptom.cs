namespace Agzakhana.Core.Entities;

public class Symptom
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string? SynonymsEn { get; set; }
    public string? SynonymsAr { get; set; }
    public string BodySystem { get; set; } = string.Empty;
    public bool IsCriticalRedFlag { get; set; }

    public ICollection<ActiveIngredientSideEffect> ActiveIngredientSideEffects { get; set; } =
        new List<ActiveIngredientSideEffect>();
}
