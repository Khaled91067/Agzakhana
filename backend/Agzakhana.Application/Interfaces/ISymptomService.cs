using Agzakhana.Application.DTOs.Symptoms;

namespace Agzakhana.Application.Interfaces;

public interface ISymptomService
{
    Task<IReadOnlyList<SymptomSearchItemDto>> SearchAsync(
        string query,
        int limit = 10,
        CancellationToken ct = default);

    Task<IReadOnlyList<SymptomSearchItemDto>> GetQuickPicksAsync(CancellationToken ct = default);
}
