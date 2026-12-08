using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Interfaces;

public interface IAvailabilityRepository
{
    Task<List<Pharmacy>> GetActivePharmaciesAsync(CancellationToken ct = default);
    Task<List<PharmacyDrugStock>> GetStocksByDrugIdAsync(int drugId, CancellationToken ct = default);
    Task UpsertStocksAsync(List<PharmacyDrugStock> stocks, CancellationToken ct = default);
    Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default);
    Task UpdateDrugPriceAsync(int drugId, decimal livePriceEgp, CancellationToken ct = default);
}
