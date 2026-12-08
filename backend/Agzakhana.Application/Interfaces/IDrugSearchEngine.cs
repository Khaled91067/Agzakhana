using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.Interfaces;

public interface IDrugSearchEngine
{
    Task<PagedResultDto<DrugSearchItemDto>?> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default);

    Task<int> ReindexAllDrugsAsync(IReadOnlyList<DrugSearchDocument> drugs, CancellationToken ct = default);
    Task UpdateDrugImageAsync(int drugId, string imageUrl, CancellationToken ct = default);
    Task UpdateDrugPriceAsync(int drugId, decimal priceEgp, CancellationToken ct = default);
    Task<(bool IsHealthy, long DocumentCount)> GetStatusAsync(CancellationToken ct = default);
}
