using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Application.Services;
using Agzakhana.Core.Entities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Agzakhana.Tests;

public class AvailabilityServiceTests
{
    [Fact]
    public void ScrapingOptions_IsDisabled_MatchesCaseInsensitivelyAndIgnoresWhitespace()
    {
        var options = new ScrapingOptions
        {
            DisabledScrapers = ["  Vezeeta  ", "tay"]
        };

        Assert.True(options.IsDisabled("vezeeta"));
        Assert.True(options.IsDisabled("VEZEETA"));
        Assert.True(options.IsDisabled("Tay"));
        Assert.False(options.IsDisabled("seif"));
        Assert.False(options.IsDisabled(null));
        Assert.False(options.IsDisabled(""));
    }

    [Fact]
    public async Task GetDrugAvailabilityAsync_SkipsDisabledScraperAndFiltersCachedStocks()
    {
        var drug = new Drug { Id = 1, CommercialNameEn = "PANADOL 500 MG", CommercialNameAr = "بانادول" };
        var pharmacies = new List<Pharmacy>
        {
            new() { Id = 1, Name = "Seif Pharmacies", ScraperKey = "seif", DeliveryFeeEgp = 25m, IsActive = true },
            new() { Id = 4, Name = "Vezeeta Pharmacy", ScraperKey = "vezeeta", DeliveryFeeEgp = 25m, IsActive = true }
        };

        // Pre-seed a fresh cached stock row for Vezeeta that MUST be filtered out when disabled
        var cachedStocks = new List<PharmacyDrugStock>
        {
            new()
            {
                Id = 10,
                DrugId = 1,
                PharmacyId = 4,
                IsAvailable = true,
                LivePriceEgp = 12m,
                ProductUrl = "https://www.vezeeta.com/en-eg/pharmacy/panadol",
                LastCheckedAt = DateTime.UtcNow.AddMinutes(-5)
            }
        };

        var seifScraper = new StubScraper("seif", _ => Task.FromResult(
            new ScrapedStockResult("seif", true, 50m, "https://seif-online.com/panadol", true)));
        var vezeetaScraper = new StubScraper("vezeeta", _ => Task.FromResult(
            new ScrapedStockResult("vezeeta", true, 10m, "https://www.vezeeta.com/panadol", true)));

        var options = Options.Create(new ScrapingOptions { DisabledScrapers = ["vezeeta"] });
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var sut = new AvailabilityService(
            new FakeDrugRepository(drug),
            new FakeAvailabilityRepository(pharmacies, cachedStocks),
            [seifScraper, vezeetaScraper],
            scrapingOptions: options,
            memoryCache: cache);

        var result = await sut.GetDrugAvailabilityAsync(1);

        Assert.NotNull(result);
        var item = Assert.Single(result.Pharmacies);
        Assert.Equal("Seif Pharmacies", item.PharmacyName);
        Assert.Equal(50m, item.LivePriceEgp);
        Assert.Equal(1, seifScraper.CallCount);
        Assert.Equal(0, vezeetaScraper.CallCount);
    }

    [Fact]
    public async Task GetDrugAvailabilityAsync_CoalescesConcurrentRequestsForSameDrug()
    {
        var drug = new Drug { Id = 42, CommercialNameEn = "CONCOR 5 MG", CommercialNameAr = "كونكور" };
        var pharmacies = new List<Pharmacy>
        {
            new() { Id = 1, Name = "Seif Pharmacies", ScraperKey = "seif", DeliveryFeeEgp = 25m, IsActive = true }
        };

        var scraperEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScraper = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var seifScraper = new StubScraper("seif", async _ =>
        {
            scraperEntered.TrySetResult();
            await releaseScraper.Task;
            return new ScrapedStockResult("seif", true, 88m, "https://seif-online.com/concor", true);
        });

        var availRepo = new FakeAvailabilityRepository(pharmacies, []);
        var coalescer = new AvailabilityRequestCoalescer();
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var sut1 = new AvailabilityService(
            new FakeDrugRepository(drug),
            availRepo,
            [seifScraper],
            memoryCache: cache,
            coalescer: coalescer);

        var sut2 = new AvailabilityService(
            new FakeDrugRepository(drug),
            availRepo,
            [seifScraper],
            memoryCache: cache,
            coalescer: coalescer);

        var task1 = sut1.GetDrugAvailabilityAsync(42);
        await scraperEntered.Task;
        var task2 = sut2.GetDrugAvailabilityAsync(42);

        releaseScraper.SetResult();
        var results = await Task.WhenAll(task1, task2);

        Assert.NotNull(results[0]);
        Assert.NotNull(results[1]);
        Assert.Equal(88m, results[0]!.Pharmacies[0].LivePriceEgp);
        Assert.Equal(88m, results[1]!.Pharmacies[0].LivePriceEgp);
        Assert.Equal(1, seifScraper.CallCount);
        Assert.Equal(1, availRepo.UpsertCount);
    }

