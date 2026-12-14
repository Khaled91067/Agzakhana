using System.Linq.Expressions;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Helpers;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Agzakhana.Infrastructure.Persistence.Repositories;

internal static class BrandCardQueryHelper
{
    internal sealed record BrandDrugRow(
        int Id,
        string CommercialNameEn,
        string CommercialNameAr,
        string? ScientificNameRaw,
        string? DosageLabel,
        string? Concentration,
        string? Route,
        decimal? ReferencePriceEgp,
        string? ImageUrl);

    internal sealed record BrandCardRow(
        int Id,
        string Name,
        string? NameAr,
        string? CategorySlug,
        string? CategoryNameEn,
        string? CategoryNameAr,
        List<BrandDrugRow> Drugs);

    public static readonly Expression<Func<DrugBrand, BrandCardRow>> BrandCardProjection = b =>
        new BrandCardRow(
            b.Id,
            b.Name,
            b.NameAr,
            b.Category != null ? b.Category.Slug : null,
            b.Category != null ? b.Category.NameEn : null,
            b.Category != null ? b.Category.NameAr : null,
            b.Drugs
                .OrderBy(d => d.ReferencePriceEgp.HasValue ? 0 : 1)
                .ThenBy(d => d.ReferencePriceEgp)
                .ThenBy(d => d.DosageLabel)
                .Select(d => new BrandDrugRow(
                    d.Id,
                    d.CommercialNameEn,
                    d.CommercialNameAr,
                    d.ScientificNameRaw,
                    d.DosageLabel,
                    d.Concentration,
                    d.Route,
                    d.ReferencePriceEgp,
                    d.ImageUrl))
                .ToList());

    public static async Task<Dictionary<int, string>> LoadStockStatusMapAsync(
        AppDbContext dbContext,
        IReadOnlyCollection<int> drugIds,
        CancellationToken ct)
    {
        if (drugIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var aggregates = await dbContext.PharmacyDrugStocks
            .AsNoTracking()
            .Where(s => drugIds.Contains(s.DrugId))
            .GroupBy(s => s.DrugId)
            .Select(g => new
            {
                DrugId = g.Key,
                AnyInStock = g.Any(s => s.IsAvailable)
            })
            .ToListAsync(ct);

        return aggregates.ToDictionary(
            a => a.DrugId,
            a => DrugBrandGroupingHelper.ResolveStockStatus(hasCachedRows: true, anyInStock: a.AnyInStock));
    }

    public static DrugVariantDto MapVariant(
        BrandDrugRow drug,
        IReadOnlyDictionary<int, string> stockMap,
        decimal? targetPriceForSavings = null) => new(
            Id: drug.Id,
            FullName: drug.CommercialNameEn,
            NameAr: drug.CommercialNameAr,
            DosageLabel: !string.IsNullOrWhiteSpace(drug.DosageLabel)
                ? drug.DosageLabel
                : drug.Concentration ?? drug.Route ?? "Standard",
            Concentration: drug.Concentration,
            Route: drug.Route,
            Price: drug.ReferencePriceEgp,
            ImageUrl: drug.ImageUrl,
            StockStatus: stockMap.TryGetValue(drug.Id, out var status) ? status : "unknown",
            SavingsAmount: targetPriceForSavings.HasValue && drug.ReferencePriceEgp.HasValue
                ? targetPriceForSavings.Value - drug.ReferencePriceEgp.Value
                : null);

    public static async Task<List<GroupedDrugCardDto>> BuildCardsAsync(
        AppDbContext dbContext,
        IReadOnlyList<BrandCardRow> brands,
        CancellationToken ct,
        decimal? targetPriceForSavings = null)
    {
        var allDrugIds = brands
            .SelectMany(b => b.Drugs.Select(d => d.Id))
            .Distinct()
            .ToList();

        var stockMap = await LoadStockStatusMapAsync(dbContext, allDrugIds, ct);

        var cards = new List<GroupedDrugCardDto>(brands.Count);
        foreach (var brand in brands)
        {
            if (brand.Drugs.Count == 0)
            {
                continue;
            }

            var variants = brand.Drugs
                .Select(d => MapVariant(d, stockMap, targetPriceForSavings))
                .ToList();

            cards.Add(new GroupedDrugCardDto(
                BrandId: brand.Id,
                BaseBrandName: brand.Name,
                BaseBrandNameAr: brand.NameAr,
                ScientificNameRaw: brand.Drugs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ScientificNameRaw))?.ScientificNameRaw,
                CategorySlug: brand.CategorySlug,
                CategoryNameEn: brand.CategoryNameEn,
                CategoryNameAr: brand.CategoryNameAr,
                ImageUrl: variants.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.ImageUrl))?.ImageUrl,
                Variants: variants));
        }

        return cards;
    }
}
