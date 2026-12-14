using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Helpers;

namespace Agzakhana.Application.Services;

internal sealed record FulfillableDrug(
    int RequestedDrugId,
    string RequestedDrugNameEn,
    string RequestedDrugNameAr,
    bool IsSubstituted,
    int FulfilledDrugId,
    string FulfilledDrugNameEn,
    string FulfilledDrugNameAr,
    Dictionary<int, PharmacyAvailabilityItemDto> OffersByPharmacyId);

internal sealed record SubsetEvaluation(
    Dictionary<int, List<PlannedDrugItemDto>> AssignmentsByPharmacyId,
    decimal TotalDrugsCost,
    int PharmaciesUsed,
    int OnlineOnlyCount,
    int UnknownDistancePhysicalCount,
    double TotalNearestDistanceKm);

/// <summary>
/// Pure combinatorial 2^N subset solver for multi-pharmacy prescription optimization.
/// </summary>
internal static class PharmacySubsetSolver
{
    public const int MaxExactOptimizationPharmacies = 15;

    public static (SubsetEvaluation? BestPlan, decimal WorstValidDrugsCost) FindBestPlan(
        IReadOnlyList<FulfillableDrug> fulfillableDrugs,
        IReadOnlyList<PharmacyAvailabilityItemDto> pharmacies)
    {
        var pharmacyCount = pharmacies.Count;
        if (pharmacyCount == 0 || fulfillableDrugs.Count == 0)
        {
            return (null, 0m);
        }

        if (pharmacyCount > MaxExactOptimizationPharmacies)
        {
            throw new InvalidOperationException(
                $"Exact subset optimization supports at most {MaxExactOptimizationPharmacies} active pharmacies, but {pharmacyCount} were found.");
        }

        var subsetLimit = 1 << pharmacyCount;
        SubsetEvaluation? bestPlan = null;
        decimal worstValidDrugsCost = 0m;

        for (var mask = 1; mask < subsetLimit; mask++)
        {
            var subsetPharmacies = new List<PharmacyAvailabilityItemDto>(pharmacyCount);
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

            if (evaluation.TotalDrugsCost > worstValidDrugsCost)
            {
                worstValidDrugsCost = evaluation.TotalDrugsCost;
            }

            if (bestPlan is null || IsBetterPlan(evaluation, bestPlan))
            {
                bestPlan = evaluation;
            }
        }

        return (bestPlan, worstValidDrugsCost);
    }

    internal static SubsetEvaluation? EvaluateSubset(
        IReadOnlyList<FulfillableDrug> drugs,
        IReadOnlyList<PharmacyAvailabilityItemDto> subsetPharmacies)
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

                if (bestOffer is null || IsBetterSingleOffer(offer, bestOffer))
                {
                    bestOffer = offer;
                }
            }

            if (bestOffer is null)
            {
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

        var onlineOnlyCount = 0;
        var unknownDistancePhysicalCount = 0;
        var totalNearestDistanceKm = 0.0;

        foreach (var pharmacyId in assignments.Keys)
        {
            var pharmacy = pharmacyLookup[pharmacyId];
            if (pharmacy.IsOnlineOnly)
            {
                onlineOnlyCount++;
            }
            else if (pharmacy.NearestDistanceKm.HasValue)
            {
                totalNearestDistanceKm += pharmacy.NearestDistanceKm.Value;
            }
            else
            {
                unknownDistancePhysicalCount++;
            }
        }

        return new SubsetEvaluation(
            assignments,
            totalDrugsCost,
            assignments.Count,
            onlineOnlyCount,
            unknownDistancePhysicalCount,
            totalNearestDistanceKm);
    }

    internal static bool IsBetterSingleOffer(PharmacyAvailabilityItemDto candidate, PharmacyAvailabilityItemDto currentBest)
    {
        var priceCompare = candidate.LivePriceEgp!.Value.CompareTo(currentBest.LivePriceEgp!.Value);
        if (priceCompare != 0)
        {
            return priceCompare < 0;
        }

        var tierCompare = ProximityHelper.GetTier(candidate.IsOnlineOnly, candidate.NearestDistanceKm)
            .CompareTo(ProximityHelper.GetTier(currentBest.IsOnlineOnly, currentBest.NearestDistanceKm));
        if (tierCompare != 0)
        {
            return tierCompare < 0;
        }

        var distA = candidate.NearestDistanceKm ?? double.MaxValue;
        var distB = currentBest.NearestDistanceKm ?? double.MaxValue;
        if (Math.Abs(distA - distB) > 1e-6)
        {
            return distA < distB;
        }

        return candidate.PharmacyId < currentBest.PharmacyId;
    }

    internal static bool IsBetterPlan(SubsetEvaluation candidate, SubsetEvaluation currentBest)
    {
        if (candidate.TotalDrugsCost != currentBest.TotalDrugsCost)
        {
            return candidate.TotalDrugsCost < currentBest.TotalDrugsCost;
        }

        if (candidate.PharmaciesUsed != currentBest.PharmaciesUsed)
        {
            return candidate.PharmaciesUsed < currentBest.PharmaciesUsed;
        }

        if (candidate.OnlineOnlyCount != currentBest.OnlineOnlyCount)
        {
            return candidate.OnlineOnlyCount < currentBest.OnlineOnlyCount;
        }

        if (candidate.UnknownDistancePhysicalCount != currentBest.UnknownDistancePhysicalCount)
        {
            return candidate.UnknownDistancePhysicalCount < currentBest.UnknownDistancePhysicalCount;
        }

        return (currentBest.TotalNearestDistanceKm - candidate.TotalNearestDistanceKm) > 1e-6;
    }
}
