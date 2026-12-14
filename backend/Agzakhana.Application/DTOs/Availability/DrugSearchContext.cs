using Agzakhana.Application.Helpers;

namespace Agzakhana.Application.DTOs.Availability;

public record DrugSearchContext(
    string CleanedQueryEn,
    string BrandTokenEn,
    string CommercialNameAr,
    string? Concentration,
    string? RawCommercialNameEn = null)
{
    public static DrugSearchContext From(
        string commercialNameEn,
        string commercialNameAr,
        string? concentration)
    {
        var searchQuery = DrugSearchQueryCleaner.Clean(commercialNameEn);
        var brandToken = DrugSearchQueryCleaner.ExtractBrandToken(searchQuery);
        return new DrugSearchContext(
            searchQuery,
            brandToken,
            commercialNameAr,
            concentration,
            commercialNameEn);
    }
}
