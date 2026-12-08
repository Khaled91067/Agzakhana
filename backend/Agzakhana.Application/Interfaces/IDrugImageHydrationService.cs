using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.Interfaces;

public interface IDrugImageHydrationService
{
    Task HydrateMissingImagesAsync(IList<DrugSearchItemDto> items, CancellationToken ct = default);
    Task HydrateGroupedCardsAsync(IList<GroupedDrugCardDto> cards, CancellationToken ct = default);
}
