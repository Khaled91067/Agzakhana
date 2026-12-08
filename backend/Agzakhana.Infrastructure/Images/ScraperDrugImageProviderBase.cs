using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Services;

namespace Agzakhana.Infrastructure.Images;

public abstract class ScraperDrugImageProviderBase : IDrugImageProvider
{
    private readonly IPharmacyScraper _scraper;

    protected ScraperDrugImageProviderBase(IPharmacyScraper scraper)
    {
        _scraper = scraper;
    }

    public abstract string SourceName { get; }
    public string ScraperKey => _scraper.ScraperKey;
    public abstract int Priority { get; }

    public async Task<string?> TryGetImageUrlAsync(DrugSearchItemDto drug, CancellationToken ct = default)
    {
        var searchQuery = DrugSearchQueryCleaner.Clean(drug.CommercialNameEn);
        var brandToken = DrugSearchQueryCleaner.ExtractBrandToken(searchQuery);
        var context = new DrugSearchContext(
            searchQuery,
            brandToken,
            drug.CommercialNameAr,
            drug.Concentration,
            drug.CommercialNameEn);

        var result = await _scraper.CheckAvailabilityAsync(context, ct);
        return result.IsSuccess && !string.IsNullOrWhiteSpace(result.ImageUrl)
            ? result.ImageUrl
            : null;
    }
}
