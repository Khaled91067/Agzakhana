using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Interfaces;

public interface ISymptomRepository
{
    Task<List<Symptom>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);
    Task<List<SymptomSearchItemDto>> GetByCodesAsync(IReadOnlyList<string> codes, CancellationToken ct = default);
    Task<List<SymptomSearchItemDto>> SearchFallbackAsync(string query, int limit = 10, CancellationToken ct = default);
    Task<List<SymptomSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default);
    Task<(IReadOnlyList<DrugSideEffectDto> Common, IReadOnlyList<DrugSideEffectDto> Serious)> GetSideEffectsByDrugIdAsync(
        int drugId,
        CancellationToken ct = default);
    Task<IReadOnlyList<DrugSideEffectAlertDto>> FindDrugSideEffectAlertsAsync(
        IReadOnlyCollection<int> drugIds,
        IReadOnlyCollection<int> symptomIds,
        CancellationToken ct = default);
}
