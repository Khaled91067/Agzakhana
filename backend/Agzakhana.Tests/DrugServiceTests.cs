using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Services;
using Agzakhana.Core.Entities;

namespace Agzakhana.Tests;

public class DrugServiceTests
{
    [Fact]
    public async Task GetAlternativesAsync_HydratesAlternativeCardsAndReturnsHydratedImageUrls()
    {
        var target = BuildTargetDrug(id: 1);
        var altCard = BuildAlternativeCard(brandId: 20, variantId: 200, imageUrl: null);

        var repo = new FakeDrugRepository(target, [altCard]);
        var hydration = new FakeDrugImageHydrationService(
            onHydrateGrouped: cards =>
            {
                for (var i = 0; i < cards.Count; i++)
                {
                    var card = cards[i];
                    var variants = card.Variants
                        .Select(v => v with { ImageUrl = "https://cdn.example.eg/alt-200.jpg" })
                        .ToList();
                    cards[i] = card with
                    {
                        ImageUrl = "https://cdn.example.eg/alt-200.jpg",
                        Variants = variants
                    };
                }
            });

        var service = new DrugService(repo, drugSearchEngine: null, imageHydrationService: hydration);

        var response = await service.GetAlternativesAsync(1);

        Assert.NotNull(response);
        Assert.True(hydration.HydrateGroupedCalled);
        Assert.Single(response!.Alternatives.Items);
        Assert.Equal("https://cdn.example.eg/alt-200.jpg", response.Alternatives.Items[0].ImageUrl);
        Assert.Equal("https://cdn.example.eg/alt-200.jpg", response.Alternatives.Items[0].Variants[0].ImageUrl);
    }

    [Fact]
    public async Task GetAlternativesAsync_WhenHydrationThrows_DegradesGracefullyAndReturnsAlternatives()
    {
        var target = BuildTargetDrug(id: 1);
        var altCard = BuildAlternativeCard(brandId: 20, variantId: 200, imageUrl: null);

        var repo = new FakeDrugRepository(target, [altCard]);
        var hydration = new FakeDrugImageHydrationService(
            onHydrateGrouped: _ => throw new InvalidOperationException("Simulated scraper failure"));

        var service = new DrugService(repo, drugSearchEngine: null, imageHydrationService: hydration);

        var response = await service.GetAlternativesAsync(1);

        Assert.NotNull(response);
        Assert.True(hydration.HydrateGroupedCalled);
        Assert.Single(response!.Alternatives.Items);
        Assert.Null(response.Alternatives.Items[0].ImageUrl);
    }

    [Fact]
    public async Task GetAlternativesAsync_WhenHydrateImagesIsFalse_SkipsImageHydration()
    {
        var target = BuildTargetDrug(id: 1);
        var altCard = BuildAlternativeCard(brandId: 20, variantId: 200, imageUrl: null);

        var repo = new FakeDrugRepository(target, [altCard]);
        var hydration = new FakeDrugImageHydrationService();
        var service = new DrugService(repo, drugSearchEngine: null, imageHydrationService: hydration);

        var response = await service.GetAlternativesAsync(1, hydrateImages: false);

        Assert.NotNull(response);
        Assert.False(hydration.HydrateGroupedCalled);
        Assert.Single(response!.Alternatives.Items);
    }

    [Fact]
    public async Task GetByIdAsync_DoesNotBlockOnLiveImageHydration_AndReturnsDrugDetails()
    {
        var target = BuildTargetDrug(id: 1);
        var repo = new FakeDrugRepository(target, []);
        var hydration = new FakeDrugImageHydrationService(
            onHydrateItems: _ => throw new HttpRequestException("Should not be called during GetByIdAsync"));

        var service = new DrugService(repo, drugSearchEngine: null, imageHydrationService: hydration);

        var details = await service.GetByIdAsync(1);

        Assert.NotNull(details);
        Assert.False(hydration.HydrateItemsCalled);
        Assert.Equal(1, details!.Id);
        Assert.Null(details.ImageUrl);
    }

    private static Drug BuildTargetDrug(int id) => new()
    {
        Id = id,
        CommercialNameEn = "PANADOL 500MG",
        CommercialNameAr = "بانادول 500 مجم",
        NormalizedIngredientsKey = "PARACETAMOL",
        Concentration = "500 MG",
        Route = "ORAL",
        HasActiveIngredients = true,
        ReferencePriceEgp = 45m,
        DrugIngredients =
        [
            new DrugIngredient
            {
                DrugId = id,
                ActiveIngredientId = 10,
                ActiveIngredient = new ActiveIngredient { Id = 10, Name = "PARACETAMOL" }
            }
        ]
    };

