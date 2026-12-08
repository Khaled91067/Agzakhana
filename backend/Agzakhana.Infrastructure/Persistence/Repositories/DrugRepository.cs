using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Helpers;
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
            .Select(d => new
            {
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.DosageLabel,
                d.Concentration,
                d.Route,
                d.ReferencePriceEgp,
                d.ImageUrl
            })
            .ToListAsync(ct);

        var stockMap = await LoadStockStatusMapAsync(drugs.Select(d => d.Id).ToList(), ct);

        return drugs.Select(d => new DrugVariantDto(
            Id: d.Id,
            FullName: d.CommercialNameEn,
            NameAr: d.CommercialNameAr,
            DosageLabel: !string.IsNullOrWhiteSpace(d.DosageLabel)
                ? d.DosageLabel
                : d.Concentration ?? d.Route ?? "Standard",
            Concentration: d.Concentration,
            Route: d.Route,
            Price: d.ReferencePriceEgp,
            ImageUrl: d.ImageUrl,
            StockStatus: stockMap.TryGetValue(d.Id, out var status) ? status : "unknown")).ToList();
    }

    public async Task<List<GroupedDrugCardDto>> GetPopularBrandsAsync(
        IReadOnlyList<string> brandSlugs,
        CancellationToken ct = default)
    {
        if (brandSlugs.Count == 0)
        {
            return new List<GroupedDrugCardDto>();
        }

        var normalizedSlugs = brandSlugs.Select(s => s.Trim().ToLowerInvariant()).Distinct().ToList();

        var brands = await _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b => normalizedSlugs.Contains(b.Slug))
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.NameAr,
                b.Slug,
                CategorySlug = b.Category != null ? b.Category.Slug : null,
                CategoryNameEn = b.Category != null ? b.Category.NameEn : null,
                CategoryNameAr = b.Category != null ? b.Category.NameAr : null,
                Drugs = b.Drugs
                    .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
                    .ThenBy(d => d.ReferencePriceEgp)
                    .ThenBy(d => d.DosageLabel)
                    .Select(d => new
                    {
                        d.Id,
                        d.CommercialNameEn,
                        d.CommercialNameAr,
                        d.ScientificNameRaw,
                        d.DosageLabel,
                        d.Concentration,
                        d.Route,
                        d.ReferencePriceEgp,
                        d.ImageUrl
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        var orderMap = normalizedSlugs
            .Select((slug, idx) => (slug, idx))
            .ToDictionary(x => x.slug, x => x.idx, StringComparer.OrdinalIgnoreCase);

        var orderedBrands = brands
            .OrderBy(b => orderMap.TryGetValue(b.Slug, out var idx) ? idx : int.MaxValue)
            .ToList();

        var allDrugIds = orderedBrands.SelectMany(b => b.Drugs.Select(d => d.Id)).Distinct().ToList();
        var stockMap = await LoadStockStatusMapAsync(allDrugIds, ct);

        return orderedBrands
            .Where(b => b.Drugs.Count > 0)
            .Select(b =>
            {
                var variants = b.Drugs.Select(d => new DrugVariantDto(
                    Id: d.Id,
                    FullName: d.CommercialNameEn,
                    NameAr: d.CommercialNameAr,
                    DosageLabel: !string.IsNullOrWhiteSpace(d.DosageLabel)
                        ? d.DosageLabel
                        : d.Concentration ?? d.Route ?? "Standard",
                    Concentration: d.Concentration,
                    Route: d.Route,
                    Price: d.ReferencePriceEgp,
                    ImageUrl: d.ImageUrl,
                    StockStatus: stockMap.TryGetValue(d.Id, out var status) ? status : "unknown")).ToList();

                var priced = variants.Where(v => v.Price.HasValue).Select(v => v.Price!.Value).ToList();
                return new GroupedDrugCardDto(
                    BrandId: b.Id,
                    BaseBrandName: b.Name,
                    BaseBrandNameAr: b.NameAr,
                    ScientificNameRaw: b.Drugs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ScientificNameRaw))?.ScientificNameRaw,
                    CategorySlug: b.CategorySlug,
                    CategoryNameEn: b.CategoryNameEn,
                    CategoryNameAr: b.CategoryNameAr,
                    ImageUrl: variants.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.ImageUrl))?.ImageUrl,
                    MinPrice: priced.Count > 0 ? priced.Min() : null,
                    MaxPrice: priced.Count > 0 ? priced.Max() : null,
                    Variants: variants);
            })
            .ToList();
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
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.NameAr,
                CategorySlug = b.Category != null ? b.Category.Slug : null,
                CategoryNameEn = b.Category != null ? b.Category.NameEn : null,
                CategoryNameAr = b.Category != null ? b.Category.NameAr : null,
                Drugs = b.Drugs
                    .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
                    .ThenBy(d => d.ReferencePriceEgp)
                    .ThenBy(d => d.DosageLabel)
                    .Select(d => new
                    {
                        d.Id,
                        d.CommercialNameEn,
                        d.CommercialNameAr,
                        d.ScientificNameRaw,
                        d.DosageLabel,
                        d.Concentration,
                        d.Route,
                        d.ReferencePriceEgp,
                        d.ImageUrl
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        var orderMap = orderedBrandIds
            .Select((id, idx) => (id, idx))
            .ToDictionary(x => x.id, x => x.idx);

        var sortedBrands = brands
            .OrderBy(b => orderMap.TryGetValue(b.Id, out var idx) ? idx : int.MaxValue)
            .ToList();

        var allDrugIds = sortedBrands.SelectMany(b => b.Drugs.Select(d => d.Id)).Distinct().ToList();
        var stockMap = await LoadStockStatusMapAsync(allDrugIds, ct);

        return sortedBrands
            .Where(b => b.Drugs.Count > 0)
            .Select(b =>
            {
                var variants = b.Drugs.Select(d => new DrugVariantDto(
                    Id: d.Id,
                    FullName: d.CommercialNameEn,
                    NameAr: d.CommercialNameAr,
                    DosageLabel: !string.IsNullOrWhiteSpace(d.DosageLabel)
                        ? d.DosageLabel
                        : d.Concentration ?? d.Route ?? "Standard",
                    Concentration: d.Concentration,
                    Route: d.Route,
                    Price: d.ReferencePriceEgp,
                    ImageUrl: d.ImageUrl,
                    StockStatus: stockMap.TryGetValue(d.Id, out var status) ? status : "unknown")).ToList();

                var priced = variants.Where(v => v.Price.HasValue).Select(v => v.Price!.Value).ToList();
                return new GroupedDrugCardDto(
                    BrandId: b.Id,
                    BaseBrandName: b.Name,
                    BaseBrandNameAr: b.NameAr,
                    ScientificNameRaw: b.Drugs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ScientificNameRaw))?.ScientificNameRaw,
                    CategorySlug: b.CategorySlug,
                    CategoryNameEn: b.CategoryNameEn,
                    CategoryNameAr: b.CategoryNameAr,
                    ImageUrl: variants.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.ImageUrl))?.ImageUrl,
                    MinPrice: priced.Count > 0 ? priced.Min() : null,
                    MaxPrice: priced.Count > 0 ? priced.Max() : null,
                    Variants: variants);
            })
            .ToList();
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
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.NameAr,
                CategorySlug = b.Category != null ? b.Category.Slug : null,
                CategoryNameEn = b.Category != null ? b.Category.NameEn : null,
                CategoryNameAr = b.Category != null ? b.Category.NameAr : null,
                Drugs = b.Drugs
                    .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
                    .ThenBy(d => d.ReferencePriceEgp)
                    .ThenBy(d => d.DosageLabel)
                    .Select(d => new
                    {
                        d.Id,
                        d.CommercialNameEn,
                        d.CommercialNameAr,
                        d.ScientificNameRaw,
                        d.DosageLabel,
                        d.Concentration,
                        d.Route,
                        d.ReferencePriceEgp,
                        d.ImageUrl
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        var allDrugIds = pageBrands.SelectMany(b => b.Drugs.Select(d => d.Id)).Distinct().ToList();
        var stockMap = await LoadStockStatusMapAsync(allDrugIds, ct);

        var cards = pageBrands
            .Where(b => b.Drugs.Count > 0)
            .Select(b =>
            {
                var variants = b.Drugs.Select(d => new DrugVariantDto(
                    Id: d.Id,
                    FullName: d.CommercialNameEn,
                    NameAr: d.CommercialNameAr,
                    DosageLabel: !string.IsNullOrWhiteSpace(d.DosageLabel)
                        ? d.DosageLabel
                        : d.Concentration ?? d.Route ?? "Standard",
                    Concentration: d.Concentration,
                    Route: d.Route,
                    Price: d.ReferencePriceEgp,
                    ImageUrl: d.ImageUrl,
                    StockStatus: stockMap.TryGetValue(d.Id, out var status) ? status : "unknown")).ToList();

                var priced = variants.Where(v => v.Price.HasValue).Select(v => v.Price!.Value).ToList();
                return new GroupedDrugCardDto(
                    BrandId: b.Id,
                    BaseBrandName: b.Name,
                    BaseBrandNameAr: b.NameAr,
                    ScientificNameRaw: b.Drugs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ScientificNameRaw))?.ScientificNameRaw,
                    CategorySlug: b.CategorySlug,
                    CategoryNameEn: b.CategoryNameEn,
                    CategoryNameAr: b.CategoryNameAr,
                    ImageUrl: variants.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.ImageUrl))?.ImageUrl,
                    MinPrice: priced.Count > 0 ? priced.Min() : null,
                    MaxPrice: priced.Count > 0 ? priced.Max() : null,
                    Variants: variants);
            })
            .ToList();

        return (cards, totalBrands);
    }

    private async Task<Dictionary<int, string>> LoadStockStatusMapAsync(
        IReadOnlyCollection<int> drugIds,
        CancellationToken ct)
    {
        if (drugIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var aggregates = await _dbContext.PharmacyDrugStocks
            .AsNoTracking()
            .Where(s => drugIds.Contains(s.DrugId))
            .GroupBy(s => s.DrugId)
            .Select(g => new
            {
                DrugId = g.Key,
                AnyInStock = g.Any(s => s.IsAvailable)
            })
            .ToListAsync(ct);

        return aggregates.ToDictionary(
            a => a.DrugId,
            a => DrugBrandGroupingHelper.ResolveStockStatus(hasCachedRows: true, anyInStock: a.AnyInStock));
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

        var brandQuery = _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b => b.Drugs.Any(d =>
                d.Id != excludeDrugId &&
                d.HasActiveIngredients &&
                d.NormalizedIngredientsKey == normalizedIngredientsKey &&
                (!hasRoute || d.Route == route) &&
                (!hasConcentration || d.Concentration == concentration) &&
                (!applyCheaper || (d.ReferencePriceEgp != null && d.ReferencePriceEgp < targetPriceEgp!.Value))));

        var totalBrands = await brandQuery.CountAsync(ct);

        var pageBrands = await brandQuery
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.NameAr,
                CategorySlug = b.Category != null ? b.Category.Slug : null,
                CategoryNameEn = b.Category != null ? b.Category.NameEn : null,
                CategoryNameAr = b.Category != null ? b.Category.NameAr : null,
                MinVariantPrice = b.Drugs
                    .Where(d =>
                        d.Id != excludeDrugId &&
                        d.HasActiveIngredients &&
                        d.NormalizedIngredientsKey == normalizedIngredientsKey &&
                        (!hasRoute || d.Route == route) &&
                        (!hasConcentration || d.Concentration == concentration) &&
                        (!applyCheaper || (d.ReferencePriceEgp != null && d.ReferencePriceEgp < targetPriceEgp!.Value)))
                    .Min(d => d.ReferencePriceEgp),
                Drugs = b.Drugs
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
                    .Select(d => new
                    {
                        d.Id,
                        d.CommercialNameEn,
                        d.CommercialNameAr,
                        d.ScientificNameRaw,
                        d.DosageLabel,
                        d.Concentration,
                        d.Route,
                        d.ReferencePriceEgp,
                        d.ImageUrl
                    })
                    .ToList()
            })
            .OrderBy(b => b.MinVariantPrice.HasValue ? 0 : 1)
            .ThenBy(b => b.MinVariantPrice)
            .ThenBy(b => b.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var allDrugIds = pageBrands
            .SelectMany(b => b.Drugs.Select(d => d.Id))
            .Distinct()
            .ToList();

        var stockAggregates = await LoadStockStatusMapAsync(allDrugIds, ct);

        var cards = new List<GroupedDrugCardDto>(pageBrands.Count);
        foreach (var brand in pageBrands)
        {
            if (brand.Drugs.Count == 0)
            {
                continue;
            }

            var variants = brand.Drugs.Select(d => new DrugVariantDto(
                Id: d.Id,
                FullName: d.CommercialNameEn,
                NameAr: d.CommercialNameAr,
                DosageLabel: !string.IsNullOrWhiteSpace(d.DosageLabel)
                    ? d.DosageLabel
                    : d.Concentration ?? d.Route ?? "Standard",
                Concentration: d.Concentration,
                Route: d.Route,
                Price: d.ReferencePriceEgp,
                ImageUrl: d.ImageUrl,
                StockStatus: stockAggregates.TryGetValue(d.Id, out var status) ? status : "unknown",
                SavingsAmount: targetPriceEgp.HasValue && d.ReferencePriceEgp.HasValue
                    ? targetPriceEgp.Value - d.ReferencePriceEgp.Value
                    : null)).ToList();

            var priced = variants.Where(v => v.Price.HasValue).Select(v => v.Price!.Value).ToList();
            decimal? minPrice = priced.Count > 0 ? priced.Min() : null;
            decimal? maxPrice = priced.Count > 0 ? priced.Max() : null;

            var primaryImage = variants.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.ImageUrl))?.ImageUrl;
            var scientificName = brand.Drugs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ScientificNameRaw))?.ScientificNameRaw;

            cards.Add(new GroupedDrugCardDto(
                BrandId: brand.Id,
                BaseBrandName: brand.Name,
                BaseBrandNameAr: brand.NameAr,
                ScientificNameRaw: scientificName,
                CategorySlug: brand.CategorySlug,
                CategoryNameEn: brand.CategoryNameEn,
                CategoryNameAr: brand.CategoryNameAr,
                ImageUrl: primaryImage,
                MinPrice: minPrice,
                MaxPrice: maxPrice,
                Variants: variants));
        }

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
