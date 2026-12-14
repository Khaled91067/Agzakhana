using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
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
            _memoryCache.TryGetValue(AllWithCountsCacheKey, out IReadOnlyList<CategoryDto>? cached) &&
            cached is not null)
        {
            return new List<CategoryDto>(cached);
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
            _memoryCache.Set<IReadOnlyList<CategoryDto>>(
                AllWithCountsCacheKey,
                categories.AsReadOnly(),
                CategoriesCacheTtl);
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
            .Select(b => new BrandCardQueryHelper.BrandCardRow(
                b.Id,
                b.Name,
                b.NameAr,
                category.Slug,
                category.NameEn,
                category.NameAr,
                b.Drugs
                    .Where(d => d.CategoryId == category.Id)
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

        var cards = await BrandCardQueryHelper.BuildCardsAsync(_dbContext, pageBrands, ct);

        return new CategoryDrugsResponseDto(
            Category: category,
            Drugs: PagedResultDto<GroupedDrugCardDto>.Create(cards, safePage, safePageSize, totalBrands));
    }

    public void InvalidateCache()
    {
        _memoryCache?.Remove(AllWithCountsCacheKey);
    }
}
