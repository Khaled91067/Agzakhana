using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Services;
using Agzakhana.Infrastructure.Caching;

namespace Agzakhana.Tests;

public class OrderOptimizerServiceTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task OptimizeAsync_ConsolidatesToSinglePharmacy_WhenAllMedicationsHaveEqualTotalPrice()
    {
        // Arrange:
        // Seif: Panadol 50, Brufen 48, Antinal 35 -> single-pharmacy total = 133 (1 stop)
        // Al Fouad: Panadol 50, Brufen OOS, Antinal 35 -> split with Seif = 133 (2 stops)
        // Secondary objective (fewest stops) prefers Seif (1 pharmacy).
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [1] = BuildAvailability(1, "PANADOL", "بانادول",
                Offer(1, "Seif Pharmacies", "seif", false, true, 50m),
                Offer(2, "Chefaa", "chefaa", true, true, 62m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 50m)),
            [2] = BuildAvailability(2, "BRUFEN", "بروفين",
                Offer(1, "Seif Pharmacies", "seif", false, true, 48m),
                Offer(2, "Chefaa", "chefaa", true, true, 55m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, false, null)),
            [3] = BuildAvailability(3, "ANTINAL", "أنتينال",
                Offer(1, "Seif Pharmacies", "seif", false, true, 35m),
                Offer(2, "Chefaa", "chefaa", true, true, 42m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 35m))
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
        Assert.Equal(133m, result.TotalDrugsCostEgp);
        Assert.True(result.EstimatedSavingsEgp > 0m);
        Assert.Empty(result.UnfulfilledDrugs);
    }

    [Fact]
    public async Task OptimizeAsync_SplitsAcrossMultiplePharmacies_WhenMedicationPricesAreLowerAtDifferentChains()
    {
        // Arrange:
        // Drug A: Seif = 200, Al Fouad = 100
        // Drug B: Seif = 100, Al Fouad = 200
        // Split: Seif (100) + Al Fouad (100) = 200 (vs single-pharmacy 300 -> saves 100 EGP).
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [10] = BuildAvailability(10, "DRUG A", "دواء أ",
                Offer(1, "Seif Pharmacies", "seif", false, true, 200m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 100m)),
            [11] = BuildAvailability(11, "DRUG B", "دواء ب",
                Offer(1, "Seif Pharmacies", "seif", false, true, 100m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 200m))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([10, 11], AllowAlternatives: false));

        // Assert
        Assert.Equal(2, result.PharmaciesCount);
        Assert.Equal(200m, result.TotalDrugsCostEgp);
        Assert.True(result.EstimatedSavingsEgp >= 100m);
    }

    [Fact]
    public async Task OptimizeAsync_SplitsAcrossMultiplePharmacies_WhenDrugsAreExclusivelyStockedAtDifferentPharmacies()
    {
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [20] = BuildAvailability(20, "CONCOR 5 MG", "كونكور",
                Offer(1, "Seif Pharmacies", "seif", false, true, 88m),
                Offer(2, "Chefaa", "chefaa", true, false, null),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, false, null)),
            [21] = BuildAvailability(21, "CATAFLAM 50 MG", "كتافلام",
                Offer(1, "Seif Pharmacies", "seif", false, false, null),
                Offer(2, "Chefaa", "chefaa", true, true, 64m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 59m))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        // Act
        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([20, 21], AllowAlternatives: false));

        // Assert
        Assert.Equal(2, result.PharmaciesCount);
        Assert.Equal(147m, result.TotalDrugsCostEgp);
        Assert.Contains(result.PharmacyOrders, p => p.PharmacyName == "Seif Pharmacies");
        Assert.Contains(result.PharmacyOrders, p => p.PharmacyName == "Al Fouad Pharmacies");
    }

    [Fact]
    public async Task OptimizeAsync_PrefersCloserPhysicalChain_OnExactPriceAndStopTie()
    {
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [1] = BuildAvailability(1, "PANADOL", "بانادول",
                Offer(1, "Seif Pharmacies", "seif", false, true, 55m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 55m))
        });

        var locator = new FakeBranchLocator(new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["seif"] = 4.1,
            ["alfouad"] = 0.6
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability, branchLocator: locator);

        var result = await sut.OptimizeAsync(
            new OptimizeOrderRequestDto([1], AllowAlternatives: false, ForceRefresh: false, Lat: 30.0444, Lng: 31.2357));

        var order = Assert.Single(result.PharmacyOrders);
        Assert.Equal("Al Fouad Pharmacies", order.PharmacyName);
        Assert.Equal(0.6, order.NearestDistanceKm);
        Assert.Equal(55m, result.TotalDrugsCostEgp);
    }

    [Fact]
    public async Task OptimizeAsync_PrefersPhysicalChainOverOnlineOnly_OnExactPriceAndStopTie()
    {
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [1] = BuildAvailability(1, "PANADOL", "بانادول",
                Offer(2, "Chefaa", "chefaa", isOnlineOnly: true, isAvailable: true, price: 55m),
                Offer(5, "Tay Pharmacies", "tay", isOnlineOnly: false, isAvailable: true, price: 55m))
        });

        var locator = new FakeBranchLocator(new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["tay"] = 1.9
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability, branchLocator: locator);

        var result = await sut.OptimizeAsync(
            new OptimizeOrderRequestDto([1], AllowAlternatives: false, ForceRefresh: false, Lat: 30.0444, Lng: 31.2357));

        var order = Assert.Single(result.PharmacyOrders);
        Assert.Equal("Tay Pharmacies", order.PharmacyName);
        Assert.False(order.IsOnlineOnly);
        Assert.Equal(1.9, order.NearestDistanceKm);
    }

    [Fact]
    public async Task OptimizeAsync_ExcludesOnlineOnlyPharmacies_WhenPickupOnlyIsTrue()
    {
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [1] = BuildAvailability(1, "PANADOL", "بانادول",
                Offer(2, "Chefaa", "chefaa", isOnlineOnly: true, isAvailable: true, price: 45m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", isOnlineOnly: false, isAvailable: false, price: null)),
            [2] = BuildAvailability(2, "CONCOR 5 MG", "كونكور",
                Offer(2, "Chefaa", "chefaa", isOnlineOnly: true, isAvailable: true, price: 80m),
                Offer(1, "Seif Pharmacies", "seif", isOnlineOnly: false, isAvailable: true, price: 88m))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        var result = await sut.OptimizeAsync(
            new OptimizeOrderRequestDto([1, 2], AllowAlternatives: false, PickupOnly: true));

        var order = Assert.Single(result.PharmacyOrders);
        Assert.Equal("Seif Pharmacies", order.PharmacyName);
        Assert.Equal(88m, result.TotalDrugsCostEgp);

        var unfulfilled = Assert.Single(result.UnfulfilledDrugs);
        Assert.Equal(1, unfulfilled.DrugId);
        Assert.Contains("online-only", unfulfilled.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OptimizeAsync_ThrowsArgumentException_WhenOnlyOneCoordinateProvided()
    {
        var sut = new OrderOptimizerService(
            new FakeDrugService(),
            new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>()));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.OptimizeAsync(new OptimizeOrderRequestDto([1], Lat: 30.0444, Lng: null)));
    }

    [Fact]
    public async Task OptimizeAsync_SubstitutesOutOfStockDrug_WhenAllowAlternativesIsTrue()
    {
        // Arrange: AMOCLAWIN (id 100) is OOS everywhere; CURAM (id 101) is cheapest alternative and in stock
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [100] = BuildAvailability(100, "AMOCLAWIN 1 GM", "أموكلاوين",
                Offer(1, "Seif Pharmacies", "seif", false, false, null),
                Offer(2, "Chefaa", "chefaa", true, false, null),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, false, null)),
            [101] = BuildAvailability(101, "CURAM 1 GM", "كيورام",
                Offer(1, "Seif Pharmacies", "seif", false, true, 112m),
                Offer(2, "Chefaa", "chefaa", true, true, 120m),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, true, 108m))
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
        Assert.Equal(108m, result.TotalDrugsCostEgp);
    }

    [Fact]
    public async Task OptimizeAsync_AddsToUnfulfilledDrugs_WhenAllowAlternativesIsFalse()
    {
        var availability = new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>
        {
            [100] = BuildAvailability(100, "AMOCLAWIN 1 GM", "أموكلاوين",
                Offer(1, "Seif Pharmacies", "seif", false, false, null),
                Offer(2, "Chefaa", "chefaa", true, false, null),
                Offer(3, "Al Fouad Pharmacies", "alfouad", false, false, null))
        });

        var sut = new OrderOptimizerService(new FakeDrugService(), availability);

        var result = await sut.OptimizeAsync(new OptimizeOrderRequestDto([100], AllowAlternatives: false));

        Assert.Empty(result.PharmacyOrders);
        Assert.Equal(0, result.PharmaciesCount);
        Assert.Equal(0m, result.TotalDrugsCostEgp);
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

        var cache = new BoundedMemoryCache(1024);
        var sut = new OrderOptimizerService(
            drugService,
            new FakeAvailabilityService(new Dictionary<int, DrugAvailabilityResponseDto>()),
            boundedCache: cache);

        var first = await sut.GetSamplePrescriptionsAsync();
        var callsAfterFirst = searchCallCount;
        var second = await sut.GetSamplePrescriptionsAsync();

        Assert.Equal(3, first.Count);
        Assert.Equal(first.Count, second.Count);
        Assert.NotSame(first, second);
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
                Offer(1, "Seif Pharmacies", "seif", false, true, 10m));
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
        string scraperKey,
        bool isOnlineOnly,
        bool isAvailable,
        decimal? price) =>
        new(
            pharmacyId,
            name,
            scraperKey,
            isOnlineOnly,
            isAvailable,
            price,
            isAvailable ? $"https://example.com/{pharmacyId}" : null,
            FixedNow,
            FromCache: false,
            StatusNote: "Live");

    private sealed class FakeBranchLocator : IPharmacyBranchLocator
    {
        private readonly IReadOnlyDictionary<string, double> _distances;

        public FakeBranchLocator(IReadOnlyDictionary<string, double> distances) => _distances = distances;

        public Task<IReadOnlyDictionary<string, double>> GetNearestBranchDistancesAsync(
            double latitude,
            double longitude,
            CancellationToken ct = default) => Task.FromResult(_distances);
    }

    private sealed class CountingSearchDrugService : IDrugService
    {
        private readonly Func<string, DrugSearchItemDto> _factory;

        public CountingSearchDrugService(Func<string, DrugSearchItemDto> factory) => _factory = factory;

        public Task<PagedResultDto<DrugSearchItemDto>> SearchAsync(string query, int page = 1, int pageSize = 10, bool hydrateImages = true, CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<DrugSearchItemDto>.Create([_factory(query)], page, pageSize, 1));

        public Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(string query, int page = 1, int pageSize = 10, CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<GroupedDrugCardDto>.Create(Array.Empty<GroupedDrugCardDto>(), page, pageSize, 0));

        public Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<DrugDetailsDto?>(null);

        public Task<DrugAlternativesResponseDto?> GetAlternativesAsync(int id, int page = 1, int pageSize = 12, bool cheaperOnly = false, bool exactConcentration = false, bool hydrateImages = true, CancellationToken ct = default) =>
            Task.FromResult<DrugAlternativesResponseDto?>(null);
    }

    private sealed class DelayedAvailabilityService : IAvailabilityService
    {
        private readonly Func<int, CancellationToken, Task<DrugAvailabilityResponseDto?>> _handler;

        public DelayedAvailabilityService(Func<int, CancellationToken, Task<DrugAvailabilityResponseDto?>> handler) =>
            _handler = handler;

        public Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
            int drugId,
            bool forceRefresh = false,
            double? lat = null,
            double? lng = null,
            bool pickupOnly = false,
            CancellationToken ct = default) =>
            _handler(drugId, ct);
    }

    private sealed class FakeAvailabilityService : IAvailabilityService
    {
        private readonly Dictionary<int, DrugAvailabilityResponseDto> _map;

        public FakeAvailabilityService(Dictionary<int, DrugAvailabilityResponseDto> map) => _map = map;

        public Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
            int drugId,
            bool forceRefresh = false,
            double? lat = null,
            double? lng = null,
            bool pickupOnly = false,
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
            bool hydrateImages = true,
            CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<DrugSearchItemDto>.Create(Array.Empty<DrugSearchItemDto>(), page, pageSize, 0));

        public Task<PagedResultDto<GroupedDrugCardDto>> SearchGroupedAsync(
            string query,
            int page = 1,
            int pageSize = 10,
            CancellationToken ct = default) =>
            Task.FromResult(PagedResultDto<GroupedDrugCardDto>.Create(Array.Empty<GroupedDrugCardDto>(), page, pageSize, 0));

        public Task<DrugDetailsDto?> GetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<DrugDetailsDto?>(null);

        public Task<DrugAlternativesResponseDto?> GetAlternativesAsync(
            int id,
            int page = 1,
            int pageSize = 12,
            bool cheaperOnly = false,
            bool exactConcentration = false,
            bool hydrateImages = true,
            CancellationToken ct = default) =>
            Task.FromResult(_alternatives.TryGetValue(id, out var res) ? res : null);
    }
}
