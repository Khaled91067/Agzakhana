using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.Interfaces;

public interface IDrugService
{
    Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default);

    Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default);

    Task<IReadOnlyList<GroupedDrugCardDto>> GetPopularBrandsAsync(CancellationToken ct = default);

    Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default);

    Task<DrugAlternativesResponseDto?> GetAlternativesAsync(
        int id,
        int page = 1,
        int pageSize = 12,
        bool cheaperOnly = false,
        bool exactConcentration = false,
        CancellationToken ct = default);
}
