using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Application.Interfaces;

public interface ISymptomTriageService
{
    Task<SymptomTriageResponseDto> SuggestSpecialtyAsync(
        SymptomTriageRequestDto request,
        CancellationToken ct = default);
}
