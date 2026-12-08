using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Core.Entities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Agzakhana.Application.Services;

public class AvailabilityService : IAvailabilityService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan ScraperTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromMinutes(3);

    private readonly IDrugRepository _drugRepository;
    private readonly IAvailabilityRepository _availabilityRepository;
    private readonly IReadOnlyList<IPharmacyScraper> _scrapers;
    private readonly IDrugSearchEngine? _drugSearchEngine;
    private readonly ScrapingOptions _scrapingOptions;
    private readonly IMemoryCache? _memoryCache;
    private readonly AvailabilityRequestCoalescer _coalescer;
    private readonly IServiceScopeFactory? _scopeFactory;

    public AvailabilityService(
        IDrugRepository drugRepository,
        IAvailabilityRepository availabilityRepository,
        IEnumerable<IPharmacyScraper> scrapers,
        IDrugSearchEngine? drugSearchEngine = null,
        IOptions<ScrapingOptions>? scrapingOptions = null,
        IMemoryCache? memoryCache = null,
        AvailabilityRequestCoalescer? coalescer = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        _drugRepository = drugRepository;
        _availabilityRepository = availabilityRepository;
        _scrapers = scrapers.ToList();
        _drugSearchEngine = drugSearchEngine;
        _scrapingOptions = scrapingOptions?.Value ?? new ScrapingOptions();
        _memoryCache = memoryCache;
        _coalescer = coalescer ?? new AvailabilityRequestCoalescer();
        _scopeFactory = scopeFactory;
    }

    public static string GetCooldownCacheKey(string scraperKey) =>
        $"scraper-cooldown:{scraperKey.Trim().ToLowerInvariant()}";

    public Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
        int drugId,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        return _coalescer.GetOrRunAsync(
            drugId,
            forceRefresh,
            () => ExecuteInIsolatedScopeAsync(drugId, forceRefresh),
            ct);
    }

    private async Task<DrugAvailabilityResponseDto?> ExecuteInIsolatedScopeAsync(
        int drugId,
        bool forceRefresh)
    {
        if (_scopeFactory is null)
        {
            return await ExecuteDrugAvailabilityCoreAsync(
                drugId,
                forceRefresh,
                _drugRepository,
                _availabilityRepository,
                CancellationToken.None);
        }

        // Coalesced work runs in its own DI scope so an individual caller disconnecting
        // or disposing its request scope never corrupts the shared DbContext.
        using var scope = _scopeFactory.CreateScope();
        var drugRepository = scope.ServiceProvider.GetRequiredService<IDrugRepository>();
        var availabilityRepository = scope.ServiceProvider.GetRequiredService<IAvailabilityRepository>();

        return await ExecuteDrugAvailabilityCoreAsync(
            drugId,
            forceRefresh,
            drugRepository,
            availabilityRepository,
            CancellationToken.None);
    }

    private async Task<DrugAvailabilityResponseDto?> ExecuteDrugAvailabilityCoreAsync(
        int drugId,
        bool forceRefresh,
        IDrugRepository drugRepository,
        IAvailabilityRepository availabilityRepository,
        CancellationToken ct)
    {
        var drug = await drugRepository.GetByIdWithIngredientsAsync(drugId, ct);
        if (drug is null)
        {
            return null;
        }

        var scrapersByKey = _scrapers
            .Where(s => !_scrapingOptions.IsDisabled(s.ScraperKey))
            .GroupBy(s => s.ScraperKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var searchQuery = DrugSearchQueryCleaner.Clean(drug.CommercialNameEn);
        var brandToken = DrugSearchQueryCleaner.ExtractBrandToken(searchQuery);
        var searchContext = new DrugSearchContext(
            searchQuery,
            brandToken,
            drug.CommercialNameAr,
            drug.Concentration,
            drug.CommercialNameEn);

        var activePharmacies = (await availabilityRepository.GetActivePharmaciesAsync(ct))
            .Where(p => !_scrapingOptions.IsDisabled(p.ScraperKey))
            .ToList();

        var activePharmacyIds = activePharmacies.Select(p => p.Id).ToHashSet();
        var existingStocks = (await availabilityRepository.GetStocksByDrugIdAsync(drugId, ct))
            .Where(s => activePharmacyIds.Contains(s.PharmacyId))
            .ToList();

        var stocksByPharmacyId = existingStocks.ToDictionary(s => s.PharmacyId);

        var now = DateTime.UtcNow;
        var results = new List<PharmacyAvailabilityItemDto>(activePharmacies.Count);
        var pharmaciesToScrape = new List<(Pharmacy Pharmacy, PharmacyDrugStock? ExistingStock)>();

        foreach (var pharmacy in activePharmacies)
        {
            stocksByPharmacyId.TryGetValue(pharmacy.Id, out var cachedStock);

            if (!forceRefresh &&
                cachedStock is not null &&
                (now - cachedStock.LastCheckedAt) < CacheTtl)
            {
                results.Add(new PharmacyAvailabilityItemDto(
                    pharmacy.Id,
                    pharmacy.Name,
                    pharmacy.DeliveryFeeEgp,
                    cachedStock.IsAvailable,
                    cachedStock.LivePriceEgp,
                    cachedStock.ProductUrl,
                    cachedStock.LastCheckedAt,
                    FromCache: true,
                    StatusNote: "Cached"));
            }
            else
            {
                pharmaciesToScrape.Add((pharmacy, cachedStock));
            }
        }

        var resolvedImageUrl = drug.ImageUrl;

        if (pharmaciesToScrape.Count > 0)
        {
            var scrapeTasks = pharmaciesToScrape
                .Select(item => ScrapePharmacyWithTimeoutAsync(
                    drug.Id,
                    item.Pharmacy,
                    item.ExistingStock,
                    searchContext,
                    scrapersByKey,
                    ct))
                .ToList();

            var scrapeOutcomes = await Task.WhenAll(scrapeTasks);
            var stocksToUpsert = new List<PharmacyDrugStock>();

            foreach (var outcome in scrapeOutcomes)
            {
                results.Add(outcome.ItemDto);
                if (outcome.StockToUpsert is not null)
                {
                    stocksToUpsert.Add(outcome.StockToUpsert);
                }
            }

            if (stocksToUpsert.Count > 0)
            {
                await availabilityRepository.UpsertStocksAsync(stocksToUpsert, ct);
            }

            // Lazily cache the drug's image URL when not already saved
            if (string.IsNullOrWhiteSpace(resolvedImageUrl))
            {
                var candidateImageUrl = scrapeOutcomes
                    .Where(o => o.ScrapedImageUrl is not null)
                    .OrderByDescending(o => o.ItemDto.IsAvailable)
                    .Select(o => o.ScrapedImageUrl)
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(candidateImageUrl))
                {
                    await availabilityRepository.UpdateDrugImageUrlIfEmptyAsync(drug.Id, candidateImageUrl, ct);
                    if (_drugSearchEngine is not null)
                    {
                        await _drugSearchEngine.UpdateDrugImageAsync(drug.Id, candidateImageUrl, ct);
                    }
                    resolvedImageUrl = candidateImageUrl;
                }
            }
        }

        var sortedPharmacies = results
            .OrderByDescending(p => p.IsAvailable)
            .ThenBy(p => p.LivePriceEgp.HasValue ? 0 : 1)
            .ThenBy(p => p.LivePriceEgp)
            .ThenBy(p => p.PharmacyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var resolvedReferencePrice = drug.ReferencePriceEgp;

        // Auto-sync lowest valid in-stock live price to SQL Server + Meilisearch
        var lowestLivePrice = sortedPharmacies
            .Where(p =>
                p.IsAvailable &&
                !string.Equals(p.StatusNote, "ScrapeFailed", StringComparison.OrdinalIgnoreCase) &&
                p.LivePriceEgp is > 0)
            .Select(p => p.LivePriceEgp!.Value)
            .DefaultIfEmpty(0m)
            .Min();

        if (lowestLivePrice > 0m && resolvedReferencePrice != lowestLivePrice)
        {
            await availabilityRepository.UpdateDrugPriceAsync(drug.Id, lowestLivePrice, ct);
            if (_drugSearchEngine is not null)
            {
                await _drugSearchEngine.UpdateDrugPriceAsync(drug.Id, lowestLivePrice, ct);
            }
            resolvedReferencePrice = lowestLivePrice;
        }

        return new DrugAvailabilityResponseDto(
            drug.Id,
            drug.CommercialNameEn,
            drug.CommercialNameAr,
            searchQuery,
            resolvedReferencePrice,
            sortedPharmacies,
            ImageUrl: resolvedImageUrl);
    }

    private async Task<ScrapeOutcome> ScrapePharmacyWithTimeoutAsync(
        int drugId,
        Pharmacy pharmacy,
        PharmacyDrugStock? existingStock,
        DrugSearchContext searchContext,
        Dictionary<string, IPharmacyScraper> scrapersByKey,
        CancellationToken ct)
    {
        var checkedAt = DateTime.UtcNow;

        if (!scrapersByKey.TryGetValue(pharmacy.ScraperKey, out var scraper))
        {
            return new ScrapeOutcome(
                BuildFailureDto(pharmacy, existingStock, checkedAt, $"No scraper registered for '{pharmacy.ScraperKey}'."),
                null,
                null);
        }

        var cooldownKey = GetCooldownCacheKey(pharmacy.ScraperKey);
        if (_memoryCache is not null &&
            _memoryCache.TryGetValue(cooldownKey, out string? cooldownReason) &&
            !string.IsNullOrWhiteSpace(cooldownReason))
        {
            return new ScrapeOutcome(
                BuildFailureDto(
                    pharmacy,
                    existingStock,
                    checkedAt,
                    $"Temporarily skipped for 3 minutes after recent failure: {cooldownReason}"),
                null,
                null);
        }

        ScrapedStockResult scraped;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(ScraperTimeout);

            scraped = await scraper.CheckAvailabilityAsync(searchContext, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            scraped = new ScrapedStockResult(
                pharmacy.ScraperKey,
                IsAvailable: false,
                LivePriceEgp: null,
                ProductUrl: null,
                IsSuccess: false,
                ErrorMessage: "Scraper request timed out after 8 seconds.");
        }
        catch (Exception ex)
        {
            scraped = new ScrapedStockResult(
                pharmacy.ScraperKey,
                IsAvailable: false,
                LivePriceEgp: null,
                ProductUrl: null,
                IsSuccess: false,
                ErrorMessage: ex.Message);
        }

        if (!scraped.IsSuccess)
        {
            if (_memoryCache is not null && ShouldTriggerCooldown(scraped))
            {
                _memoryCache.Set(cooldownKey, scraped.ErrorMessage!, FailureCooldown);
            }

            return new ScrapeOutcome(
                BuildFailureDto(pharmacy, existingStock, checkedAt, scraped.ErrorMessage),
                null,
                null);
        }

        var stock = new PharmacyDrugStock
        {
            DrugId = drugId,
            PharmacyId = pharmacy.Id,
            IsAvailable = scraped.IsAvailable,
            LivePriceEgp = scraped.LivePriceEgp,
            ProductUrl = scraped.ProductUrl,
            LastCheckedAt = checkedAt
        };

        var dto = new PharmacyAvailabilityItemDto(
            pharmacy.Id,
            pharmacy.Name,
            pharmacy.DeliveryFeeEgp,
            scraped.IsAvailable,
            scraped.LivePriceEgp,
            scraped.ProductUrl,
            checkedAt,
            FromCache: false,
            StatusNote: "Live",
            MatchedProductName: scraped.MatchedProductName);

        return new ScrapeOutcome(dto, stock, scraped.ImageUrl);
    }

    private static bool ShouldTriggerCooldown(ScrapedStockResult scraped)
    {
        if (scraped.IsSuccess || string.IsNullOrWhiteSpace(scraped.ErrorMessage))
        {
            return false;
        }

        var message = scraped.ErrorMessage;
        return message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || message.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase)
            || message.Contains("HTTP 429", StringComparison.OrdinalIgnoreCase);
    }

    private static PharmacyAvailabilityItemDto BuildFailureDto(
        Pharmacy pharmacy,
        PharmacyDrugStock? existingStock,
        DateTime checkedAt,
        string? errorDetails)
    {
        return new PharmacyAvailabilityItemDto(
            pharmacy.Id,
            pharmacy.Name,
            pharmacy.DeliveryFeeEgp,
            IsAvailable: existingStock?.IsAvailable ?? false,
            LivePriceEgp: existingStock?.LivePriceEgp,
            ProductUrl: existingStock?.ProductUrl,
            LastCheckedAt: existingStock?.LastCheckedAt ?? checkedAt,
            FromCache: existingStock is not null,
            StatusNote: "ScrapeFailed",
            ErrorDetails: errorDetails);
    }

    private sealed record ScrapeOutcome(
        PharmacyAvailabilityItemDto ItemDto,
        PharmacyDrugStock? StockToUpsert,
        string? ScrapedImageUrl);
}
