using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Agzakhana.Infrastructure.Persistence.Repositories;

public class DrugRepository : IDrugRepository
{
    private readonly AppDbContext _dbContext;

    public DrugRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<(List<Drug> Items, int TotalCount)> SearchAsync(
        string query,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var baseQuery = _dbContext.Drugs
            .AsNoTracking()
            .Where(d =>
                d.CommercialNameEn.Contains(query) ||
                d.CommercialNameAr.Contains(query) ||
                (d.ScientificNameRaw != null && d.ScientificNameRaw.Contains(query)));

        var totalCount = await baseQuery.CountAsync(ct);

        var items = await baseQuery
            .Include(d => d.Category)
            .OrderBy(d =>
                d.CommercialNameEn.StartsWith(query) || d.CommercialNameAr.StartsWith(query) ? 0 : 1)
            .ThenBy(d => d.CommercialNameEn)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<Drug?> GetByIdWithIngredientsAsync(int id, CancellationToken ct = default)
    {
        return await _dbContext.Drugs
            .AsNoTracking()
            .Include(d => d.Category)
            .Include(d => d.Brand)
            .Include(d => d.DrugIngredients)
                .ThenInclude(di => di.ActiveIngredient)
            .FirstOrDefaultAsync(d => d.Id == id, ct);
    }

    public async Task<DrugAvailabilityTargetDto?> GetAvailabilityTargetByIdAsync(int id, CancellationToken ct = default)
    {
        return await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new DrugAvailabilityTargetDto(
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.Concentration,
                d.ReferencePriceEgp,
                d.ImageUrl))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<DrugVariantDto>> GetSiblingVariantsAsync(
        int brandId,
        CancellationToken ct = default)
    {
        var drugs = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.BrandId == brandId)
            .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
            .ThenBy(d => d.ReferencePriceEgp)
            .ThenBy(d => d.DosageLabel)
            .Select(d => new BrandCardQueryHelper.BrandDrugRow(
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.ScientificNameRaw,
                d.DosageLabel,
                d.Concentration,
                d.Route,
                d.ReferencePriceEgp,
                d.ImageUrl))
            .ToListAsync(ct);

        var stockMap = await BrandCardQueryHelper.LoadStockStatusMapAsync(
            _dbContext,
            drugs.Select(d => d.Id).ToList(),
            ct);

        return drugs.Select(d => BrandCardQueryHelper.MapVariant(d, stockMap)).ToList();
    }

    public async Task<List<GroupedDrugCardDto>> GetGroupedBrandsByDrugIdsAsync(
        IReadOnlyList<int> orderedDrugIds,
        CancellationToken ct = default)
    {
        if (orderedDrugIds.Count == 0)
        {
            return new List<GroupedDrugCardDto>();
        }

        // Map ranked drug IDs to their BrandIds while preserving Meilisearch relevance order
        var drugBrandPairs = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => orderedDrugIds.Contains(d.Id) && d.BrandId != null)
            .Select(d => new { d.Id, BrandId = d.BrandId!.Value })
            .ToListAsync(ct);

        var brandByDrugId = drugBrandPairs.ToDictionary(x => x.Id, x => x.BrandId);
        var orderedBrandIds = new List<int>();
        var seenBrands = new HashSet<int>();

        foreach (var drugId in orderedDrugIds)
        {
            if (brandByDrugId.TryGetValue(drugId, out var brandId) && seenBrands.Add(brandId))
            {
                orderedBrandIds.Add(brandId);
            }
        }

        if (orderedBrandIds.Count == 0)
        {
            return new List<GroupedDrugCardDto>();
        }

