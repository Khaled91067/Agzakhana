using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.Search;

public class MeilisearchSymptomSearchEngine : MeilisearchIndexBase, ISymptomSearchEngine
{
    private const int BatchSize = 500;

    public MeilisearchSymptomSearchEngine(
        IOptions<MeilisearchOptions> options,
        MeilisearchClientPair clientPair,
        ILogger<MeilisearchSymptomSearchEngine> logger)
        : base(options, clientPair, logger)
    {
    }

    public async Task<IReadOnlyList<SymptomSearchItemDto>?> SearchAsync(
        string query,
        int limit = 10,
        CancellationToken ct = default)
    {
        if (!Options.Enabled || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var safeLimit = Math.Clamp(limit, 1, 25);

        try
        {
            var index = SearchClient.Index(Options.SymptomsIndexName);
            var response = await index.SearchAsync<SymptomSearchDocument>(
                query,
                new SearchQuery
                {
                    Offset = 0,
                    Limit = safeLimit
                },
                ct);

            return response.Hits
                .Select(hit => new SymptomSearchItemDto(
                    hit.Id,
                    hit.Code,
                    hit.NameEn,
                    hit.NameAr,
                    hit.BodySystem,
                    hit.IsCriticalRedFlag))
                .ToList();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                ex,
                "Meilisearch symptom query failed for '{Query}'. Falling back to SQL/memory search.",
                query);
            return null;
        }
    }

    public Task<int> ReindexAllSymptomsAsync(
        IReadOnlyList<SymptomSearchDocument> symptoms,
        CancellationToken ct = default)
    {
        var settings = new Settings
        {
            SearchableAttributes =
            [
                "nameEn",
                "nameAr",
                "synonymsEn",
                "synonymsAr",
                "bodySystem"
            ],
            FilterableAttributes =
            [
                "bodySystem",
                "isCriticalRedFlag"
            ]
        };

        return ReindexDocumentsAsync(Options.SymptomsIndexName, symptoms, settings, BatchSize, "symptoms", ct);
    }

    public Task<(bool IsHealthy, long DocumentCount)> GetStatusAsync(CancellationToken ct = default) =>
        GetIndexStatusAsync(Options.SymptomsIndexName, "symptom", ct);
}
