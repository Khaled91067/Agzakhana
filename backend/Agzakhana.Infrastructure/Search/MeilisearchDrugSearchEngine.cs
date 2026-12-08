using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.Search;

public class MeilisearchDrugSearchEngine : IDrugSearchEngine
{
    private const int BatchSize = 2000;

    private readonly MeilisearchOptions _options;
    private readonly ILogger<MeilisearchDrugSearchEngine> _logger;
    private readonly MeilisearchClient _searchClient;
    private readonly MeilisearchClient _indexingClient;

    public MeilisearchDrugSearchEngine(
        IOptions<MeilisearchOptions> options,
        ILogger<MeilisearchDrugSearchEngine> logger)
    {
        _options = options.Value;
        _logger = logger;

        var url = string.IsNullOrWhiteSpace(_options.Url) ? "http://localhost:7700" : _options.Url;
        var apiKey = string.IsNullOrWhiteSpace(_options.MasterKey) ? null : _options.MasterKey;

        var fastHttpClient = new HttpClient
        {
            BaseAddress = new Uri(url),
            Timeout = TimeSpan.FromSeconds(2)
        };
        _searchClient = new MeilisearchClient(fastHttpClient, apiKey);

        var indexingHttpClient = new HttpClient
        {
            BaseAddress = new Uri(url),
            Timeout = TimeSpan.FromSeconds(60)
        };
        _indexingClient = new MeilisearchClient(indexingHttpClient, apiKey);
    }

    public async Task<PagedResultDto<DrugSearchItemDto>?> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var (safePage, safePageSize) = PagedResultDto<DrugSearchItemDto>.Normalize(page, pageSize, defaultPageSize: 10);

        try
        {
            var index = _searchClient.Index(_options.IndexName);
            var response = await index.SearchAsync<DrugSearchDocument>(
                query,
                new SearchQuery
                {
                    Offset = (safePage - 1) * safePageSize,
                    Limit = safePageSize
                },
                ct);

            var items = response.Hits
                .Select(hit => new DrugSearchItemDto(
                    hit.Id,
                    hit.CommercialNameEn,
                    hit.CommercialNameAr,
                    hit.Concentration,
                    hit.Route,
                    hit.Manufacturer,
                    hit.PriceEgp,
                    hit.ImageUrl,
                    hit.CategorySlug,
                    hit.CategoryNameEn,
                    hit.CategoryNameAr))
                .ToList();

            var totalCount = response is SearchResult<DrugSearchDocument> searchResult
                ? searchResult.EstimatedTotalHits
                : items.Count;

            return PagedResultDto<DrugSearchItemDto>.Create(items, safePage, safePageSize, totalCount);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Meilisearch query failed for '{Query}'. Falling back to SQL Server search.",
                query);
            return null;
        }
    }

    public async Task<int> ReindexAllDrugsAsync(
        IReadOnlyList<DrugSearchDocument> drugs,
        CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            throw new InvalidOperationException("Meilisearch is disabled in configuration (Meilisearch:Enabled = false).");
        }

        var createTask = await _indexingClient.CreateIndexAsync(_options.IndexName, "id", ct);
        await _indexingClient.WaitForTaskAsync(createTask.TaskUid, timeoutMs: 15000, cancellationToken: ct);

        var index = _indexingClient.Index(_options.IndexName);

        var settings = new Settings
        {
            SearchableAttributes =
            [
                "commercialNameEn",
                "commercialNameAr",
                "activeIngredients",
                "drugClass"
            ],
            FilterableAttributes =
            [
                "route",
                "priceEgp",
                "drugClass",
                "categorySlug"
            ]
        };

        var settingsTask = await index.UpdateSettingsAsync(settings, ct);
        await _indexingClient.WaitForTaskAsync(settingsTask.TaskUid, timeoutMs: 30000, cancellationToken: ct);

        var totalQueued = 0;
        TaskInfo? lastTask = null;

        for (var i = 0; i < drugs.Count; i += BatchSize)
        {
            var batch = drugs.Skip(i).Take(BatchSize).ToList();
            lastTask = await index.AddDocumentsAsync(batch, primaryKey: "id", ct);
            totalQueued += batch.Count;
        }

        if (lastTask is not null)
        {
            try
            {
                await _indexingClient.WaitForTaskAsync(lastTask.TaskUid, timeoutMs: 30000, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Meilisearch indexing batches were queued ({Count} docs), but waiting for final task {TaskUid} timed out.",
                    totalQueued,
                    lastTask.TaskUid);
            }
        }

        _logger.LogInformation(
            "Queued {Count} drugs into Meilisearch index '{IndexName}'.",
            totalQueued,
            _options.IndexName);

        return totalQueued;
    }

    public async Task UpdateDrugImageAsync(int drugId, string imageUrl, CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(imageUrl))
        {
            return;
        }

        try
        {
            var index = _searchClient.Index(_options.IndexName);
            var partialDoc = new[] { new { id = drugId, imageUrl } };
            await index.UpdateDocumentsAsync(partialDoc, primaryKey: "id", ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to sync ImageUrl for drug {DrugId} to Meilisearch index '{IndexName}'.",
                drugId,
                _options.IndexName);
        }
    }

    public async Task UpdateDrugPriceAsync(int drugId, decimal priceEgp, CancellationToken ct = default)
    {
        if (!_options.Enabled || priceEgp <= 0)
        {
            return;
        }

        try
        {
            var index = _searchClient.Index(_options.IndexName);
            var partialDoc = new[] { new { id = drugId, priceEgp } };
            await index.UpdateDocumentsAsync(partialDoc, primaryKey: "id", ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to sync PriceEgp for drug {DrugId} to Meilisearch index '{IndexName}'.",
                drugId,
                _options.IndexName);
        }
    }

    public async Task<(bool IsHealthy, long DocumentCount)> GetStatusAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return (false, 0);
        }

        try
        {
            var isHealthy = await _searchClient.IsHealthyAsync(ct);
            if (!isHealthy)
            {
                return (false, 0);
            }

            try
            {
                var index = _searchClient.Index(_options.IndexName);
                var stats = await index.GetStatsAsync(ct);
                return (true, stats.NumberOfDocuments);
            }
            catch (MeilisearchApiError apiEx) when (apiEx.Code == "index_not_found")
            {
                return (true, 0);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Meilisearch health check failed.");
            return (false, 0);
        }
    }
}
