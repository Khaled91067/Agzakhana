using Agzakhana.Application.Options;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.Search;

/// <summary>
/// Shared singleton pair of Meilisearch clients (2s search pool + 60s indexing pool)
/// so drug and symptom search engines reuse the same underlying SocketsHttpHandler pools.
/// </summary>
public sealed class MeilisearchClientPair : IDisposable
{
    private readonly HttpClient _searchHttpClient;
    private readonly HttpClient _indexingHttpClient;

    public MeilisearchClient SearchClient { get; }
    public MeilisearchClient IndexingClient { get; }

    public MeilisearchClientPair(IOptions<MeilisearchOptions> options)
    {
        var opts = options.Value;
        var url = string.IsNullOrWhiteSpace(opts.Url) ? "http://localhost:7700" : opts.Url;
        var apiKey = string.IsNullOrWhiteSpace(opts.MasterKey) ? null : opts.MasterKey;

        _searchHttpClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            BaseAddress = new Uri(url),
            Timeout = TimeSpan.FromSeconds(2)
        };
        SearchClient = new MeilisearchClient(_searchHttpClient, apiKey);

        _indexingHttpClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            BaseAddress = new Uri(url),
            Timeout = TimeSpan.FromSeconds(60)
        };
        IndexingClient = new MeilisearchClient(_indexingHttpClient, apiKey);
    }

    public void Dispose()
    {
        _searchHttpClient.Dispose();
        _indexingHttpClient.Dispose();
    }
}

public abstract class MeilisearchIndexBase
{
    protected readonly MeilisearchOptions Options;
    protected readonly ILogger Logger;
    protected readonly MeilisearchClient SearchClient;
    protected readonly MeilisearchClient IndexingClient;

    protected MeilisearchIndexBase(
        IOptions<MeilisearchOptions> options,
        MeilisearchClientPair clientPair,
        ILogger logger)
    {
        Options = options.Value;
        SearchClient = clientPair.SearchClient;
        IndexingClient = clientPair.IndexingClient;
        Logger = logger;
    }

    protected async Task<int> ReindexDocumentsAsync<TDocument>(
        string indexName,
        IReadOnlyList<TDocument> documents,
        Settings settings,
        int batchSize,
        string entityLabel,
        CancellationToken ct)
    {
        if (!Options.Enabled)
        {
            throw new InvalidOperationException("Meilisearch is disabled in configuration (Meilisearch:Enabled = false).");
        }

        var createTask = await IndexingClient.CreateIndexAsync(indexName, "id", ct);
        await IndexingClient.WaitForTaskAsync(createTask.TaskUid, timeoutMs: 15000, cancellationToken: ct);

        var index = IndexingClient.Index(indexName);
        var settingsTask = await index.UpdateSettingsAsync(settings, ct);
        await IndexingClient.WaitForTaskAsync(settingsTask.TaskUid, timeoutMs: 30000, cancellationToken: ct);

        var totalQueued = 0;
        TaskInfo? lastTask = null;

        for (var i = 0; i < documents.Count; i += batchSize)
        {
            var batch = documents.Skip(i).Take(batchSize).ToList();
            lastTask = await index.AddDocumentsAsync(batch, primaryKey: "id", ct);
            totalQueued += batch.Count;
        }

        if (lastTask is not null)
        {
            try
            {
                await IndexingClient.WaitForTaskAsync(lastTask.TaskUid, timeoutMs: 30000, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(
                    ex,
                    "Meilisearch {Entity} indexing batches were queued ({Count} docs), but waiting for final task {TaskUid} timed out.",
                    entityLabel,
                    totalQueued,
                    lastTask.TaskUid);
            }
        }

        Logger.LogInformation(
            "Queued {Count} {Entity} into Meilisearch index '{IndexName}'.",
            totalQueued,
            entityLabel,
            indexName);

        return totalQueued;
    }

    protected async Task<(bool IsHealthy, long DocumentCount)> GetIndexStatusAsync(
        string indexName,
        string entityLabel,
        CancellationToken ct)
    {
        if (!Options.Enabled)
        {
            return (false, 0);
        }

        try
        {
            var isHealthy = await SearchClient.IsHealthyAsync(ct);
            if (!isHealthy)
            {
                return (false, 0);
            }

            try
            {
                var index = SearchClient.Index(indexName);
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
            Logger.LogWarning(ex, "Meilisearch {Entity} index health check failed.", entityLabel);
            return (false, 0);
        }
    }
}
