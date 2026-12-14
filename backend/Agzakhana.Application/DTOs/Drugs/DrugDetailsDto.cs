using Agzakhana.Application.DTOs.Symptoms;

namespace Agzakhana.Application.DTOs.Drugs;

public record DrugDetailsDto(
    int Id,
    string CommercialNameEn,
    string CommercialNameAr,
    string? ScientificNameRaw,
    string? Concentration,
    string? Route,
    string? Manufacturer,
    string? DrugClass,
    decimal? ReferencePriceEgp,
    bool HasActiveIngredients,
    List<string> ActiveIngredients,
    string? ImageUrl = null,
    string? CategorySlug = null,
    string? CategoryNameEn = null,
    string? CategoryNameAr = null,
    string? BaseBrandName = null,
    string? BaseBrandNameAr = null,
    string? DosageLabel = null,
    IReadOnlyList<DrugVariantDto>? SiblingVariants = null,
    IReadOnlyList<DrugSideEffectDto>? CommonSideEffects = null,
    IReadOnlyList<DrugSideEffectDto>? SeriousSideEffects = null);