        var brands = await _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b => orderedBrandIds.Contains(b.Id))
            .Select(BrandCardQueryHelper.BrandCardProjection)
            .ToListAsync(ct);

        var orderMap = orderedBrandIds
            .Select((id, idx) => (id, idx))
            .ToDictionary(x => x.id, x => x.idx);

        var sortedBrands = brands
            .OrderBy(b => orderMap.TryGetValue(b.Id, out var idx) ? idx : int.MaxValue)
            .ToList();

        return await BrandCardQueryHelper.BuildCardsAsync(_dbContext, sortedBrands, ct);
    }

    public async Task<(List<GroupedDrugCardDto> Items, int TotalCount)> SearchGroupedBrandsAsync(
        string query,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var brandQuery = _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b =>
                b.Name.Contains(query) ||
                (b.NameAr != null && b.NameAr.Contains(query)) ||
                b.Drugs.Any(d =>
                    d.CommercialNameEn.Contains(query) ||
                    d.CommercialNameAr.Contains(query) ||
                    (d.ScientificNameRaw != null && d.ScientificNameRaw.Contains(query))));

        var totalBrands = await brandQuery.CountAsync(ct);

        var pageBrands = await brandQuery
            .OrderBy(b => b.Name.StartsWith(query) || (b.NameAr != null && b.NameAr.StartsWith(query)) ? 0 : 1)
            .ThenBy(b => b.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(BrandCardQueryHelper.BrandCardProjection)
            .ToListAsync(ct);

        var cards = await BrandCardQueryHelper.BuildCardsAsync(_dbContext, pageBrands, ct);
        return (cards, totalBrands);
    }

    public async Task<List<Drug>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return new List<Drug>();
        }

        return await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => ids.Contains(d.Id))
            .ToListAsync(ct);
    }

    public async Task<(List<GroupedDrugCardDto> Items, int TotalCount)> GetGroupedAlternativesAsync(
        int excludeDrugId,
        string normalizedIngredientsKey,
        string? concentration,
        string? route,
        decimal? targetPriceEgp,
        bool cheaperOnly,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var hasRoute = !string.IsNullOrWhiteSpace(route);
        var hasConcentration = !string.IsNullOrWhiteSpace(concentration);
        var applyCheaper = cheaperOnly && targetPriceEgp.HasValue;

        var matchingDrugs = _dbContext.Drugs
            .AsNoTracking()
            .Where(d =>
                d.BrandId != null &&
                d.Id != excludeDrugId &&
                d.HasActiveIngredients &&
                d.NormalizedIngredientsKey == normalizedIngredientsKey &&
                (!hasRoute || d.Route == route) &&
                (!hasConcentration || d.Concentration == concentration) &&
                (!applyCheaper || (d.ReferencePriceEgp != null && d.ReferencePriceEgp < targetPriceEgp!.Value)));

        var groupedBrandsQuery = matchingDrugs
            .GroupBy(d => d.BrandId!.Value)
            .Select(g => new
            {
                BrandId = g.Key,
                MinVariantPrice = g.Min(d => d.ReferencePriceEgp)
            });

        var totalBrands = await groupedBrandsQuery.CountAsync(ct);
        if (totalBrands == 0)
        {
            return (new List<GroupedDrugCardDto>(), 0);
        }

        var pageBrandIds = await groupedBrandsQuery
            .OrderBy(g => g.MinVariantPrice.HasValue ? 0 : 1)
            .ThenBy(g => g.MinVariantPrice)
            .ThenBy(g => g.BrandId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(g => g.BrandId)
            .ToListAsync(ct);

        if (pageBrandIds.Count == 0)
        {
            return (new List<GroupedDrugCardDto>(), totalBrands);
        }

        var pageBrandsUnordered = await _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b => pageBrandIds.Contains(b.Id))
            .Select(b => new BrandCardQueryHelper.BrandCardRow(
                b.Id,
                b.Name,
                b.NameAr,
                b.Category != null ? b.Category.Slug : null,
                b.Category != null ? b.Category.NameEn : null,
                b.Category != null ? b.Category.NameAr : null,
                b.Drugs
                    .Where(d =>
                        d.Id != excludeDrugId &&
                        d.HasActiveIngredients &&
                        d.NormalizedIngredientsKey == normalizedIngredientsKey &&
                        (!hasRoute || d.Route == route) &&
                        (!hasConcentration || d.Concentration == concentration) &&
                        (!applyCheaper || (d.ReferencePriceEgp != null && d.ReferencePriceEgp < targetPriceEgp!.Value)))
                    .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
                    .ThenBy(d => d.ReferencePriceEgp)
                    .ThenBy(d => d.DosageLabel)
                    .Select(d => new BrandCardQueryHelper.BrandDrugRow(
                        d.Id,
                        d.CommercialNameEn,
                        d.CommercialNameAr,
                        d.ScientificNameRaw,
                        d.DosageLabel,
                        d.Concentration,
                        d.Route,
                        d.ReferencePriceEgp,
                        d.ImageUrl))
                    .ToList()))
            .ToListAsync(ct);

        var orderMap = pageBrandIds
            .Select((id, idx) => (id, idx))
            .ToDictionary(x => x.id, x => x.idx);

        var pageBrands = pageBrandsUnordered
            .OrderBy(b => orderMap.TryGetValue(b.Id, out var idx) ? idx : int.MaxValue)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var cards = await BrandCardQueryHelper.BuildCardsAsync(_dbContext, pageBrands, ct, targetPriceEgp);
        return (cards, totalBrands);
    }

    public async Task<List<DrugSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default)
    {
        return await _dbContext.Drugs
            .AsNoTracking()
            .Select(d => new DrugSearchDocument(
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.NormalizedIngredientsKey ?? d.ScientificNameRaw ?? string.Empty,
                d.Concentration,
                d.Route,
                d.DrugClass,
                d.ReferencePriceEgp,
                d.ImageUrl,
                d.Manufacturer,
                d.Category != null ? d.Category.Slug : null,
                d.Category != null ? d.Category.NameEn : null,
                d.Category != null ? d.Category.NameAr : null))
            .ToListAsync(ct);
    }

    public async Task<string?> GetImageUrlByIdAsync(int id, CancellationToken ct = default)
    {
        return await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => d.ImageUrl)
            .FirstOrDefaultAsync(ct);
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
}
