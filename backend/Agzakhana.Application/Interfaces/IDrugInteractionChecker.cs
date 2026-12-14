using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Application.Interfaces;

public interface IDrugInteractionChecker
{
    Task<InteractionCheckResponseDto> CheckInteractionsAsync(
        IReadOnlyList<int> drugIds,
        CancellationToken ct = default);
}
