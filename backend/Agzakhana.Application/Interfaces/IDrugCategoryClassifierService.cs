using Agzakhana.Application.DTOs.Categories;

namespace Agzakhana.Application.Interfaces;

public interface IDrugCategoryClassifierService
{
    Task<CategoryClassificationResultDto> ClassifyUnclassifiedDrugsAsync(
        bool forceReclassify = false,
        int? maxBatches = null,
        CancellationToken ct = default);
}
