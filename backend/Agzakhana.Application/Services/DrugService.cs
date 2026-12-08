using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Services;

public class DrugService : IDrugService
{
    private static readonly string[] PopularBrandSlugs =
    [
        "augmentin",
        "panadol",
        "panadol-advance",
        "panadol-extra",
        "brufen",
        "cataflam",
        "concor",
        "antinal"
    ];

    private readonly IDrugRepository _drugRepository;
    private readonly IDrugSearchEngine? _drugSearchEngine;
    private readonly IDrugImageHydrationService? _imageHydrationService;

    public DrugService(
        IDrugRepository drugRepository,
        IDrugSearchEngine? drugSearchEngine = null,
        IDrugImageHydrationService? imageHydrationService = null)
    {
        _drugRepository = drugRepository;
        _drugSearchEngine = drugSearchEngine;
        _imageHydrationService = imageHydrationService;
    }

    public async Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        var (safePage, safePageSize) = PagedResultDto<DrugSearchItemDto>.Normalize(page, pageSize, defaultPageSize: 10);
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length < 2)
        {
            return PagedResultDto<DrugSearchItemDto>.Create(Array.Empty<DrugSearchItemDto>(), safePage, safePageSize, 0);
        }

        List<DrugSearchItemDto> items;
        int totalCount;

        if (_drugSearchEngine is not null)
        {
            var meiliResult = await _drugSearchEngine.SearchAsync(trimmed, safePage, safePageSize, ct);
            if (meiliResult is not null)
            {
                items = meiliResult.Items.ToList();
                totalCount = meiliResult.TotalCount;
            }
            else
            {
                (items, totalCount) = await SearchFromSqlAsync(trimmed, safePage, safePageSize, ct);
            }
        }
        else
        {
            (items, totalCount) = await SearchFromSqlAsync(trimmed, safePage, safePageSize, ct);
        }

        // Hydrate images only for the current page's items
        if (_imageHydrationService is not null && items.Count > 0)
        {
            await _imageHydrationService.HydrateMissingImagesAsync(items, ct);
        }

        return PagedResultDto<DrugSearchItemDto>.Create(items, safePage, safePageSize, totalCount);
    }

    public async Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        var (safePage, safePageSize) = PagedResultDto<GroupedDrugCardDto>.Normalize(page, pageSize, defaultPageSize: 10);
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length < 2)
        {
            return PagedResultDto<GroupedDrugCardDto>.Create(Array.Empty<GroupedDrugCardDto>(), safePage, safePageSize, 0);
        }

        List<GroupedDrugCardDto> pageCards;
        int totalBrands;

        if (_drugSearchEngine is not null && safePage == 1)
        {
            // Fetch top 24 ranked hits from Meilisearch so multi-dosage brands group cleanly into up to pageSize brands
            var meiliResult = await _drugSearchEngine.SearchAsync(trimmed, page: 1, pageSize: 24, ct);
            if (meiliResult is not null)
            {
                var orderedIds = meiliResult.Items.Select(i => i.Id).ToList();
                var grouped = await _drugRepository.GetGroupedBrandsByDrugIdsAsync(orderedIds, ct);

                pageCards = grouped.Take(safePageSize).ToList();
                totalBrands = grouped.Count >= safePageSize && meiliResult.TotalCount > orderedIds.Count
                    ? Math.Max(grouped.Count, (int)Math.Ceiling(meiliResult.TotalCount / 2.0))
                    : grouped.Count;
            }
            else
            {
                (pageCards, totalBrands) = await _drugRepository.SearchGroupedBrandsAsync(trimmed, safePage, safePageSize, ct);
            }
        }
        else
        {
            (pageCards, totalBrands) = await _drugRepository.SearchGroupedBrandsAsync(trimmed, safePage, safePageSize, ct);
        }

        if (_imageHydrationService is not null)
        {
            await _imageHydrationService.HydrateGroupedCardsAsync(pageCards, ct);
        }

        return PagedResultDto<GroupedDrugCardDto>.Create(pageCards, safePage, safePageSize, totalBrands);
    }

    public async Task<IReadOnlyList<GroupedDrugCardDto>> GetPopularBrandsAsync(CancellationToken ct = default)
    {
        var cards = await _drugRepository.GetPopularBrandsAsync(PopularBrandSlugs, ct);

        // Ensure at most one Panadol brand card so we always show the 6 distinct curated brands
        var selected = new List<GroupedDrugCardDto>(6);
        var hasPanadol = false;
        foreach (var card in cards)
        {
            if (card.BaseBrandName.StartsWith("PANADOL", StringComparison.OrdinalIgnoreCase))
            {
                if (hasPanadol)
                {
                    continue;
                }
                hasPanadol = true;
            }
            selected.Add(card);
            if (selected.Count == 6)
            {
                break;
            }
        }

        if (_imageHydrationService is not null)
        {
            await _imageHydrationService.HydrateGroupedCardsAsync(selected, ct);
        }
        return selected;
    }

    private async Task<(List<DrugSearchItemDto> Items, int TotalCount)> SearchFromSqlAsync(
        string query,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var (drugs, totalCount) = await _drugRepository.SearchAsync(query, page, pageSize, ct);

        var items = drugs
            .Select(d => new DrugSearchItemDto(
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.Concentration,
                d.Route,
                d.Manufacturer,
                d.ReferencePriceEgp,
                d.ImageUrl,
                d.Category?.Slug,
                d.Category?.NameEn,
                d.Category?.NameAr))
            .ToList();

        return (items, totalCount);
    }

    public async Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        var drug = await _drugRepository.GetByIdWithIngredientsAsync(id, ct);
        if (drug is null)
        {
            return null;
        }

        var details = MapToDetailsDto(drug);

        if (drug.BrandId.HasValue)
        {
            var siblings = await _drugRepository.GetSiblingVariantsAsync(drug.BrandId.Value, ct);
            details = details with { SiblingVariants = siblings };
        }

        if (_imageHydrationService is not null && string.IsNullOrWhiteSpace(details.ImageUrl))
        {
            var single = new List<DrugSearchItemDto>
            {
                new(
                    details.Id,
                    details.CommercialNameEn,
                    details.CommercialNameAr,
                    details.Concentration,
                    details.Route,
                    details.Manufacturer,
                    details.ReferencePriceEgp,
                    details.ImageUrl,
                    details.CategorySlug,
                    details.CategoryNameEn,
                    details.CategoryNameAr)
            };

            await _imageHydrationService.HydrateMissingImagesAsync(single, ct);
            if (!string.IsNullOrWhiteSpace(single[0].ImageUrl))
            {
                details = details with { ImageUrl = single[0].ImageUrl };
            }
        }

        return details;
    }

    public async Task<DrugAlternativesResponseDto?> GetAlternativesAsync(
        int id,
        int page = 1,
        int pageSize = 12,
        bool cheaperOnly = false,
        bool exactConcentration = false,
        CancellationToken ct = default)
    {
        var (safePage, safePageSize) = PagedResultDto<GroupedDrugCardDto>.Normalize(page, pageSize, defaultPageSize: 12);

        var target = await _drugRepository.GetByIdWithIngredientsAsync(id, ct);
        if (target is null)
        {
            return null;
        }

        var targetDto = MapToDetailsDto(target);

        if (!target.HasActiveIngredients || string.IsNullOrWhiteSpace(target.NormalizedIngredientsKey))
        {
            return new DrugAlternativesResponseDto(
                targetDto,
                MatchType: "None",
                Note: "This product does not have recorded active ingredients, so alternatives cannot be matched.",
                Alternatives: PagedResultDto<GroupedDrugCardDto>.Create(
                    Array.Empty<GroupedDrugCardDto>(),
                    safePage,
                    safePageSize,
                    0));
        }

        var hasConcentration = !string.IsNullOrWhiteSpace(target.Concentration);
        var filterConcentration = (exactConcentration || hasConcentration) ? target.Concentration : null;
        var matchType = hasConcentration ? "Exact" : "IngredientAndRouteFallback";
        var note = hasConcentration
            ? null
            : "Matched by active ingredients and route only because no concentration was extracted for the target drug. Please verify dosage concentration before substituting.";

        var (cards, totalCount) = await _drugRepository.GetGroupedAlternativesAsync(
            target.Id,
            target.NormalizedIngredientsKey,
            filterConcentration,
            target.Route,
            target.ReferencePriceEgp,
            cheaperOnly,
            safePage,
            safePageSize,
            ct);

        if (_imageHydrationService is not null)
        {
            await _imageHydrationService.HydrateGroupedCardsAsync(cards, ct);
        }

        return new DrugAlternativesResponseDto(
            targetDto,
            matchType,
            note,
            PagedResultDto<GroupedDrugCardDto>.Create(cards, safePage, safePageSize, totalCount));
    }

    private static DrugDetailsDto MapToDetailsDto(Drug drug)
    {
        var ingredients = drug.DrugIngredients
            .Where(di => di.ActiveIngredient is not null)
            .Select(di => di.ActiveIngredient.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        return new DrugDetailsDto(
            drug.Id,
            drug.CommercialNameEn,
            drug.CommercialNameAr,
            drug.ScientificNameRaw,
            drug.Concentration,
            drug.Route,
            drug.Manufacturer,
            drug.DrugClass,
            drug.ReferencePriceEgp,
            drug.HasActiveIngredients,
            ingredients,
            drug.ImageUrl,
            drug.Category?.Slug,
            drug.Category?.NameEn,
            drug.Category?.NameAr,
            drug.Brand?.Name,
            drug.Brand?.NameAr,
            drug.DosageLabel);
    }
}
