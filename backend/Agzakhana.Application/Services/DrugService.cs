using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Services;

public class DrugService : IDrugService
{
    private readonly IDrugRepository _drugRepository;
    private readonly IDrugSearchEngine? _drugSearchEngine;
    private readonly IDrugImageHydrationService? _imageHydrationService;
    private readonly ISymptomRepository? _symptomRepository;

    public DrugService(
        IDrugRepository drugRepository,
        IDrugSearchEngine? drugSearchEngine = null,
        IDrugImageHydrationService? imageHydrationService = null,
        ISymptomRepository? symptomRepository = null)
    {
        _drugRepository = drugRepository;
        _drugSearchEngine = drugSearchEngine;
        _imageHydrationService = imageHydrationService;
        _symptomRepository = symptomRepository;
    }

    public async Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        bool hydrateImages = true,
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

        // Hydrate images only for the current page's items when requested
        if (hydrateImages && items.Count > 0)
        {
            await TryHydrateSearchItemsAsync(items, ct);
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

        if (_drugSearchEngine is not null)
        {
            // Fetch enough ranked hits from Meilisearch so multi-dosage brands group cleanly across pages
            // without falling back to SQL LIKE '%q%' scans on Page 2+.
            var requiredBrands = safePage * safePageSize;
            var meiliLimit = Math.Clamp(requiredBrands * 3, 24, 240);
            var meiliResult = await _drugSearchEngine.SearchAsync(trimmed, page: 1, pageSize: meiliLimit, ct);
            if (meiliResult is not null)
            {
                var orderedIds = meiliResult.Items.Select(i => i.Id).ToList();
                var grouped = await _drugRepository.GetGroupedBrandsByDrugIdsAsync(orderedIds, ct);

                pageCards = grouped
                    .Skip((safePage - 1) * safePageSize)
                    .Take(safePageSize)
                    .ToList();

                totalBrands = grouped.Count >= requiredBrands && meiliResult.TotalCount > orderedIds.Count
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

        await TryHydrateGroupedCardsAsync(pageCards, ct);

        return PagedResultDto<GroupedDrugCardDto>.Create(pageCards, safePage, safePageSize, totalBrands);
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

        if (_symptomRepository is not null)
        {
            var (commonSideEffects, seriousSideEffects) =
                await _symptomRepository.GetSideEffectsByDrugIdAsync(drug.Id, ct);
            details = details with
            {
                CommonSideEffects = commonSideEffects,
                SeriousSideEffects = seriousSideEffects
            };
        }

        return details;
    }

    public async Task<DrugAlternativesResponseDto?> GetAlternativesAsync(
        int id,
        int page = 1,
        int pageSize = 12,
        bool cheaperOnly = false,
        bool exactConcentration = false,
        bool hydrateImages = true,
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

        if (hydrateImages)
        {
            await TryHydrateGroupedCardsAsync(cards, ct);
        }

        return new DrugAlternativesResponseDto(
            targetDto,
            matchType,
            note,
            PagedResultDto<GroupedDrugCardDto>.Create(cards, safePage, safePageSize, totalCount));
    }

    private async Task TryHydrateSearchItemsAsync(IList<DrugSearchItemDto> items, CancellationToken ct)
    {
        if (_imageHydrationService is null || items.Count == 0)
        {
            return;
        }

        try
        {
            await _imageHydrationService.HydrateMissingImagesAsync(items, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Image hydration is best-effort and must never fail drug retrieval
        }
    }

    private async Task TryHydrateGroupedCardsAsync(IList<GroupedDrugCardDto> cards, CancellationToken ct)
    {
        if (_imageHydrationService is null || cards.Count == 0)
        {
            return;
        }

        try
        {
            await _imageHydrationService.HydrateGroupedCardsAsync(cards, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Image hydration is best-effort and must never fail alternatives or search retrieval
        }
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
