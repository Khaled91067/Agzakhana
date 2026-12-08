using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.Interfaces;

public interface IDrugBrandBackfillService
{
    Task<BrandBackfillResultDto> BackfillAsync(CancellationToken ct = default);
}
