using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Agzakhana.Infrastructure.Persistence.Repositories;

public class CategoryRepository : ICategoryRepository
{
    public const string AllWithCountsCacheKey = "categories:all-with-counts";
    private static readonly TimeSpan CategoriesCacheTtl = TimeSpan.FromMinutes(20);

    private readonly AppDbContext _dbContext;
    private readonly IMemoryCache? _memoryCache;

    public CategoryRepository(AppDbContext dbContext, IMemoryCache? memoryCache = null)
    {
        _dbContext = dbContext;
        _memoryCache = memoryCache;
    }

    public async Task<List<CategoryDto>> GetAllWithCountsAsync(CancellationToken ct = default)
    {
        if (_memoryCache is not null &&
            _memoryCache.TryGetValue(AllWithCountsCacheKey, out List<CategoryDto>? cached) &&
            cached is not null)
        {
            return cached;
        }

        var categories = await _dbContext.Categories
            .AsNoTracking()
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new CategoryDto(
                c.Id,
                c.Slug,
                c.NameEn,
                c.NameAr,
                c.Icon,
                c.DisplayOrder,
                c.Drugs.Count()))
            .ToListAsync(ct);

        if (_memoryCache is not null && categories.Count > 0)
        {
            _memoryCache.Set(AllWithCountsCacheKey, categories, CategoriesCacheTtl);
        }

        return categories;
    }

    public async Task<CategoryDrugsResponseDto?> GetDrugsBySlugAsync(
        string slug,
        int page = 1,
        int pageSize = 12,
        CancellationToken ct = default)
    {
        var normalizedSlug = slug?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedSlug))
        {
            return null;
        }

        var (safePage, safePageSize) = PagedResultDto<GroupedDrugCardDto>.Normalize(page, pageSize, defaultPageSize: 12);

        var category = await _dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Slug == normalizedSlug)
            .Select(c => new CategoryDto(
                c.Id,
                c.Slug,
                c.NameEn,
                c.NameAr,
                c.Icon,
                c.DisplayOrder,
                c.Drugs.Count()))
            .FirstOrDefaultAsync(ct);

        if (category is null)
        {
            return null;
        }

        var brandQuery = _dbContext.DrugBrands
            .AsNoTracking()
            .Where(b => b.CategoryId == category.Id || b.Drugs.Any(d => d.CategoryId == category.Id));

        var totalBrands = await brandQuery.CountAsync(ct);

        var pageBrands = await brandQuery
            .OrderBy(b => b.Name)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.NameAr,
                Drugs = b.Drugs
                    .Where(d => d.CategoryId == category.Id)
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

        var allDrugIds = pageBrands
            .SelectMany(b => b.Drugs.Select(d => d.Id))
            .Distinct()
            .ToList();

        var stockByDrugId = await LoadStockStatusMapAsync(allDrugIds, ct);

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
                StockStatus: stockByDrugId.TryGetValue(d.Id, out var status) ? status : "unknown")).ToList();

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
                CategorySlug: category.Slug,
                CategoryNameEn: category.NameEn,
                CategoryNameAr: category.NameAr,
                ImageUrl: primaryImage,
                MinPrice: minPrice,
                MaxPrice: maxPrice,
                Variants: variants));
        }

        return new CategoryDrugsResponseDto(
            Category: category,
            Drugs: PagedResultDto<GroupedDrugCardDto>.Create(cards, safePage, safePageSize, totalBrands));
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
}
