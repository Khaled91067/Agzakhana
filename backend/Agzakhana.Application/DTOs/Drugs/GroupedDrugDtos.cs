namespace Agzakhana.Application.DTOs.Drugs;

public record DrugVariantDto(
    int Id,
    string FullName,
    string? NameAr,
    string DosageLabel,
    string? Concentration,
    string? Route,
    decimal? Price,
    string? ImageUrl,
    string StockStatus,
    decimal? SavingsAmount = null);

public record GroupedDrugCardDto(
    int BrandId,
    string BaseBrandName,
    string? BaseBrandNameAr,
    string? ScientificNameRaw,
    string? CategorySlug,
    string? CategoryNameEn,
    string? CategoryNameAr,
    string? ImageUrl,
    decimal? MinPrice,
    decimal? MaxPrice,
    IReadOnlyList<DrugVariantDto> Variants);

public record BrandBackfillResultDto(
    int TotalDrugsProcessed,
    int TotalBrandsCreated,
    int TotalBrandsExisting,
    int DrugsLinked);