    [Theory]
    [InlineData("Blocked by site protection (HTTP 403).")]
    [InlineData("Blocked by site protection (HTTP 429).")]
    [InlineData("Request timed out.")]
    public async Task GetDrugAvailabilityAsync_TriggersCooldownAfterTimeoutOrBlock(string errorMessage)
    {
        var drug1 = new Drug { Id = 1, CommercialNameEn = "PANADOL", CommercialNameAr = "بانادول" };
        var drug2 = new Drug { Id = 2, CommercialNameEn = "BRUFEN", CommercialNameAr = "بروفين" };
        var pharmacies = new List<Pharmacy>
        {
            new() { Id = 1, Name = "Seif Pharmacies", ScraperKey = "seif", DeliveryFeeEgp = 25m, IsActive = true }
        };

        var failingScraper = new StubScraper("seif", _ => Task.FromResult(
            new ScrapedStockResult("seif", false, null, null, IsSuccess: false, ErrorMessage: errorMessage)));

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = new AvailabilityService(
            new FakeDrugRepository(drug1, drug2),
            new FakeAvailabilityRepository(pharmacies, []),
            [failingScraper],
            memoryCache: cache);

        var first = await sut.GetDrugAvailabilityAsync(1);
        var second = await sut.GetDrugAvailabilityAsync(2);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(1, failingScraper.CallCount);
        Assert.Equal("ScrapeFailed", second.Pharmacies[0].StatusNote);
        Assert.Contains("Temporarily skipped", second.Pharmacies[0].ErrorDetails);
    }

    private sealed class StubScraper : IPharmacyScraper
    {
        private readonly Func<CancellationToken, Task<ScrapedStockResult>> _handler;
        private int _callCount;

        public StubScraper(string key, Func<CancellationToken, Task<ScrapedStockResult>> handler)
        {
            ScraperKey = key;
            _handler = handler;
        }

        public string ScraperKey { get; }
        public int CallCount => Volatile.Read(ref _callCount);

        public Task<ScrapedStockResult> CheckAvailabilityAsync(DrugSearchContext context, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return _handler(ct);
        }
    }

    private sealed class FakeDrugRepository : IDrugRepository
    {
        private readonly Dictionary<int, Drug> _drugs;

        public FakeDrugRepository(params Drug[] drugs) =>
            _drugs = drugs.ToDictionary(d => d.Id);

        public Task<Drug?> GetByIdWithIngredientsAsync(int id, CancellationToken ct = default) =>
            Task.FromResult(_drugs.TryGetValue(id, out var drug) ? drug : null);

        public Task<(List<Drug> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult((new List<Drug>(), 0));

        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> SearchGroupedBrandsAsync(string query, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult((new List<GroupedDrugCardDto>(), 0));

        public Task<List<GroupedDrugCardDto>> GetGroupedBrandsByDrugIdsAsync(IReadOnlyList<int> orderedDrugIds, CancellationToken ct = default) =>
            Task.FromResult(new List<GroupedDrugCardDto>());

        public Task<List<GroupedDrugCardDto>> GetPopularBrandsAsync(IReadOnlyList<string> brandSlugs, CancellationToken ct = default) =>
            Task.FromResult(new List<GroupedDrugCardDto>());

        public Task<List<DrugVariantDto>> GetSiblingVariantsAsync(int brandId, CancellationToken ct = default) =>
            Task.FromResult(new List<DrugVariantDto>());

        public Task<List<Drug>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
            Task.FromResult(ids.Where(_drugs.ContainsKey).Select(id => _drugs[id]).ToList());

        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> GetGroupedAlternativesAsync(
            int excludeDrugId,
            string normalizedIngredientsKey,
            string? concentration,
            string? route,
            decimal? targetPriceEgp,
            bool cheaperOnly,
            int page,
            int pageSize,
            CancellationToken ct = default) =>
            Task.FromResult((new List<GroupedDrugCardDto>(), 0));

        public Task<List<DrugSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<DrugSearchDocument>());

        public Task<string?> GetImageUrlByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);

        public Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeAvailabilityRepository : IAvailabilityRepository
    {
        private readonly List<Pharmacy> _pharmacies;
        private readonly List<PharmacyDrugStock> _stocks;
        private int _upsertCount;

        public FakeAvailabilityRepository(List<Pharmacy> pharmacies, List<PharmacyDrugStock> stocks)
        {
            _pharmacies = pharmacies;
            _stocks = stocks;
        }

        public int UpsertCount => Volatile.Read(ref _upsertCount);

        public Task<List<Pharmacy>> GetActivePharmaciesAsync(CancellationToken ct = default) =>
            Task.FromResult(_pharmacies);

        public Task<List<PharmacyDrugStock>> GetStocksByDrugIdAsync(int drugId, CancellationToken ct = default) =>
            Task.FromResult(_stocks.Where(s => s.DrugId == drugId).ToList());

        public Task UpsertStocksAsync(List<PharmacyDrugStock> stocks, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _upsertCount);
            return Task.CompletedTask;
        }

        public Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task UpdateDrugPriceAsync(int drugId, decimal livePriceEgp, CancellationToken ct = default) =>
            Task.CompletedTask;
    }
}
