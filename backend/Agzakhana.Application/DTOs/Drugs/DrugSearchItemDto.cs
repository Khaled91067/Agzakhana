namespace Agzakhana.Application.DTOs.Drugs;

public record DrugSearchItemDto(
    int Id,
    string CommercialNameEn,
    string CommercialNameAr,
    string? Concentration,
    string? Route,
    string? Manufacturer,
    decimal? ReferencePriceEgp,
    string? ImageUrl = null,
    string? CategorySlug = null,
    string? CategoryNameEn = null,
    string? CategoryNameAr = null);
