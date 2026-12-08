using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Services;
using Microsoft.Extensions.Caching.Memory;

namespace Agzakhana.Tests;

public class OrderOptimizerServiceTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task OptimizeAsync_ConsolidatesToSinglePharmacy_WhenDeliveryFeeOutweighsSmallPriceDiscount()
    {
        // Arrange:
        // Seif (delivery 25): Panadol 55, Brufen 48, Antinal 38 -> single-pharmacy total = 141 + 25 = 166
        // Al Fouad (delivery 20): Panadol 50, Brufen OOS, Antinal 35 -> split with Seif = (50+35+20) + (48+25) = 178
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [1] = BuildAvailability(1, "PANADOL", "بانادول",
                Offer(1, "Seif Pharmacies", 25m, true, 55m),
                Offer(2, "Chefaa", 30m, true, 62m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 50m)),
            [2] = BuildAvailability(2, "BRUFEN", "بروفين",
                Offer(1, "Seif Pharmacies", 25m, true, 48m),
                Offer(2, "Chefaa", 30m, true, 55m),
                Offer(3, "Al Fouad Pharmacies", 20m, false, null)),
            [3] = BuildAvailability(3, "ANTINAL", "أنتينال",
                Offer(1, "Seif Pharmacies", 25m, true, 38m),
                Offer(2, "Chefaa", 30m, true, 42m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 35m))
        });

        var sut = new OrderOptimizerService(
            new FakeDrugService(),
            availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([1, 2, 3], AllowAlternatives: true));

        // Assert
        Assert.Equal(1, result.PharmaciesCount);
        Assert.Single(result.PharmacyOrders);
        Assert.Equal("Seif Pharmacies", result.PharmacyOrders[0].PharmacyName);
        Assert.Equal(3, result.PharmacyOrders[0].Items.Count);
        Assert.Equal(141m, result.TotalDrugsCostEgp);
        Assert.Equal(25m, result.TotalDeliveryFeesEgp);
        Assert.Equal(166m, result.GrandTotalEgp);
        Assert.True(result.EstimatedSavingsEgp > 0m);
        Assert.Empty(result.UnfulfilledDrugs);
    }

    [Fact]
    public async Task OptimizeAsync_SplitsAcrossMultiplePharmacies_WhenPriceSavingsExceedExtraDeliveryFee()
    {
        // Arrange:
        // Drug A: Seif = 200, Al Fouad = 100 (100 EGP cheaper at Al Fouad!)
        // Drug B: Seif = 100, Al Fouad = 200 (100 EGP cheaper at Seif!)
        // Single pharmacy: Seif = 300 + 25 = 325, Al Fouad = 300 + 20 = 320
        // Split: Seif (100 + 25) + Al Fouad (100 + 20) = 245 (saves 75 EGP!)
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [10] = BuildAvailability(10, "DRUG A", "دواء أ",
                Offer(1, "Seif Pharmacies", 25m, true, 200m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 100m)),
            [11] = BuildAvailability(11, "DRUG B", "دواء ب",
                Offer(1, "Seif Pharmacies", 25m, true, 100m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 200m))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([10, 11], AllowAlternatives: false));

        // Assert
        Assert.Equal(2, result.PharmaciesCount);
        Assert.Equal(200m, result.TotalDrugsCostEgp);
        Assert.Equal(45m, result.TotalDeliveryFeesEgp);
        Assert.Equal(245m, result.GrandTotalEgp);
        Assert.True(result.EstimatedSavingsEgp >= 75m);
    }

    [Fact]
    public async Task OptimizeAsync_SplitsAcrossMultiplePharmacies_WhenDrugsAreExclusivelyStockedAtDifferentPharmacies()
    {
        // Arrange: CONCOR only at Seif (88 + 25), CATAFLAM only at Al Fouad (59 + 20) and Chefaa (64 + 30)
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [20] = BuildAvailability(20, "CONCOR 5 MG", "كونكور",
                Offer(1, "Seif Pharmacies", 25m, true, 88m),
                Offer(2, "Chefaa", 30m, false, null),
                Offer(3, "Al Fouad Pharmacies", 20m, false, null)),
            [21] = BuildAvailability(21, "CATAFLAM 50 MG", "كتافلام",
                Offer(1, "Seif Pharmacies", 25m, false, null),
                Offer(2, "Chefaa", 30m, true, 64m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 59m))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([20, 21], AllowAlternatives: false));

        // Assert
        Assert.Equal(2, result.PharmaciesCount);
        Assert.Equal(147m, result.TotalDrugsCostEgp);
        Assert.Equal(45m, result.TotalDeliveryFeesEgp);
        Assert.Equal(192m, result.GrandTotalEgp);
        Assert.Contains(result.PharmacyOrders, p => p.PharmacyName == "Seif Pharmacies");
        Assert.Contains(result.PharmacyOrders, p => p.PharmacyName == "Al Fouad Pharmacies");
    }

    [Fact]
    public async Task OptimizeAsync_SubstitutesOutOfStockDrug_WhenAllowAlternativesIsTrue()
    {
        // Arrange: AMOCLAWIN (id 100) is OOS everywhere; CURAM (id 101) is cheapest alternative and in stock
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [100] = BuildAvailability(100, "AMOCLAWIN 1 GM", "أموكلاوين",
                Offer(1, "Seif Pharmacies", 25m, false, null),
                Offer(2, "Chefaa", 30m, false, null),
                Offer(3, "Al Fouad Pharmacies", 20m, false, null)),
            [101] = BuildAvailability(101, "CURAM 1 GM", "كيورام",
                Offer(1, "Seif Pharmacies", 25m, true, 112m),
                Offer(2, "Chefaa", 30m, true, 120m),
                Offer(3, "Al Fouad Pharmacies", 20m, true, 108m))
        });

        var drugService = new FakeDrugService(new Dictionary<int, DrugAlternativesResponseDto>
        {
            [100] = new DrugAlternativesResponseDto(
                new DrugDetailsDto(100, "AMOCLAWIN 1 GM", "أموكلاوين", null, "1 GM", "ORAL.SOLID", null, null, 34.5m, true, ["AMOXICILLIN", "CLAVULANIC ACID"]),
                "Exact",
                null,
                PagedResultDto<GroupedDrugCardDto>.Create(
                    [
                        new GroupedDrugCardDto(
                            BrandId: 1,
                            BaseBrandName: "CURAM",
                            BaseBrandNameAr: "كيورام",
                            ScientificNameRaw: "AMOXICILLIN + CLAVULANIC ACID",
                            CategorySlug: "antibiotics",
                            CategoryNameEn: "Antibiotics",
                            CategoryNameAr: "مضادات حيوية",
                            ImageUrl: null,
                            MinPrice: 108m,
                            MaxPrice: 108m,
                            Variants:
                            [
                                new DrugVariantDto(101, "CURAM 1 GM", "كيورام", "1 GM • 14 Tabs", "1 GM", "ORAL.SOLID", 108m, null, "in_stock", -73.5m)
                            ])
                    ],
                    1,
                    12,
                    1))
        });

        var sut = new OrderOptimizerService(drugService, availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([100], AllowAlternatives: true));

        // Assert
        Assert.Empty(result.UnfulfilledDrugs);
        Assert.Single(result.PharmacyOrders);
        var plannedItem = Assert.Single(result.PharmacyOrders[0].Items);
        Assert.True(plannedItem.IsSubstituted);
        Assert.Equal(100, plannedItem.RequestedDrugId);
        Assert.Equal(101, plannedItem.FulfilledDrugId);
        Assert.Equal("CURAM 1 GM", plannedItem.FulfilledDrugNameEn);
        Assert.Equal("Al Fouad Pharmacies", result.PharmacyOrders[0].PharmacyName);
        Assert.Equal(128m, result.GrandTotalEgp); // 108 + 20 delivery
    }

    [Fact]
    public async Task OptimizeAsync_AddsToUnfulfilledDrugs_WhenAllowAlternativesIsFalse()
    {
        // Arrange: AMOCLAWIN (id 100) is OOS everywhere, AllowAlternatives = false
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [100] = BuildAvailability(100, "AMOCLAWIN 1 GM", "أموكلاوين",
                Offer(1, "Seif Pharmacies", 25m, false, null),
                Offer(2, "Chefaa", 30m, false, null),
                Offer(3, "Al Fouad Pharmacies", 20m, false, null))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([100], AllowAlternatives: false));

        // Assert
        Assert.Empty(result.PharmacyOrders);
        Assert.Equal(0, result.PharmaciesCount);
        Assert.Equal(0m, result.GrandTotalEgp);
        var unfulfilled = Assert.Single(result.UnfulfilledDrugs);
        Assert.Equal(100, unfulfilled.DrugId);
        Assert.Equal("AMOCLAWIN 1 GM", unfulfilled.CommercialNameEn);
    }

    [Fact]
    public async Task GetSamplePrescriptionsAsync_CachesResultsInMemoryCache()
    {
        var searchCallCount = 0;
        var drugService = new CountingSearchDrugService(query =>
        {
            var id = Interlocked.Increment(ref searchCallCount);
            return new DrugSearchItemDto(id, query, query, null, "ORAL", null, 50m);
        });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = new OrderOptimizerService(
            drugService,
            new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>()),
            memoryCache: cache);

        var first = await sut.GetSamplePrescriptionsAsync();
        var callsAfterFirst = searchCallCount;
        var second = await sut.GetSamplePrescriptionsAsync();

        Assert.Equal(3, first.Count);
        Assert.Same(first, second);
        Assert.Equal(callsAfterFirst, searchCallCount);
    }

    [Fact]
    public async Task OptimizeAsync_RunsLookupsConcurrentlyUpToMaxConcurrencyCap()
    {
        var active = 0;
        var maxObserved = 0;
        var availability = new DelayedAvailabilityService(async (drugId, ct) =>
        {
            var current = Interlocked.Increment(ref active);
            int prev;
            do
            {
                prev = Volatile.Read(ref maxObserved);
            } while (current > prev && Interlocked.CompareExchange(ref maxObserved, current, prev) != prev);

            await Task.Delay(50, ct);
            Interlocked.Decrement(ref active);

            return BuildAvailability(drugId, $"DRUG {drugId}", $"دواء {drugId}",
                Offer(1, "Seif Pharmacies", 25m, true, 10m));
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([1, 2, 3, 4, 5, 6], AllowAlternatives: false));

        Assert.Equal(1, result.PharmaciesCount);
        Assert.Equal(60m, result.TotalDrugsCostEgp);
        Assert.InRange(maxObserved, 2, 4);
    }

    private static DrugAvailabilityResponseDto BuildAvailability(
        int drugId,
        string nameEn,
        string nameAr,
        params PharmacyAvailabilityItemDto[] offers) =>
        new(drugId, nameEn, nameAr, nameEn, null, offers.ToList());

    private static PharmacyAvailabilityItemDto Offer(
        int pharmacyId,
        string name,
        decimal deliveryFee,
        bool isAvailable,
        decimal? price) =>
        new(
            pharmacyId,
            name,
            deliveryFee,
            isAvailable,
            price,
            isAvailable ? $"https://example.com/{pharmacyId}" : null,
            FixedNow,
            FromCache: false,
            StatusNote: "Live");

    private sealed class CountingSearchDrugService : IDrugService
    {
        private readonly Func<string, DrugSearchItemDto> _factory;

        public CountingSearchDrugService(Func<string, DrugSearchItemDto> factory) => _factory = factory;

        public Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(string query, int page = 1, int pageSize = 10, CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<DrugSearchItemDto>.Create([_factory(query)], page, pageSize, 1));

        public Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(string query, int page = 1, int pageSize = 10, CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<GroupedDrugCardDto>.Create(Array.Empty<GroupedDrugCardDto>(), page, pageSize, 0));

        public Task<IReadOnlyList<GroupedDrugCardDto>> GetPopularBrandsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<GroupedDrugCardDto>>(Array.Empty<GroupedDrugCardDto>());

        public Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<DrugDetailsDto?>(null);

        public Task<DrugAlternativesResponseDto?> GetAlternativesAsync(int id, int page = 1, int pageSize = 12, bool cheaperOnly = false, bool exactConcentration = false, CancellationToken ct = default) =>
            Task.FromResult<DrugAlternativesResponseDto?>(null);
    }

    private sealed class DelayedAvailabilityService : IAvailabilityService
    {
        private readonly Func<int, CancellationToken, Task<DrugAvailabilityResponseDto?>> _handler;

        public DelayedAvailabilityService(Func<int, CancellationToken, Task<DrugAvailabilityResponseDto?>> handler) =>
            _handler = handler;

        public Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(int drugId, bool forceRefresh = false, CancellationToken ct = default) =>
            _handler(drugId, ct);
    }

    private sealed class FakeAvailabilityService : IAvailabilityService
    {
        private readonly Dictionary<int, DrugAvailabilityResponseDto> _map;

        public FakeAvailabilityService(Dictionary<int, DrugAvailabilityResponseDto> map) => _map = map;

        public Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
            int drugId,
            bool forceRefresh = false,
            CancellationToken ct = default) =>
            Task.FromResult(_map.TryGetValue(drugId, out var res) ? res : null);
    }

    private sealed class FakeDrugService : IDrugService
    {
        private readonly Dictionary<int, DrugAlternativesResponseDto> _alternatives;

        public FakeDrugService(Dictionary<int, DrugAlternativesResponseDto>? alternatives = null) =>
            _alternatives = alternatives ?? new Dictionary<int, DrugAlternativesResponseDto>();

        public Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(
            string query,
            int page = 1,
            int pageSize = 10,
            CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<DrugSearchItemDto>.Create(Array.Empty<DrugSearchItemDto>(), page, pageSize, 0));

        public Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(
            string query,
            int page = 1,
            int pageSize = 10,
            CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<GroupedDrugCardDto>.Create(Array.Empty<GroupedDrugCardDto>(), page, pageSize, 0));

        public Task<IReadOnlyList<GroupedDrugCardDto>> GetPopularBrandsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<GroupedDrugCardDto>>(Array.Empty<GroupedDrugCardDto>());

        public Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<DrugDetailsDto?>(null);

        public Task<DrugAlternativesResponseDto?> GetAlternativesAsync(
            int id,
            int page = 1,
            int pageSize = 12,
            bool cheaperOnly = false,
            bool exactConcentration = false,
            CancellationToken ct = default) =>
            Task.FromResult(_alternatives.TryGetValue(id, out var res) ? res : null);
    }
}
