using Agzakhana.Application.DTOs.Symptoms;

namespace Agzakhana.Application.Interfaces;

public interface ISymptomSearchEngine
{
    Task<IReadOnlyList<SymptomSearchItemDto>?> SearchAsync(
        string query,
        int limit = 10,
        CancellationToken ct = default);

    Task<int> ReindexAllSymptomsAsync(
        IReadOnlyList<SymptomSearchDocument> symptoms,
        CancellationToken ct = default);

    Task<(bool IsHealthy, long DocumentCount)> GetStatusAsync(CancellationToken ct = default);
}
