using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Interfaces;

public interface IDrugRepository
{
    Task<(List<Drug> Items, int TotalCount)> SearchAsync(
        string query,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<(List<GroupedDrugCardDto> Items, int TotalCount)> SearchGroupedBrandsAsync(
        string query,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<List<GroupedDrugCardDto>> GetGroupedBrandsByDrugIdsAsync(
        IReadOnlyList<int> orderedDrugIds,
        CancellationToken ct = default);

    Task<List<DrugVariantDto>> GetSiblingVariantsAsync(
        int brandId,
        CancellationToken ct = default);

    Task<Drug?> GetByIdWithIngredientsAsync(int id, CancellationToken ct = default);
    Task<DrugAvailabilityTargetDto?> GetAvailabilityTargetByIdAsync(int id, CancellationToken ct = default);
    Task<List<Drug>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);

    Task<(List<GroupedDrugCardDto> Items, int TotalCount)> GetGroupedAlternativesAsync(
        int excludeDrugId,
        string normalizedIngredientsKey,
        string? concentration,
        string? route,
        decimal? targetPriceEgp,
        bool cheaperOnly,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<List<DrugSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default);
    Task<string?> GetImageUrlByIdAsync(int id, CancellationToken ct = default);
    Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default);
}
