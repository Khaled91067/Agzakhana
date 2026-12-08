using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Agzakhana.Application.Services;

public class OrderOptimizerService : IOrderOptimizerService
{
    private const int MaxDrugsPerOrder = 20;
    private const int MaxAlternativesToCheck = 5;
    private const int MaxDrugLookupConcurrency = 4;
    private const string SamplePrescriptionsCacheKey = "orders:sample-prescriptions";
    private static readonly TimeSpan SamplePrescriptionsCacheTtl = TimeSpan.FromMinutes(30);

    private readonly IDrugService _drugService;
    private readonly IAvailabilityService _availabilityService;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IMemoryCache? _memoryCache;

    public OrderOptimizerService(
        IDrugService drugService,
        IAvailabilityService availabilityService,
        IServiceScopeFactory? scopeFactory = null,
        IMemoryCache? memoryCache = null)
    {
        _drugService = drugService;
        _availabilityService = availabilityService;
        _scopeFactory = scopeFactory;
        _memoryCache = memoryCache;
    }

    public async Task<OptimizeOrderResponseDto> OptimizeAsync(
        OptimizeOrderRequestDto request,
        CancellationToken ct = default)
    {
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

        using var semaphore = new SemaphoreSlim(MaxDrugLookupConcurrency, MaxDrugLookupConcurrency);

        var lookupTasks = distinctDrugIds
            .Select(drugId => ResolveDrugForOrderAsync(
                drugId,
                request.AllowAlternatives,
                request.ForceRefresh,
                semaphore,
                ct))
            .ToList();

        var lookupOutcomes = await Task.WhenAll(lookupTasks);

        var fulfillableDrugs = new List<FulfillableDrug>(lookupOutcomes.Length);
        var unfulfilledDrugs = new List<UnfulfilledDrugDto>();

        foreach (var outcome in lookupOutcomes)
        {
            if (outcome.Fulfillable is not null)
            {
                fulfillableDrugs.Add(outcome.Fulfillable);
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
                TotalDeliveryFeesEgp: 0m,
                GrandTotalEgp: 0m,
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

        const int maxExactOptimizationPharmacies = 15;
        var pharmacyCount = pharmacies.Count;
        if (pharmacyCount > maxExactOptimizationPharmacies)
        {
            throw new InvalidOperationException(
                $"Exact subset optimization supports at most {maxExactOptimizationPharmacies} active pharmacies, but {pharmacyCount} were found.");
        }

        var subsetLimit = 1 << pharmacyCount;

        SubsetEvaluation? bestPlan = null;
        decimal worstValidGrandTotal = 0m;

        // Exact subset enumeration (2^N - 1 subsets)
        for (var mask = 1; mask < subsetLimit; mask++)
        {
            var subsetPharmacies = new List<PharmacyAvailabilityItemDto>();
            for (var bit = 0; bit < pharmacyCount; bit++)
            {
                if ((mask & (1 << bit)) != 0)
                {
                    subsetPharmacies.Add(pharmacies[bit]);
                }
            }

            var evaluation = EvaluateSubset(fulfillableDrugs, subsetPharmacies);
            if (evaluation is null)
            {
                continue;
            }

            if (evaluation.GrandTotal > worstValidGrandTotal)
            {
                worstValidGrandTotal = evaluation.GrandTotal;
            }

            if (bestPlan is null || IsBetterPlan(evaluation, bestPlan))
            {
                bestPlan = evaluation;
            }
        }

        if (bestPlan is null)
        {
            return new OptimizeOrderResponseDto(
                TotalDrugsCostEgp: 0m,
                TotalDeliveryFeesEgp: 0m,
                GrandTotalEgp: 0m,
                PharmaciesCount: 0,
                EstimatedSavingsEgp: 0m,
                PharmacyOrders: new List<PharmacyOrderGroupDto>(),
                UnfulfilledDrugs: unfulfilledDrugs);
        }

        // Baseline: buying each drug separately at its cheapest pharmacy (paying delivery per item)
        var separatePurchaseBaseline = fulfillableDrugs.Sum(d =>
        {
            var cheapestOffer = d.OffersByPharmacyId.Values
                .OrderBy(o => o.LivePriceEgp!.Value + o.DeliveryFeeEgp)
                .First();
            return cheapestOffer.LivePriceEgp!.Value + cheapestOffer.DeliveryFeeEgp;
        });

        var comparisonBaseline = Math.Max(worstValidGrandTotal, separatePurchaseBaseline);
        var estimatedSavings = Math.Max(0m, comparisonBaseline - bestPlan.GrandTotal);

        var orderGroups = bestPlan.AssignmentsByPharmacyId
            .Select(kvp =>
            {
                var pharmacy = pharmacies.First(p => p.PharmacyId == kvp.Key);
                var items = kvp.Value;
                var subtotal = items.Sum(i => i.UnitPriceEgp);
                return new PharmacyOrderGroupDto(
                    pharmacy.PharmacyId,
                    pharmacy.PharmacyName,
                    pharmacy.DeliveryFeeEgp,
                    subtotal,
                    subtotal + pharmacy.DeliveryFeeEgp,
                    items);
            })
            .OrderByDescending(g => g.Items.Count)
            .ThenBy(g => g.TotalWithDeliveryEgp)
            .ToList();

        return new OptimizeOrderResponseDto(
            TotalDrugsCostEgp: bestPlan.TotalDrugsCost,
            TotalDeliveryFeesEgp: bestPlan.TotalDeliveryFees,
            GrandTotalEgp: bestPlan.GrandTotal,
            PharmaciesCount: orderGroups.Count,
            EstimatedSavingsEgp: estimatedSavings,
            PharmacyOrders: orderGroups,
            UnfulfilledDrugs: unfulfilledDrugs);
    }

    public async Task<List<SamplePrescriptionDto>> GetSamplePrescriptionsAsync(CancellationToken ct = default)
    {
        if (_memoryCache is not null &&
            _memoryCache.TryGetValue(SamplePrescriptionsCacheKey, out List<SamplePrescriptionDto>? cached) &&
            cached is not null)
        {
            return cached;
        }

        var samples = new List<SamplePrescriptionDto>();

        var fluAndPainDrugs = await ResolveSampleDrugsAsync(new[] { "PANADOL EXTRA", "CONGESTAL", "BRUFEN 400" }, ct);
        if (fluAndPainDrugs.Count > 0)
        {
            samples.Add(new SamplePrescriptionDto(
                Id: "family-flu-pain-relief",
                Title: "Family Flu & Pain Relief",
                TitleAr: "علاج البرد والمسكنات",
                Description: "Includes Panadol Extra, Congestal, and Brufen 400 mg to showcase Paracetamol duplication warnings alongside 6-pharmacy cost optimization.",
                DescriptionAr: "تضم بانادول إكسترا وكونجستال وبروفين 400 مجم لاستعراض تنبيه تكرار الباراسيتامول وتحسين التكلفة عبر الصيدليات الست.",
                Drugs: fluAndPainDrugs));
        }

        var chronicCareDrugs = await ResolveSampleDrugsAsync(new[] { "CONCOR", "CATAFLAM", "ANTINAL" }, ct);
        if (chronicCareDrugs.Count > 0)
        {
            samples.Add(new SamplePrescriptionDto(
                Id: "chronic-care-essentials",
                Title: "Chronic Care & Anti-Inflammatory",
                TitleAr: "أدوية الرعاية المزمنة والالتهابات",
                Description: "Compares live stock and delivery fees across 6 Egyptian pharmacies for Concor, Cataflam, and Antinal to find the lowest-cost order plan.",
                DescriptionAr: "مقارنة التوافر المباشر ومصاريف التوصيل عبر 6 صيدليات مصرية لكونكور وكتافلام وأنتينال لاختيار أقل خطة تكلفة.",
                Drugs: chronicCareDrugs));
        }

        var antibioticDrugs = await ResolveSampleDrugsAsync(new[] { "AUGMENTIN 1 GM", "PANADOL" }, ct);
        if (antibioticDrugs.Count > 0)
        {
            samples.Add(new SamplePrescriptionDto(
                Id: "antibiotic-fever-care",
                Title: "Antibiotic & Fever Care",
                TitleAr: "مضاد حيوي وخافض للحرارة",
                Description: "Checks live pharmacy availability for Augmentin 1 gm and Panadol, automatically substituting with exact-ingredient alternatives when needed.",
                DescriptionAr: "فحص التوافر المباشر لأوجمنتين 1 جم وبانادول مع الاستبدال التلقائي ببديل مطابق للمادة الفعالة عند عدم التوافر.",
                Drugs: antibioticDrugs));
        }

        if (_memoryCache is not null && samples.Count > 0)
        {
            _memoryCache.Set(SamplePrescriptionsCacheKey, samples, SamplePrescriptionsCacheTtl);
        }

        return samples;
    }

    private async Task<DrugResolutionOutcome> ResolveDrugForOrderAsync(
        int drugId,
        bool allowAlternatives,
        bool forceRefresh,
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
                return await ResolveDrugCoreAsync(drugId, allowAlternatives, forceRefresh, drugService, availabilityService, ct);
            }

            return await ResolveDrugCoreAsync(drugId, allowAlternatives, forceRefresh, _drugService, _availabilityService, ct);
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
        IDrugService drugService,
        IAvailabilityService availabilityService,
        CancellationToken ct)
    {
        var availability = await availabilityService.GetDrugAvailabilityAsync(
            drugId,
            forceRefresh,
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

        var inStockOffers = ExtractValidOffers(availability.Pharmacies);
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
                ct);

            if (substitute is not null)
            {
                return new DrugResolutionOutcome(Fulfillable: substitute, Unfulfilled: null);
            }

            return new DrugResolutionOutcome(
                Fulfillable: null,
                Unfulfilled: new UnfulfilledDrugDto(
                    availability.DrugId,
                    availability.CommercialNameEn,
                    availability.CommercialNameAr,
                    Reason: "Out of stock across all pharmacies and no available alternative was found."));
        }

        return new DrugResolutionOutcome(
            Fulfillable: null,
            Unfulfilled: new UnfulfilledDrugDto(
                availability.DrugId,
                availability.CommercialNameEn,
                availability.CommercialNameAr,
                Reason: "Out of stock across all pharmacies (smart alternatives disabled)."));
    }

