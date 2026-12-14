using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace Agzakhana.Application.Services;

public class OrderOptimizerService : IOrderOptimizerService
{
    private const int MaxDrugsPerOrder = 20;
    private const int MaxAlternativesToCheck = 5;
    private const int MaxDrugLookupConcurrency = 4;
    private const string SamplePrescriptionsCacheKey = "orders:sample-prescriptions";
    private static readonly TimeSpan SamplePrescriptionsCacheTtl = TimeSpan.FromMinutes(30);
    private static readonly IReadOnlyDictionary<string, double> EmptyDistances =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

    private readonly IDrugService _drugService;
    private readonly IAvailabilityService _availabilityService;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IBoundedMemoryCache? _boundedCache;
    private readonly IPharmacyBranchLocator? _branchLocator;

    public OrderOptimizerService(
        IDrugService drugService,
        IAvailabilityService availabilityService,
        IServiceScopeFactory? scopeFactory = null,
        IBoundedMemoryCache? boundedCache = null,
        IPharmacyBranchLocator? branchLocator = null)
    {
        _drugService = drugService;
        _availabilityService = availabilityService;
        _scopeFactory = scopeFactory;
        _boundedCache = boundedCache;
        _branchLocator = branchLocator;
    }

    public async Task<OptimizeOrderResponseDto> OptimizeAsync(
        OptimizeOrderRequestDto request,
        CancellationToken ct = default)
    {
        var hasCoordinates = CoordinateValidator.HasValidPair(request.Lat, request.Lng);

        var distinctDrugIds = (request.DrugIds ?? new List<int>())
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (distinctDrugIds.Count == 0)
        {
            throw new ArgumentException("At least one valid drug ID is required.", nameof(request));
        }

        if (distinctDrugIds.Count > MaxDrugsPerOrder)
        {
            throw new ArgumentException(
                $"A prescription can contain at most {MaxDrugsPerOrder} distinct drugs.",
                nameof(request));
        }

        var distancesTask = hasCoordinates && _branchLocator is not null
            ? _branchLocator.GetNearestBranchDistancesAsync(request.Lat!.Value, request.Lng!.Value, ct)
            : Task.FromResult(EmptyDistances);

        using var semaphore = new SemaphoreSlim(MaxDrugLookupConcurrency, MaxDrugLookupConcurrency);

        var lookupTasks = distinctDrugIds
            .Select(drugId => ResolveDrugForOrderAsync(
                drugId,
                request.AllowAlternatives,
                request.ForceRefresh,
                request.PickupOnly,
                semaphore,
                ct))
            .ToList();

        var lookupsAllTask = Task.WhenAll(lookupTasks);
        await Task.WhenAll(lookupsAllTask, distancesTask);

        var lookupOutcomes = await lookupsAllTask;
        var distances = await distancesTask;

        var fulfillableDrugs = new List<FulfillableDrug>(lookupOutcomes.Length);
        var unfulfilledDrugs = new List<UnfulfilledDrugDto>();

        foreach (var outcome in lookupOutcomes)
        {
            if (outcome.Fulfillable is not null)
            {
                var enrichedOffers = distances.Count > 0
                    ? outcome.Fulfillable.OffersByPharmacyId.ToDictionary(
                        kvp => kvp.Key,
                        kvp => !kvp.Value.IsOnlineOnly && distances.TryGetValue(kvp.Value.ScraperKey, out var km)
                            ? kvp.Value with { NearestDistanceKm = km }
                            : kvp.Value)
                    : outcome.Fulfillable.OffersByPharmacyId;

                fulfillableDrugs.Add(outcome.Fulfillable with { OffersByPharmacyId = enrichedOffers });
            }
            else if (outcome.Unfulfilled is not null)
            {
                unfulfilledDrugs.Add(outcome.Unfulfilled);
            }
        }

        if (fulfillableDrugs.Count == 0)
        {
            return new OptimizeOrderResponseDto(
                TotalDrugsCostEgp: 0m,
                PharmaciesCount: 0,
                EstimatedSavingsEgp: 0m,
                PharmacyOrders: new List<PharmacyOrderGroupDto>(),
                UnfulfilledDrugs: unfulfilledDrugs);
        }

        // Collect all pharmacies that can supply at least one fulfillable drug
        var pharmacies = fulfillableDrugs
            .SelectMany(d => d.OffersByPharmacyId.Values)
            .GroupBy(o => o.PharmacyId)
            .Select(g => g.First())
            .OrderBy(p => p.PharmacyId)
            .ToList();

        var (bestPlan, worstValidDrugsCost) = PharmacySubsetSolver.FindBestPlan(fulfillableDrugs, pharmacies);

        if (bestPlan is null)
        {
            return new OptimizeOrderResponseDto(
                TotalDrugsCostEgp: 0m,
                PharmaciesCount: 0,
                EstimatedSavingsEgp: 0m,
                PharmacyOrders: new List<PharmacyOrderGroupDto>(),
                UnfulfilledDrugs: unfulfilledDrugs);
        }

        // Baseline: buying each medication at its highest available price vs optimal plan
        var highestPriceBaseline = fulfillableDrugs.Sum(d =>
            d.OffersByPharmacyId.Values.Max(o => o.LivePriceEgp!.Value));

        var comparisonBaseline = Math.Max(worstValidDrugsCost, highestPriceBaseline);
        var estimatedSavings = Math.Max(0m, comparisonBaseline - bestPlan.TotalDrugsCost);

        var orderGroups = bestPlan.AssignmentsByPharmacyId
            .Select(kvp =>
            {
                var pharmacy = pharmacies.First(p => p.PharmacyId == kvp.Key);
                var items = kvp.Value;
                var subtotal = items.Sum(i => i.UnitPriceEgp);
                return new PharmacyOrderGroupDto(
                    pharmacy.PharmacyId,
                    pharmacy.PharmacyName,
                    pharmacy.ScraperKey,
                    pharmacy.IsOnlineOnly,
                    pharmacy.NearestDistanceKm,
                    subtotal,
                    items);
            })
            .OrderByDescending(g => g.Items.Count)
            .ThenBy(g => ProximityHelper.GetTier(g.IsOnlineOnly, g.NearestDistanceKm))
            .ThenBy(g => g.NearestDistanceKm ?? double.MaxValue)
            .ThenBy(g => g.DrugsSubtotalEgp)
            .ToList();

        return new OptimizeOrderResponseDto(
            TotalDrugsCostEgp: bestPlan.TotalDrugsCost,
            PharmaciesCount: orderGroups.Count,
            EstimatedSavingsEgp: estimatedSavings,
            PharmacyOrders: orderGroups,
            UnfulfilledDrugs: unfulfilledDrugs);
    }