    private static GroupedDrugCardDto BuildAlternativeCard(int brandId, int variantId, string? imageUrl) => new(
        BrandId: brandId,
        BaseBrandName: "ABIMOL",
        BaseBrandNameAr: "أبيمول",
        ScientificNameRaw: "PARACETAMOL",
        CategorySlug: "pain-fever",
        CategoryNameEn: "Pain & Fever",
        CategoryNameAr: "مسكنات وخافض حرارة",
        ImageUrl: imageUrl,
        Variants:
        [
            new DrugVariantDto(
                Id: variantId,
                FullName: "ABIMOL 500MG",
                NameAr: "أبيمول 500 مجم",
                DosageLabel: "500 MG",
                Concentration: "500 MG",
                Route: "ORAL",
                Price: 20m,
                ImageUrl: imageUrl,
                StockStatus: "in_stock",
                SavingsAmount: 25m)
        ]);

    private sealed class FakeDrugImageHydrationService : IDrugImageHydrationService
    {
        private readonly Action<IList<DrugSearchItemDto>>? _onHydrateItems;
        private readonly Action<IList<GroupedDrugCardDto>>? _onHydrateGrouped;

        public bool HydrateItemsCalled { get; private set; }
        public bool HydrateGroupedCalled { get; private set; }

        public FakeDrugImageHydrationService(
            Action<IList<DrugSearchItemDto>>? onHydrateItems = null,
            Action<IList<GroupedDrugCardDto>>? onHydrateGrouped = null)
        {
            _onHydrateItems = onHydrateItems;
            _onHydrateGrouped = onHydrateGrouped;
        }

        public Task HydrateMissingImagesAsync(IList<DrugSearchItemDto> items, CancellationToken ct = default)
        {
            HydrateItemsCalled = true;
            _onHydrateItems?.Invoke(items);
            return Task.CompletedTask;
        }

        public Task HydrateGroupedCardsAsync(IList<GroupedDrugCardDto> cards, CancellationToken ct = default)
        {
            HydrateGroupedCalled = true;
            _onHydrateGrouped?.Invoke(cards);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDrugRepository : IDrugRepository
    {
        private readonly Drug _target;
        private readonly List<GroupedDrugCardDto> _alternatives;

        public FakeDrugRepository(Drug target, List<GroupedDrugCardDto> alternatives)
        {
            _target = target;
            _alternatives = alternatives;
        }

        public Task<Drug?> GetByIdWithIngredientsAsync(int id, CancellationToken ct = default)
            => Task.FromResult<Drug?>(id == _target.Id ? _target : null);

        public Task<DrugAvailabilityTargetDto?> GetAvailabilityTargetByIdAsync(int id, CancellationToken ct = default)
            => Task.FromResult(id == _target.Id
                ? new DrugAvailabilityTargetDto(_target.Id, _target.CommercialNameEn, _target.CommercialNameAr, _target.Concentration, _target.ReferencePriceEgp, _target.ImageUrl)
                : null);

        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> GetGroupedAlternativesAsync(
            int excludeDrugId,
            string normalizedIngredientsKey,
            string? concentration,
            string? route,
            decimal? targetPriceEgp,
            bool cheaperOnly,
            int page,
            int pageSize,
            CancellationToken ct = default)
            => Task.FromResult((_alternatives.ToList(), _alternatives.Count));

        public Task<(List<Drug> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, CancellationToken ct = default)
            => Task.FromResult((new List<Drug>(), 0));

        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> SearchGroupedBrandsAsync(string query, int page, int pageSize, CancellationToken ct = default)
            => Task.FromResult((new List<GroupedDrugCardDto>(), 0));

        public Task<List<GroupedDrugCardDto>> GetGroupedBrandsByDrugIdsAsync(IReadOnlyList<int> orderedDrugIds, CancellationToken ct = default)
            => Task.FromResult(new List<GroupedDrugCardDto>());

        public Task<List<DrugVariantDto>> GetSiblingVariantsAsync(int brandId, CancellationToken ct = default)
            => Task.FromResult(new List<DrugVariantDto>());

        public Task<List<Drug>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
            => Task.FromResult(new List<Drug>());

        public Task<List<DrugSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default)
            => Task.FromResult(new List<DrugSearchDocument>());

        public Task<string?> GetImageUrlByIdAsync(int id, CancellationToken ct = default)
            => Task.FromResult<string?>(null);

        public Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
