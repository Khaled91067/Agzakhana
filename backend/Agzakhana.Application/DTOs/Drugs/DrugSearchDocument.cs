using System.Text.Json.Serialization;

namespace Agzakhana.Application.DTOs.Drugs;

public record DrugSearchDocument(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("commercialNameEn")] string CommercialNameEn,
    [property: JsonPropertyName("commercialNameAr")] string CommercialNameAr,
    [property: JsonPropertyName("activeIngredients")] string ActiveIngredients,
    [property: JsonPropertyName("concentration")] string? Concentration,
    [property: JsonPropertyName("route")] string? Route,
    [property: JsonPropertyName("drugClass")] string? DrugClass,
    [property: JsonPropertyName("priceEgp")] decimal? PriceEgp,
    [property: JsonPropertyName("imageUrl")] string? ImageUrl,
    [property: JsonPropertyName("manufacturer")] string? Manufacturer = null,
    [property: JsonPropertyName("categorySlug")] string? CategorySlug = null,
    [property: JsonPropertyName("categoryNameEn")] string? CategoryNameEn = null,
    [property: JsonPropertyName("categoryNameAr")] string? CategoryNameAr = null);