    public async Task<List<SamplePrescriptionDto>> GetSamplePrescriptionsAsync(CancellationToken ct = default)
    {
        if (_boundedCache is not null &&
            _boundedCache.TryGetValue(SamplePrescriptionsCacheKey, out IReadOnlyList<SamplePrescriptionDto>? cached) &&
            cached is not null)
        {
            return new List<SamplePrescriptionDto>(cached);
        }

        var samples = await SamplePrescriptionCatalog.ResolveAllAsync(_drugService, ct);

        if (_boundedCache is not null && samples.Count > 0)
        {
            _boundedCache.Set<IReadOnlyList<SamplePrescriptionDto>>(
                SamplePrescriptionsCacheKey,
                samples.AsReadOnly(),
                SamplePrescriptionsCacheTtl);
        }

        return samples;
    }

    private async Task<DrugResolutionOutcome> ResolveDrugForOrderAsync(
        int drugId,
        bool allowAlternatives,
        bool forceRefresh,
        bool pickupOnly,
        SemaphoreSlim semaphore,
        CancellationToken ct)
    {
        await semaphore.WaitAsync(ct);
        try
        {
            if (_scopeFactory is not null)
            {
                using var scope = _scopeFactory.CreateScope();
                var drugService = scope.ServiceProvider.GetRequiredService<IDrugService>();
                var availabilityService = scope.ServiceProvider.GetRequiredService<IAvailabilityService>();
                return await ResolveDrugCoreAsync(drugId, allowAlternatives, forceRefresh, pickupOnly, drugService, availabilityService, ct);
            }

            return await ResolveDrugCoreAsync(drugId, allowAlternatives, forceRefresh, pickupOnly, _drugService, _availabilityService, ct);
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static async Task<DrugResolutionOutcome> ResolveDrugCoreAsync(
        int drugId,
        bool allowAlternatives,
        bool forceRefresh,
        bool pickupOnly,
        IDrugService drugService,
        IAvailabilityService availabilityService,
        CancellationToken ct)
    {
        var availability = await availabilityService.GetDrugAvailabilityAsync(
            drugId,
            forceRefresh,
            lat: null,
            lng: null,
            pickupOnly: false,
            ct);

        if (availability is null)
        {
            return new DrugResolutionOutcome(
                Fulfillable: null,
                Unfulfilled: new UnfulfilledDrugDto(
                    drugId,
                    CommercialNameEn: $"Drug #{drugId}",
                    CommercialNameAr: string.Empty,
                    Reason: "Drug was not found in the catalog."));
        }

        var inStockOffers = ExtractValidOffers(availability.Pharmacies, pickupOnly);
        if (inStockOffers.Count > 0)
        {
            return new DrugResolutionOutcome(
                Fulfillable: new FulfillableDrug(
                    RequestedDrugId: availability.DrugId,
                    RequestedDrugNameEn: availability.CommercialNameEn,
                    RequestedDrugNameAr: availability.CommercialNameAr,
                    IsSubstituted: false,
                    FulfilledDrugId: availability.DrugId,
                    FulfilledDrugNameEn: availability.CommercialNameEn,
                    FulfilledDrugNameAr: availability.CommercialNameAr,
                    OffersByPharmacyId: inStockOffers),
                Unfulfilled: null);
        }

        if (allowAlternatives)
        {
            var substitute = await TryFindAvailableAlternativeAsync(
                availability,
                drugService,
                availabilityService,
                forceRefresh,
                pickupOnly,
                ct);

            if (substitute is not null)
            {
                return new DrugResolutionOutcome(Fulfillable: substitute, Unfulfilled: null);
            }

            return BuildOutOfStockOutcome(
                availability,
                pickupOnly,
                "Out of stock across all pharmacies and no available alternative was found.");
        }

        return BuildOutOfStockOutcome(
            availability,
            pickupOnly,
            "Out of stock across all pharmacies (smart alternatives disabled).");
    }

    private static DrugResolutionOutcome BuildOutOfStockOutcome(
        DrugAvailabilityResponseDto availability,
        bool pickupOnly,
        string defaultReason)
    {
        var hasOnlineOnlyStock = pickupOnly && ExtractValidOffers(availability.Pharmacies, pickupOnly: false).Count > 0;
        return new DrugResolutionOutcome(
            Fulfillable: null,
            Unfulfilled: new UnfulfilledDrugDto(
                availability.DrugId,
                availability.CommercialNameEn,
                availability.CommercialNameAr,
                Reason: hasOnlineOnlyStock
                    ? "Only available via online-only pharmacies (nearby branches filter enabled)."
                    : defaultReason));
    }

    private static async Task<FulfillableDrug?> TryFindAvailableAlternativeAsync(
        DrugAvailabilityResponseDto originalDrug,
        IDrugService drugService,
        IAvailabilityService availabilityService,
        bool forceRefresh,
        bool pickupOnly,
        CancellationToken ct)
    {
        var alternativesResponse = await drugService.GetAlternativesAsync(
            originalDrug.DrugId,
            page: 1,
            pageSize: MaxAlternativesToCheck,
            cheaperOnly: false,
            exactConcentration: false,
            hydrateImages: false,
            ct: ct);
        if (alternativesResponse is null || alternativesResponse.Alternatives.Items.Count == 0)
        {
            return null;
        }

        var candidateVariants = alternativesResponse.Alternatives.Items
            .SelectMany(b => b.Variants)
            .Take(MaxAlternativesToCheck);

        foreach (var alt in candidateVariants)
        {
            var altAvailability = await availabilityService.GetDrugAvailabilityAsync(
                alt.Id,
                forceRefresh,
                lat: null,
                lng: null,
                pickupOnly: false,
                ct);

            if (altAvailability is null)
            {
                continue;
            }

            var offers = ExtractValidOffers(altAvailability.Pharmacies, pickupOnly);
            if (offers.Count > 0)
            {
                return new FulfillableDrug(
                    RequestedDrugId: originalDrug.DrugId,
                    RequestedDrugNameEn: originalDrug.CommercialNameEn,
                    RequestedDrugNameAr: originalDrug.CommercialNameAr,
                    IsSubstituted: true,
                    FulfilledDrugId: altAvailability.DrugId,
                    FulfilledDrugNameEn: altAvailability.CommercialNameEn,
                    FulfilledDrugNameAr: altAvailability.CommercialNameAr,
                    OffersByPharmacyId: offers);
            }
        }

        return null;
    }

    private static Dictionary<int, PharmacyAvailabilityItemDto> ExtractValidOffers(
        List<PharmacyAvailabilityItemDto> pharmacies,
        bool pickupOnly)
    {
        return pharmacies
            .Where(p =>
                p.IsAvailable &&
                p.LivePriceEgp.HasValue &&
                p.LivePriceEgp.Value > 0 &&
                (!pickupOnly || !p.IsOnlineOnly))
            .GroupBy(p => p.PharmacyId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private sealed record DrugResolutionOutcome(
        FulfillableDrug? Fulfillable,
        UnfulfilledDrugDto? Unfulfilled);
}
