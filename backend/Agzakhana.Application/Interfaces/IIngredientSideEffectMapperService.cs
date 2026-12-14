using Agzakhana.Application.DTOs.Symptoms;

namespace Agzakhana.Application.Interfaces;

public interface IIngredientSideEffectMapperService
{
    Task<SideEffectMappingResultDto> MapUnmappedIngredientsAsync(
        bool forceRemap = false,
        int? maxBatches = null,
        CancellationToken ct = default);
}
