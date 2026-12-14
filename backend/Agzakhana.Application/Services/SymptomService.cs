using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;

namespace Agzakhana.Application.Services;

public sealed class SymptomService : ISymptomService
{
    private static readonly string[] QuickPickCodes =
    [
        "fever",
        "dizziness",
        "nausea_vomiting",
        "shortness_of_breath",
        "numbness",
        "chest_pain",
        "neck_stiffness",
        "blurred_vision",
        "leg_swelling",
        "bleeding"
    ];

    private readonly ISymptomRepository _symptomRepository;
    private readonly ISymptomSearchEngine? _symptomSearchEngine;

    public SymptomService(
        ISymptomRepository symptomRepository,
        ISymptomSearchEngine? symptomSearchEngine = null)
    {
        _symptomRepository = symptomRepository;
        _symptomSearchEngine = symptomSearchEngine;
    }

    public async Task<IReadOnlyList<SymptomSearchItemDto>> SearchAsync(
        string query,
        int limit = 10,
        CancellationToken ct = default)
    {
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return Array.Empty<SymptomSearchItemDto>();
        }

        var safeLimit = Math.Clamp(limit, 1, 25);

        if (_symptomSearchEngine is not null)
        {
            var meiliResults = await _symptomSearchEngine.SearchAsync(trimmed, safeLimit, ct);
            if (meiliResults is not null)
            {
                return meiliResults;
            }
        }

        return await _symptomRepository.SearchFallbackAsync(trimmed, safeLimit, ct);
    }

    public async Task<IReadOnlyList<SymptomSearchItemDto>> GetQuickPicksAsync(CancellationToken ct = default)
    {
        var items = await _symptomRepository.GetByCodesAsync(QuickPickCodes, ct);
        var orderMap = QuickPickCodes
            .Select((code, idx) => (code, idx))
            .ToDictionary(x => x.code, x => x.idx, StringComparer.OrdinalIgnoreCase);

        return items
            .OrderBy(i => orderMap.TryGetValue(i.Code, out var idx) ? idx : int.MaxValue)
            .ToList();
    }
}
