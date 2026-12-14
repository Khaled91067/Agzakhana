using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Application.Validation;
using Agzakhana.Core.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Agzakhana.Application.Services;

public class AvailabilityService : IAvailabilityService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan ScraperTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromMinutes(3);

    private static readonly IReadOnlyDictionary<string, double> EmptyDistances =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

    private readonly IDrugRepository _drugRepository;
    private readonly IAvailabilityRepository _availabilityRepository;
    private readonly IReadOnlyList<IPharmacyScraper> _scrapers;
    private readonly IDrugSearchEngine? _drugSearchEngine;
    private readonly ScrapingOptions _scrapingOptions;
    private readonly IBoundedMemoryCache? _boundedCache;
    private readonly AvailabilityRequestCoalescer _coalescer;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IPharmacyBranchLocator? _branchLocator;

    public AvailabilityService(
        IDrugRepository drugRepository,
        IAvailabilityRepository availabilityRepository,
        IEnumerable<IPharmacyScraper> scrapers,
        IDrugSearchEngine? drugSearchEngine = null,
        IOptions<ScrapingOptions>? scrapingOptions = null,
        AvailabilityRequestCoalescer? coalescer = null,
        IServiceScopeFactory? scopeFactory = null,
        IPharmacyBranchLocator? branchLocator = null,
        IBoundedMemoryCache? boundedCache = null)
    {
        _drugRepository = drugRepository;
        _availabilityRepository = availabilityRepository;
        _scrapers = scrapers.ToList();
        _drugSearchEngine = drugSearchEngine;
        _scrapingOptions = scrapingOptions?.Value ?? new ScrapingOptions();
        _boundedCache = boundedCache;
        _coalescer = coalescer ?? new AvailabilityRequestCoalescer();
        _scopeFactory = scopeFactory;
        _branchLocator = branchLocator;
    }

    public static string GetCooldownCacheKey(string scraperKey) =>
        $"scraper-cooldown:{scraperKey.Trim().ToLowerInvariant()}";

    public async Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
        int drugId,
        bool forceRefresh = false,
        double? lat = null,
        double? lng = null,
        bool pickupOnly = false,
        CancellationToken ct = default)
    {
        var hasCoordinates = CoordinateValidator.HasValidPair(lat, lng);

        var availabilityTask = _coalescer.GetOrRunAsync(
            drugId,
            forceRefresh,
            () => ExecuteInIsolatedScopeAsync(drugId, forceRefresh),
            ct);

        var distancesTask = hasCoordinates && _branchLocator is not null
            ? _branchLocator.GetNearestBranchDistancesAsync(lat!.Value, lng!.Value, ct)
            : Task.FromResult(EmptyDistances);

        await Task.WhenAll(availabilityTask, distancesTask);

        var baseResult = await availabilityTask;
        if (baseResult is null)
        {
            return null;
        }

        var distances = await distancesTask;
        if (!hasCoordinates && !pickupOnly)
        {
            return baseResult with { Pharmacies = new List<PharmacyAvailabilityItemDto>(baseResult.Pharmacies) };
        }

        var projected = ProjectPharmacies(baseResult.Pharmacies, distances, pickupOnly);
        return baseResult with { Pharmacies = projected };
    }

    private static List<PharmacyAvailabilityItemDto> ProjectPharmacies(
        List<PharmacyAvailabilityItemDto> source,
        IReadOnlyDictionary<string, double> distances,
        bool pickupOnly)
    {
        var filtered = source
            .Where(p => !pickupOnly || !p.IsOnlineOnly)
            .Select(p =>
                !p.IsOnlineOnly && distances.TryGetValue(p.ScraperKey, out var km)
                    ? p with { NearestDistanceKm = km }
                    : p)
            .ToList();

        return filtered
            .OrderByDescending(p => p.IsAvailable)
            .ThenBy(p => p.LivePriceEgp.HasValue ? 0 : 1)
            .ThenBy(p => p.LivePriceEgp)
            .ThenBy(p => ProximityHelper.GetTier(p.IsOnlineOnly, p.NearestDistanceKm))
            .ThenBy(p => p.NearestDistanceKm ?? double.MaxValue)
            .ThenBy(p => p.PharmacyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
        var drug = await drugRepository.GetAvailabilityTargetByIdAsync(drugId, ct);
        if (drug is null)
        {
            return null;
        }

        var searchContext = DrugSearchContext.From(drug.CommercialNameEn, drug.CommercialNameAr, drug.Concentration);
        var activePharmacies = (await availabilityRepository.GetActivePharmaciesAsync(ct))
            .Where(p => !_scrapingOptions.IsDisabled(p.ScraperKey))
            .ToList();

        var (results, pharmaciesToScrape) = await PartitionPharmaciesByCacheTtlAsync(
            drugId, forceRefresh, activePharmacies, availabilityRepository, ct);

        var scrapedImageUrl = await ScrapeAndPersistStocksAsync(
            drug.Id, searchContext, pharmaciesToScrape, results, availabilityRepository, ct);

        var sortedPharmacies = results
            .OrderByDescending(p => p.IsAvailable)
            .ThenBy(p => p.LivePriceEgp.HasValue ? 0 : 1)
            .ThenBy(p => p.LivePriceEgp)
            .ThenBy(p => p.PharmacyName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var (resolvedImageUrl, resolvedReferencePrice) = await SyncCatalogImageAndLowestPriceAsync(
            drug, scrapedImageUrl, sortedPharmacies, drugRepository, availabilityRepository, ct);

        return new DrugAvailabilityResponseDto(
            drug.Id,
            drug.CommercialNameEn,
            drug.CommercialNameAr,
            searchContext.CleanedQueryEn,
            resolvedReferencePrice,
            sortedPharmacies,
            ImageUrl: resolvedImageUrl);
    }

    private static async Task<(List<PharmacyAvailabilityItemDto> CachedResults, List<(Pharmacy Pharmacy, PharmacyDrugStock? ExistingStock)> StalePharmacies)>
        PartitionPharmaciesByCacheTtlAsync(
            int drugId,
            bool forceRefresh,
            IReadOnlyList<Pharmacy> activePharmacies,
            IAvailabilityRepository availabilityRepository,
            CancellationToken ct)
    {
        var activePharmacyIds = activePharmacies.Select(p => p.Id).ToHashSet();
        var existingStocks = (await availabilityRepository.GetStocksByDrugIdAsync(drugId, ct))
            .Where(s => activePharmacyIds.Contains(s.PharmacyId))
            .ToDictionary(s => s.PharmacyId);

        var now = DateTime.UtcNow;
        var results = new List<PharmacyAvailabilityItemDto>(activePharmacies.Count);
        var pharmaciesToScrape = new List<(Pharmacy Pharmacy, PharmacyDrugStock? ExistingStock)>();

        foreach (var pharmacy in activePharmacies)
        {
            existingStocks.TryGetValue(pharmacy.Id, out var cachedStock);

            if (!forceRefresh && cachedStock is not null && (now - cachedStock.LastCheckedAt) < CacheTtl)
            {
                results.Add(new PharmacyAvailabilityItemDto(
                    pharmacy.Id,
                    pharmacy.Name,
                    pharmacy.ScraperKey,
                    pharmacy.IsOnlineOnly,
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

        return (results, pharmaciesToScrape);
    }

    private async Task<string?> ScrapeAndPersistStocksAsync(
        int drugId,
        DrugSearchContext searchContext,
        IReadOnlyList<(Pharmacy Pharmacy, PharmacyDrugStock? ExistingStock)> pharmaciesToScrape,
        List<PharmacyAvailabilityItemDto> results,
        IAvailabilityRepository availabilityRepository,
        CancellationToken ct)
    {
        if (pharmaciesToScrape.Count == 0)
        {
            return null;
        }

        var scrapersByKey = _scrapers
            .Where(s => !_scrapingOptions.IsDisabled(s.ScraperKey))
            .GroupBy(s => s.ScraperKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var scrapeTasks = pharmaciesToScrape
            .Select(item => ScrapePharmacyWithTimeoutAsync(
                drugId,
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

        return scrapeOutcomes
            .Where(o => o.ScrapedImageUrl is not null)
            .OrderByDescending(o => o.ItemDto.IsAvailable)
            .Select(o => o.ScrapedImageUrl)
            .FirstOrDefault();
    }

    private async Task<(string? ImageUrl, decimal? ReferencePriceEgp)> SyncCatalogImageAndLowestPriceAsync(
        DrugAvailabilityTargetDto drug,
        string? candidateImageUrl,
        IReadOnlyList<PharmacyAvailabilityItemDto> sortedPharmacies,
        IDrugRepository drugRepository,
        IAvailabilityRepository availabilityRepository,
        CancellationToken ct)
    {
        var resolvedImageUrl = drug.ImageUrl;
        if (string.IsNullOrWhiteSpace(resolvedImageUrl) && !string.IsNullOrWhiteSpace(candidateImageUrl))
        {
            await drugRepository.UpdateDrugImageUrlIfEmptyAsync(drug.Id, candidateImageUrl, ct);
            if (_drugSearchEngine is not null)
            {
                await _drugSearchEngine.UpdateDrugImageAsync(drug.Id, candidateImageUrl, ct);
            }
            resolvedImageUrl = candidateImageUrl;
        }

        var resolvedReferencePrice = drug.ReferencePriceEgp;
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

        return (resolvedImageUrl, resolvedReferencePrice);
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
        if (TryGetCooldownReason(cooldownKey, out var cooldownReason))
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
            if (ShouldTriggerCooldown(scraped))
            {
                SetCooldownReason(cooldownKey, scraped.ErrorMessage!);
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
            pharmacy.ScraperKey,
            pharmacy.IsOnlineOnly,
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
            pharmacy.ScraperKey,
            pharmacy.IsOnlineOnly,
            IsAvailable: existingStock?.IsAvailable ?? false,
            LivePriceEgp: existingStock?.LivePriceEgp,
            ProductUrl: existingStock?.ProductUrl,
            LastCheckedAt: existingStock?.LastCheckedAt ?? checkedAt,
            FromCache: existingStock is not null,
            StatusNote: "ScrapeFailed",
            ErrorDetails: errorDetails);
    }

    private bool TryGetCooldownReason(string cooldownKey, out string? reason)
    {
        if (_boundedCache is not null && _boundedCache.TryGetValue(cooldownKey, out reason) && !string.IsNullOrWhiteSpace(reason))
        {
            return true;
        }

        reason = null;
        return false;
    }

    private void SetCooldownReason(string cooldownKey, string reason) =>
        _boundedCache?.Set(cooldownKey, reason, FailureCooldown);

    private sealed record ScrapeOutcome(
        PharmacyAvailabilityItemDto ItemDto,
        PharmacyDrugStock? StockToUpsert,
        string? ScrapedImageUrl);
}
