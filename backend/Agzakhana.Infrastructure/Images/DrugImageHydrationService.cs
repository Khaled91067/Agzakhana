using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Application.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agzakhana.Infrastructure.Images;

public sealed class DrugImageHydrationService : IDrugImageHydrationService
{
    private const int MaxItemsToHydrate = 12;
    private const int MaxConcurrency = 4;
    private static readonly TimeSpan OverallTimeout = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromHours(12);

    private readonly IReadOnlyList<IDrugImageProvider> _providers;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _memoryCache;
    private readonly IDrugSearchEngine _drugSearchEngine;
    private readonly ILogger<DrugImageHydrationService> _logger;

    public DrugImageHydrationService(
        IEnumerable<IDrugImageProvider> providers,
        IServiceScopeFactory scopeFactory,
        IMemoryCache memoryCache,
        IDrugSearchEngine drugSearchEngine,
        ILogger<DrugImageHydrationService> logger,
        IOptions<ScrapingOptions>? scrapingOptions = null)
    {
        var options = scrapingOptions?.Value ?? new ScrapingOptions();
        _providers = providers
            .Where(p => !options.IsDisabled(p.ScraperKey) && !options.IsDisabled(p.SourceName))
            .OrderBy(p => p.Priority)
            .ToList();
        _scopeFactory = scopeFactory;
        _memoryCache = memoryCache;
        _drugSearchEngine = drugSearchEngine;
        _logger = logger;
    }

    public async Task HydrateMissingImagesAsync(IList<DrugSearchItemDto> items, CancellationToken ct = default)
    {
        if (items.Count == 0 || _providers.Count == 0)
        {
            return;
        }

        var targets = new List<(int Index, DrugSearchItemDto Drug)>();
        for (var i = 0; i < items.Count && targets.Count < MaxItemsToHydrate; i++)
        {
            var item = items[i];
            if (!string.IsNullOrWhiteSpace(item.ImageUrl))
            {
                continue;
            }

            if (_memoryCache.TryGetValue(GetNegativeCacheKey(item.Id), out _))
            {
                continue;
            }

            targets.Add((i, item));
        }

        if (targets.Count == 0)
        {
            return;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(OverallTimeout);
        var hydrationToken = timeoutCts.Token;

        using var semaphore = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);
        var hydratedUrls = new string?[items.Count];

        var tasks = targets.Select(async target =>
        {
            var acquired = false;
            try
            {
                await semaphore.WaitAsync(hydrationToken);
                acquired = true;

                var (imageUrl, timedOut) = await ResolveImageUrlAsync(target.Drug, hydrationToken);

                if (imageUrl is not null)
                {
                    hydratedUrls[target.Index] = imageUrl;
                    await PersistImageAsync(target.Drug.Id, imageUrl, ct);
                }
                else if (!timedOut && !hydrationToken.IsCancellationRequested)
                {
                    _memoryCache.Set(GetNegativeCacheKey(target.Drug.Id), true, NegativeCacheTtl);
                }
            }
            catch (OperationCanceledException)
            {
                // Overall 2-second hydration budget or caller cancellation reached; return gracefully.
            }
            catch (Exception ex)
            {
                _logger.LogDebug(
                    ex,
                    "Image hydration failed for DrugId={DrugId} ('{Name}').",
                    target.Drug.Id,
                    target.Drug.CommercialNameEn);
            }
            finally
            {
                if (acquired)
                {
                    semaphore.Release();
                }
            }
        }).ToList();

        await Task.WhenAll(tasks);

        for (var i = 0; i < hydratedUrls.Length; i++)
        {
            if (hydratedUrls[i] is { } url)
            {
                items[i] = items[i] with { ImageUrl = url };
            }
        }
    }

    public async Task HydrateGroupedCardsAsync(IList<GroupedDrugCardDto> cards, CancellationToken ct = default)
    {
        if (cards.Count == 0 || _providers.Count == 0)
        {
            return;
        }

        var targets = new List<(int CardIndex, int VariantIndex, DrugSearchItemDto SearchItem)>();
        for (var c = 0; c < cards.Count; c++)
        {
            if (!string.IsNullOrWhiteSpace(cards[c].ImageUrl) || cards[c].Variants.Count == 0)
            {
                continue;
            }

            var primaryIdx = SelectPrimaryVariantIndex(cards[c].Variants);
            var primary = cards[c].Variants[primaryIdx];
            targets.Add((c, primaryIdx, new DrugSearchItemDto(
                primary.Id,
                primary.FullName,
                primary.NameAr ?? string.Empty,
                primary.Concentration,
                primary.Route,
                null,
                primary.Price,
                primary.ImageUrl)));
        }

        if (targets.Count == 0)
        {
            return;
        }

        var dtoList = targets.Select(t => t.SearchItem).ToList();
        await HydrateMissingImagesAsync(dtoList, ct);

        for (var i = 0; i < targets.Count; i++)
        {
            var hydratedUrl = dtoList[i].ImageUrl;
            if (string.IsNullOrWhiteSpace(hydratedUrl))
            {
                continue;
            }

            var (cardIdx, variantIdx, _) = targets[i];
            var card = cards[cardIdx];
            var updatedVariants = card.Variants.ToList();
            updatedVariants[variantIdx] = updatedVariants[variantIdx] with { ImageUrl = hydratedUrl };
            cards[cardIdx] = card with
            {
                ImageUrl = card.ImageUrl ?? hydratedUrl,
                Variants = updatedVariants
            };
        }
    }

    private static int SelectPrimaryVariantIndex(IReadOnlyList<DrugVariantDto> variants)
    {
        for (var i = 0; i < variants.Count; i++)
        {
            if (variants[i].StockStatus == "in_stock")
            {
                return i;
            }
        }
        return 0;
    }

    private async Task<(string? ImageUrl, bool TimedOut)> ResolveImageUrlAsync(
        DrugSearchItemDto drug,
        CancellationToken ct)
    {
        foreach (var provider in _providers)
        {
            if (ct.IsCancellationRequested)
            {
                return (null, true);
            }

            if (_memoryCache.TryGetValue(AvailabilityService.GetCooldownCacheKey(provider.ScraperKey), out _))
            {
                continue;
            }

            try
            {
                var candidate = await provider.TryGetImageUrlAsync(drug, ct);
                if (IsValidHttpUrl(candidate))
                {
                    return (candidate!.Trim(), false);
                }
            }
            catch (OperationCanceledException)
            {
                return (null, true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(
                    ex,
                    "Image provider '{Source}' failed for DrugId={DrugId}.",
                    provider.SourceName,
                    drug.Id);
            }
        }

        return (null, false);
    }

    private async Task PersistImageAsync(int drugId, string imageUrl, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var drugRepository = scope.ServiceProvider.GetRequiredService<IDrugRepository>();
            await drugRepository.UpdateDrugImageUrlIfEmptyAsync(drugId, imageUrl, ct);
            await _drugSearchEngine.UpdateDrugImageAsync(drugId, imageUrl, ct);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during background persistence
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to persist hydrated ImageUrl for DrugId={DrugId}.",
                drugId);
        }
    }

    private static bool IsValidHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static string GetNegativeCacheKey(int drugId) => $"img-miss:{drugId}";
}
