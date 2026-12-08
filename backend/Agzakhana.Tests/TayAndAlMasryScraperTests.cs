using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Tests;

public class TayAndAlMasryScraperTests
{
    [Fact]
    public void Tay_ParseProducts_ConvertsMinorUnitPricesAndSelectsBestMatch()
    {
        const string sampleJson = """
        [
          {
            "id": 889985,
            "name": "AUGMENTIN 312MG/5ML SYRUP",
            "permalink": "https://taypharmacies.com/product/889985/augmentin-312mg-5ml-syrup-2",
            "is_in_stock": true,
            "prices": {
              "price": "12000",
              "currency_minor_unit": 2,
              "currency_code": "EGP"
            },
            "images": [
              { "src": "https://taypharmacies.com/wp-content/uploads/2022/12/081030007_1.png" }
            ]
          },
          {
            "id": 990001,
            "name": "AUGMENTIN 1GM 14 TABS",
            "permalink": "https://taypharmacies.com/product/990001/augmentin-1gm-14-tabs",
            "is_in_stock": true,
            "prices": {
              "price": "15650",
              "currency_minor_unit": 2,
              "currency_code": "EGP"
            },
            "images": [
              { "src": "https://taypharmacies.com/wp-content/uploads/2022/12/augmentin-1g.png" }
            ]
          }
        ]
        """;

        var candidates = TayPharmacyScraper.ParseProducts(sampleJson);
        Assert.Equal(2, candidates.Count);
        Assert.Equal(120.00m, candidates[0].PriceEgp);
        Assert.Equal(156.50m, candidates[1].PriceEgp);
        Assert.True(candidates[1].IsAvailable);

        var context = new DrugSearchContext(
            CleanedQueryEn: "AUGMENTIN 1 GM",
            BrandTokenEn: "AUGMENTIN",
            CommercialNameAr: "أوجمنتين 1 جم 14 قرص",
            Concentration: "1 GM",
            RawCommercialNameEn: "AUGMENTIN 1 GM 14 TABS");

        var best = ProductMatchValidator.SelectBestMatch(candidates, context);
        Assert.NotNull(best);
        Assert.Equal("AUGMENTIN 1GM 14 TABS", best!.TitleEn);
        Assert.Equal(156.50m, best.PriceEgp);
        Assert.Equal("https://taypharmacies.com/product/990001/augmentin-1gm-14-tabs", best.ProductUrl);
    }

    [Fact]
    public void AlMasry_ParseProducts_MatchesArabicNamesAndMapsStockAndUrl()
    {
        const string sampleGraphQlJson = """
        {
          "data": {
            "products": {
              "items": [
                {
                  "name": "أوجمنتين 156 مجم شراب معلق 5 ملي",
                  "sku": "ISG000331",
                  "stock_status": "OUT_OF_STOCK",
                  "url_key": "augmentin-156mg5ml-suspension",
                  "image": {
                    "url": "https://almasrypharmacy.com/media/catalog/product/aug-syrup.jpg"
                  },
                  "price_range": {
                    "minimum_price": {
                      "final_price": { "value": 99, "currency": "EGP" }
                    }
                  }
                },
                {
                  "name": "اوجمنتين 1 جم أقراص",
                  "sku": "ISG000332",
                  "stock_status": "IN_STOCK",
                  "url_key": "augmentin-1gm-tab",
                  "image": {
                    "url": "https://almasrypharmacy.com/media/catalog/product/aug-1g.jpg"
                  },
                  "price_range": {
                    "minimum_price": {
                      "final_price": { "value": 210, "currency": "EGP" }
                    }
                  }
                }
              ]
            }
          }
        }
        """;

        var candidates = AlMasryPharmacyScraper.ParseProducts(sampleGraphQlJson);
        Assert.Equal(2, candidates.Count);
        Assert.False(candidates[0].IsAvailable);
        Assert.True(candidates[1].IsAvailable);
        Assert.Equal(210m, candidates[1].PriceEgp);
        Assert.Equal("https://almasrypharmacy.com/augmentin-1gm-tab.html", candidates[1].ProductUrl);

        var context = new DrugSearchContext(
            CleanedQueryEn: "AUGMENTIN 1 GM",
            BrandTokenEn: "AUGMENTIN",
            CommercialNameAr: "أوجمنتين 1 جم 14 قرص",
            Concentration: "1 GM",
            RawCommercialNameEn: "AUGMENTIN 1 GM 14 TABS");

        var best = ProductMatchValidator.SelectBestMatch(candidates, context);
        Assert.NotNull(best);
        Assert.Equal("اوجمنتين 1 جم أقراص", best!.TitleAr);
        Assert.Equal(210m, best.PriceEgp);
        Assert.True(best.IsAvailable);
    }
}
