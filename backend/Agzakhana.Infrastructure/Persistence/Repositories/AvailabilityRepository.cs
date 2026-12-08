using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Agzakhana.Infrastructure.Persistence.Repositories;

public class AvailabilityRepository : IAvailabilityRepository
{
    private readonly AppDbContext _dbContext;

    public AvailabilityRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<List<Pharmacy>> GetActivePharmaciesAsync(CancellationToken ct = default)
    {
        return await _dbContext.Pharmacies
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
    }

    public async Task<List<PharmacyDrugStock>> GetStocksByDrugIdAsync(int drugId, CancellationToken ct = default)
    {
        return await _dbContext.PharmacyDrugStocks
            .AsNoTracking()
            .Where(s => s.DrugId == drugId)
            .ToListAsync(ct);
    }

    public async Task UpsertStocksAsync(List<PharmacyDrugStock> stocks, CancellationToken ct = default)
    {
        if (stocks.Count == 0)
        {
            return;
        }

        var drugIds = stocks.Select(s => s.DrugId).Distinct().ToList();
        var pharmacyIds = stocks.Select(s => s.PharmacyId).Distinct().ToList();

        var existingRows = await _dbContext.PharmacyDrugStocks
            .Where(s => drugIds.Contains(s.DrugId) && pharmacyIds.Contains(s.PharmacyId))
            .ToListAsync(ct);

        var existingByKey = existingRows.ToDictionary(s => (s.DrugId, s.PharmacyId));

        foreach (var incoming in stocks)
        {
            var boundedUrl = incoming.ProductUrl is { Length: > 500 }
                ? incoming.ProductUrl[..500]
                : incoming.ProductUrl;

            if (existingByKey.TryGetValue((incoming.DrugId, incoming.PharmacyId), out var existing))
            {
                existing.IsAvailable = incoming.IsAvailable;
                existing.LivePriceEgp = incoming.LivePriceEgp;
                existing.ProductUrl = boundedUrl;
                existing.LastCheckedAt = incoming.LastCheckedAt;
            }
            else
            {
                incoming.ProductUrl = boundedUrl;
                _dbContext.PharmacyDrugStocks.Add(incoming);
            }
        }

        await _dbContext.SaveChangesAsync(ct);
    }

    public async Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return;
        }

        var boundedUrl = imageUrl.Trim();
        if (boundedUrl.Length > 500)
        {
            boundedUrl = boundedUrl[..500];
        }

        await _dbContext.Drugs
            .Where(d => d.Id == drugId && (d.ImageUrl == null || d.ImageUrl == ""))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ImageUrl, boundedUrl), ct);
    }

    public async Task UpdateDrugPriceAsync(int drugId, decimal livePriceEgp, CancellationToken ct = default)
    {
        if (livePriceEgp <= 0)
        {
            return;
        }

        await _dbContext.Drugs
            .Where(d => d.Id == drugId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ReferencePriceEgp, livePriceEgp), ct);
    }
}
