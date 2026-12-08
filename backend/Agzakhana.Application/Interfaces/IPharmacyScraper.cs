using Agzakhana.Application.DTOs.Availability;

namespace Agzakhana.Application.Interfaces;

public interface IPharmacyScraper
{
    string ScraperKey { get; }
    Task<ScrapedStockResult> CheckAvailabilityAsync(DrugSearchContext context, CancellationToken ct = default);
}
