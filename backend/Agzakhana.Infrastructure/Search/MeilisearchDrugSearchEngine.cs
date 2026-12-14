using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.Search;

public class MeilisearchDrugSearchEngine : MeilisearchIndexBase, IDrugSearchEngine
{
    private const int BatchSize = 2000;

    public MeilisearchDrugSearchEngine(
        IOptions<MeilisearchOptions> options,
        MeilisearchClientPair clientPair,
        ILogger<MeilisearchDrugSearchEngine> logger)
        : base(options, clientPair, logger)
    {
    }

    public async Task<PagedResultDto<DrugSearchItemDto>?> SearchAsync(
        string query,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        if (!Options.Enabled || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var (safePage, safePageSize) = PagedResultDto<DrugSearchItemDto>.Normalize(page, pageSize, defaultPageSize: 10);

        try
        {
            var index = SearchClient.Index(Options.IndexName);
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
            Logger.LogWarning(
                ex,
                "Meilisearch query failed for '{Query}'. Falling back to SQL Server search.",
                query);
            return null;
        }
    }

    public Task<int> ReindexAllDrugsAsync(
        IReadOnlyList<DrugSearchDocument> drugs,
        CancellationToken ct = default)
    {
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

        return ReindexDocumentsAsync(Options.IndexName, drugs, settings, BatchSize, "drugs", ct);
    }

    public async Task UpdateDrugImageAsync(int drugId, string imageUrl, CancellationToken ct = default)
    {
        if (!Options.Enabled || string.IsNullOrWhiteSpace(imageUrl))
        {
            return;
        }

        try
        {
            var index = SearchClient.Index(Options.IndexName);
            var partialDoc = new[] { new { id = drugId, imageUrl } };
            await index.UpdateDocumentsAsync(partialDoc, primaryKey: "id", ct);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                ex,
                "Failed to sync ImageUrl for drug {DrugId} to Meilisearch index '{IndexName}'.",
                drugId,
                Options.IndexName);
        }
    }

    public async Task UpdateDrugPriceAsync(int drugId, decimal priceEgp, CancellationToken ct = default)
    {
        if (!Options.Enabled || priceEgp <= 0)
        {
            return;
        }

        try
        {
            var index = SearchClient.Index(Options.IndexName);
            var partialDoc = new[] { new { id = drugId, priceEgp } };
            await index.UpdateDocumentsAsync(partialDoc, primaryKey: "id", ct);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                ex,
                "Failed to sync PriceEgp for drug {DrugId} to Meilisearch index '{IndexName}'.",
                drugId,
                Options.IndexName);
        }
    }

    public Task<(bool IsHealthy, long DocumentCount)> GetStatusAsync(CancellationToken ct = default) =>
        GetIndexStatusAsync(Options.IndexName, "drug", ct);
}