    private async Task<List<DrugSearchItemDto>> ResolveSampleDrugsAsync(
        IEnumerable<string> queries,
        CancellationToken ct)
    {
        var resolved = new List<DrugSearchItemDto>();
        var seenIds = new HashSet<int>();

        foreach (var query in queries)
        {
            var searchResult = await _drugService.SearchAsync(query, page: 1, pageSize: 5, ct);
            var pick = searchResult.Items.FirstOrDefault(m => seenIds.Add(m.Id));
            if (pick is not null)
            {
                resolved.Add(pick);
            }
        }

        return resolved;
    }

    private static async Task<FulfillableDrug?> TryFindAvailableAlternativeAsync(
        DrugAvailabilityResponseDto originalDrug,
        IDrugService drugService,
        IAvailabilityService availabilityService,
        bool forceRefresh,
        CancellationToken ct)
    {
        var alternativesResponse = await drugService.GetAlternativesAsync(
            originalDrug.DrugId,
            page: 1,
            pageSize: MaxAlternativesToCheck,
            cheaperOnly: false,
            exactConcentration: false,
            ct);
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
                ct);

            if (altAvailability is null)
            {
                continue;
            }

            var offers = ExtractValidOffers(altAvailability.Pharmacies);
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
        List<PharmacyAvailabilityItemDto> pharmacies)
    {
        return pharmacies
            .Where(p => p.IsAvailable && p.LivePriceEgp.HasValue && p.LivePriceEgp.Value > 0)
            .GroupBy(p => p.PharmacyId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private static SubsetEvaluation? EvaluateSubset(
        List<FulfillableDrug> drugs,
        List<PharmacyAvailabilityItemDto> subsetPharmacies)
    {
        var subsetPharmacyIds = subsetPharmacies.Select(p => p.PharmacyId).ToHashSet();
        var pharmacyLookup = subsetPharmacies.ToDictionary(p => p.PharmacyId);
        var assignments = new Dictionary<int, List<PlannedDrugItemDto>>();
        decimal totalDrugsCost = 0m;

        foreach (var drug in drugs)
        {
            PharmacyAvailabilityItemDto? bestOffer = null;

            foreach (var pharmacyId in subsetPharmacyIds)
            {
                if (!drug.OffersByPharmacyId.TryGetValue(pharmacyId, out var offer))
                {
                    continue;
                }

                if (bestOffer is null ||
                    offer.LivePriceEgp!.Value < bestOffer.LivePriceEgp!.Value ||
                    (offer.LivePriceEgp.Value == bestOffer.LivePriceEgp.Value &&
                     offer.DeliveryFeeEgp < bestOffer.DeliveryFeeEgp) ||
                    (offer.LivePriceEgp.Value == bestOffer.LivePriceEgp.Value &&
                     offer.DeliveryFeeEgp == bestOffer.DeliveryFeeEgp &&
                     offer.PharmacyId < bestOffer.PharmacyId))
                {
                    bestOffer = offer;
                }
            }

            if (bestOffer is null)
            {
                // This subset cannot cover all fulfillable drugs
                return null;
            }

            if (!assignments.TryGetValue(bestOffer.PharmacyId, out var list))
            {
                list = new List<PlannedDrugItemDto>();
                assignments[bestOffer.PharmacyId] = list;
            }

            var price = bestOffer.LivePriceEgp!.Value;
            totalDrugsCost += price;

            list.Add(new PlannedDrugItemDto(
                drug.RequestedDrugId,
                drug.RequestedDrugNameEn,
                drug.RequestedDrugNameAr,
                drug.IsSubstituted,
                drug.FulfilledDrugId,
                drug.FulfilledDrugNameEn,
                drug.FulfilledDrugNameAr,
                price,
                bestOffer.ProductUrl));
        }

        var totalDeliveryFees = assignments.Keys.Sum(id => pharmacyLookup[id].DeliveryFeeEgp);
        var grandTotal = totalDrugsCost + totalDeliveryFees;

        return new SubsetEvaluation(
            assignments,
            totalDrugsCost,
            totalDeliveryFees,
            grandTotal,
            assignments.Count);
    }

    private static bool IsBetterPlan(SubsetEvaluation candidate, SubsetEvaluation currentBest)
    {
        if (candidate.GrandTotal != currentBest.GrandTotal)
        {
            return candidate.GrandTotal < currentBest.GrandTotal;
        }

        if (candidate.PharmaciesUsed != currentBest.PharmaciesUsed)
        {
            return candidate.PharmaciesUsed < currentBest.PharmaciesUsed;
        }

        return candidate.TotalDeliveryFees < currentBest.TotalDeliveryFees;
    }

    private sealed record DrugResolutionOutcome(
        FulfillableDrug? Fulfillable,
        UnfulfilledDrugDto? Unfulfilled);

    private sealed record FulfillableDrug(
        int RequestedDrugId,
        string RequestedDrugNameEn,
        string RequestedDrugNameAr,
        bool IsSubstituted,
        int FulfilledDrugId,
        string FulfilledDrugNameEn,
        string FulfilledDrugNameAr,
        Dictionary<int, PharmacyAvailabilityItemDto> OffersByPharmacyId);

    private sealed record SubsetEvaluation(
        Dictionary<int, List<PlannedDrugItemDto>> AssignmentsByPharmacyId,
        decimal TotalDrugsCost,
        decimal TotalDeliveryFees,
        decimal GrandTotal,
        int PharmaciesUsed);
}
