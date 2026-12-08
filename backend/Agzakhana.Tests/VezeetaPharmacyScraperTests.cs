using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Tests;

public class VezeetaPharmacyScraperTests
{
    [Fact]
    public void ParseProducts_ParsesInStockProductWithDiscountedPriceAndImage()
    {
        const string json = """
        {
          "from": 1,
          "size": 10,
          "totalCount": 1,
          "productShapes": [
            {
              "productNameEn": "Panadol Extra 24 tablets",
              "productNameAr": "بانادول اكسترا 24 قرص",
              "newPrice": 54.0,
              "priceAfterDiscount": 49.5,
              "stockQuantity": 111,
              "maxAvailableQuantity": 10,
              "productUrlEn": "panadol-extra-24-f-c-tablet",
              "mainImageUrl": "https://dkud4u09qff41.cloudfront.net/Products/panadol.jpeg",
              "productAvaialabilities": { "avialableInPharmaciesCount": 3 }
            }
          ]
        }
        """;

        var candidates = VezeetaPharmacyScraper.ParseProducts(json);

        var item = Assert.Single(candidates);
        Assert.Equal("Panadol Extra 24 tablets", item.TitleEn);
        Assert.Equal("بانادول اكسترا 24 قرص", item.TitleAr);
        Assert.Equal(49.5m, item.PriceEgp);
        Assert.True(item.IsAvailable);
        Assert.Equal("https://www.vezeeta.com/en-eg/pharmacy/panadol-extra-24-f-c-tablet", item.ProductUrl);
        Assert.Equal("https://dkud4u09qff41.cloudfront.net/Products/panadol.jpeg", item.ImageUrl);
    }

    [Fact]
    public void ParseProducts_MarksOutOfStockWhenAllStockCountersAreZero()
    {
        const string json = """
        {
          "productShapes": [
            {
              "productNameEn": "Augmentin 375 mg - 10 Tablet",
              "productNameAr": "اوجمنتين 375 مجم 10 اقراص",
              "newPrice": 24.0,
              "priceAfterDiscount": null,
              "stockQuantity": 0,
              "maxAvailableQuantity": 0,
              "productUrlEn": "augmentin-375-mg-10-tablet",
              "mainImageUrl": "https://dkud4u09qff41.cloudfront.net/Products/aug.jpeg",
              "productAvaialabilities": { "avialableInPharmaciesCount": 0 }
            }
          ]
        }
        """;

        var candidates = VezeetaPharmacyScraper.ParseProducts(json);

        var item = Assert.Single(candidates);
        Assert.Equal(24.0m, item.PriceEgp);
        Assert.False(item.IsAvailable);
        Assert.Equal("https://www.vezeeta.com/en-eg/pharmacy/augmentin-375-mg-10-tablet", item.ProductUrl);
    }

    [Fact]
    public void BuildProductUrl_HandlesEnglishArabicAndFallbackSlugs()
    {
        Assert.Equal(
            "https://www.vezeeta.com/en-eg/pharmacy/augmentin-1-gm-14-tablets",
            VezeetaPharmacyScraper.BuildProductUrl("augmentin-1-gm-14-tablets", "أوجمنتين-1-جم"));

        var arabicUrl = VezeetaPharmacyScraper.BuildProductUrl(null, "بانادول-اكسترا-24-قرص");
        Assert.StartsWith("https://www.vezeeta.com/ar-eg/pharmacy/", arabicUrl);

        Assert.Equal(
            "https://www.vezeeta.com/en-eg/pharmacy",
            VezeetaPharmacyScraper.BuildProductUrl(null, null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not-valid-json")]
    [InlineData("{}")]
    [InlineData("{\"productShapes\": null}")]
    public void ParseProducts_ReturnsEmptyListForMalformedOrEmptyJson(string rawJson)
    {
        var candidates = VezeetaPharmacyScraper.ParseProducts(rawJson);
        Assert.Empty(candidates);
    }
}
