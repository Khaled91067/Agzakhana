using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Tests;

public class ProductMatchValidatorTests
{
    [Fact]
    public void SelectBestMatch_RejectsBrandedCrossMatchAndPackMismatch_ForGenericParacetamol()
    {
        var context = new DrugSearchContext(
            CleanedQueryEn: "PARACETAMOL 500MG",
            BrandTokenEn: "PARACETAMOL",
            CommercialNameAr: "باراسيتامول 500 مجم 20 قرص",
            Concentration: "500 MG",
            RawCommercialNameEn: "PARACETAMOL 500MG 20 TAB. B.P.80(N/A)");

        var wrongOnly = new[]
        {
            new ScrapedProductCandidate(
                TitleEn: "Panadol Advance Paracetamol Tablets 48 Tablets",
                TitleAr: "بانادول أدفانس 48 قرص",
                PriceEgp: 92m,
                IsAvailable: true,
                ProductUrl: "https://alfouadpharmacies.com/en/products/panadol-advance-48")
        };

        // Must reject Panadol Advance 48 Tablets for generic Paracetamol 20 Tabs
        Assert.Null(ProductMatchValidator.SelectBestMatch(wrongOnly, context));

        var mixed = new[]
        {
            wrongOnly[0],
            new ScrapedProductCandidate(
                TitleEn: "Paracetamol 500mg 20 Tablets",
                TitleAr: "باراسيتامول 500 مجم 20 قرص",
                PriceEgp: 18m,
                IsAvailable: true,
                ProductUrl: "https://example.com/paracetamol-500-20")
        };

        var best = ProductMatchValidator.SelectBestMatch(mixed, context);
        Assert.NotNull(best);
        Assert.Equal("Paracetamol 500mg 20 Tablets", best!.TitleEn);
        Assert.Equal(18m, best.PriceEgp);
    }

    [Fact]
    public void SelectBestMatch_Prefers24TabsOver48Tabs_ForPanadolAdvance24Tabs()
    {
        var context = new DrugSearchContext(
            CleanedQueryEn: "PANADOL ADVANCE 500MG",
            BrandTokenEn: "PANADOL",
            CommercialNameAr: "بانادول أدفانس 500 مجم 24 قرص",
            Concentration: "500 MG",
            RawCommercialNameEn: "PANADOL ADVANCE 500MG 24 TABS");

        var candidates = new[]
        {
            new ScrapedProductCandidate(
                TitleEn: "Panadol Advance 500mg 48 Tablets",
                TitleAr: null,
                PriceEgp: 92m,
                IsAvailable: true,
                ProductUrl: "https://example.com/panadol-48"),
            new ScrapedProductCandidate(
                TitleEn: "Panadol Advance 500mg 24 Tablets",
                TitleAr: null,
                PriceEgp: 46m,
                IsAvailable: true,
                ProductUrl: "https://example.com/panadol-24")
        };

        var best = ProductMatchValidator.SelectBestMatch(candidates, context);
        Assert.NotNull(best);
        Assert.Equal("Panadol Advance 500mg 24 Tablets", best!.TitleEn);
        Assert.Equal(46m, best.PriceEgp);
    }

    [Fact]
    public void SelectBestMatch_RejectsConcentrationMismatch_Augmentin375Vs625()
    {
        var context = new DrugSearchContext(
            CleanedQueryEn: "AUGMENTIN 375MG",
            BrandTokenEn: "AUGMENTIN",
            CommercialNameAr: "أوجمنتين 375 مجم 10 أقراص",
            Concentration: "375 MG",
            RawCommercialNameEn: "AUGMENTIN 375 MG 10 TABS");

        var mismatchedOnly = new[]
        {
            new ScrapedProductCandidate(
                TitleEn: "Augmentin 625mg 10 Tabs",
                TitleAr: "أوجمنتين 625 مجم 10 أقراص",
                PriceEgp: 117m,
                IsAvailable: true,
                ProductUrl: "https://seif-online.com/product/augmentin-625mg-10-tabs")
        };

        Assert.Null(ProductMatchValidator.SelectBestMatch(mismatchedOnly, context));

        var mixed = new[]
        {
            mismatchedOnly[0],
            new ScrapedProductCandidate(
                TitleEn: "Augmentin 375mg 10 Tabs",
                TitleAr: "أوجمنتين 375 مجم 10 أقراص",
                PriceEgp: 72m,
                IsAvailable: true,
                ProductUrl: "https://seif-online.com/product/augmentin-375mg-10-tabs")
        };

        var best = ProductMatchValidator.SelectBestMatch(mixed, context);
        Assert.NotNull(best);
        Assert.Equal("Augmentin 375mg 10 Tabs", best!.TitleEn);
        Assert.Equal(72m, best.PriceEgp);
    }
}
