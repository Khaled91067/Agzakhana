namespace Agzakhana.Application.DTOs.Availability;

public record DrugSearchContext(
    string CleanedQueryEn,
    string BrandTokenEn,
    string CommercialNameAr,
    string? Concentration,
    string? RawCommercialNameEn = null);
