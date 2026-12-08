using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Tests;

public class DelmarAttallaPharmacyScraperTests
{
    [Fact]
    public void ParseProducts_ExtractsSplitRscChunks_PriceFallback_StockAndUrls()
    {
        const string rscJson = """
        3d:["$","$L75",null,{"bestSellingProducts":null,"products":{"totalCount":3,"items":[{"__typename":"Product","id":"1","name":"Augmentin 1 Gm 14 Tab","imgSrc":"https://cdn.delmar-attalla.com/assets/catalog/1/1.jpg","slug":"/medicine/infections/augmentin-1-gm-14-tab","price":{"actual":{"amount":210,"currency":{"code":"EGP"}},"list":{"amount":210}},"availabilityData":{"isAvailable":true,"isInStock":true,"availableQuantity":5}},{"__typename":"Product","id":"2","name":"Augmentin 625 Mg 10 Tab","imgSrc":"https://cdn.delmar-attalla.com/assets/catalog/2/2.jpg","slug":"medicine/infections/augmentin-625-mg-10-tab","price":{"actual":{"amount":0},"list":{"amount":117}},"availabilityData":{"isAvailable":false,"isInStock":false,"availableQuantity":0}},{"__typename":"Product","id":"3","name":"Augmentin 457 Mg/ 5 Ml Syrup 70 Ml","images":[{"url":"https://cdn.delmar-attalla.com/assets/catalog/3/3.jpg"}],"slug":"medicine/infections/augmentin-457-mg-5-ml-syrup-70-ml","price":{"actual":{"amount":137}},"availabilityData":{"isAvailable":true,"isInStock":true,"availableQuantity":4}}]}}]
        """;

        // Split the RSC payload across two adjacent self.__next_f.push([1,"..."]) script tags
        var midpoint = rscJson.Length / 2;
        var part1 = JsonSerializer.Serialize(rscJson[..midpoint]);
        var part2 = JsonSerializer.Serialize(rscJson[midpoint..]);

        var html = $"""
            <html><body>
            <script>self.__next_f.push([1,{part1}])</script>
            <script>self.__next_f.push([1,{part2}])</script>
            </body></html>
            """;

        var candidates = DelmarAttallaPharmacyScraper.ParseProducts(html);

        Assert.Equal(3, candidates.Count);

        // Item 1: in-stock, leading slash trimmed on slug
        Assert.Equal("Augmentin 1 Gm 14 Tab", candidates[0].TitleEn);
        Assert.Equal(210m, candidates[0].PriceEgp);
        Assert.True(candidates[0].IsAvailable);
        Assert.Equal("https://www.delmar-attalla.com/en-US/product/medicine/infections/augmentin-1-gm-14-tab", candidates[0].ProductUrl);

        // Item 2: out-of-stock, fell back to price.list.amount (117)
        Assert.Equal("Augmentin 625 Mg 10 Tab", candidates[1].TitleEn);
        Assert.Equal(117m, candidates[1].PriceEgp);
        Assert.False(candidates[1].IsAvailable);

        // Item 3: image fell back to images[0].url
        Assert.Equal("https://cdn.delmar-attalla.com/assets/catalog/3/3.jpg", candidates[2].ImageUrl);
        Assert.True(candidates[2].IsAvailable);

        // Validate ProductMatchValidator selects exact Augmentin 1 GM 14 Tabs match
        var context = new DrugSearchContext(
            CleanedQueryEn: "AUGMENTIN 1 GM",
            BrandTokenEn: "AUGMENTIN",
            CommercialNameAr: "أوجمنتين 1 جم 14 قرص",
            Concentration: "1 GM",
            RawCommercialNameEn: "AUGMENTIN 1 GM 14 TABS");

        var best = ProductMatchValidator.SelectBestMatch(candidates, context);
        Assert.NotNull(best);
        Assert.Equal("Augmentin 1 Gm 14 Tab", best!.TitleEn);
        Assert.Equal(210m, best.PriceEgp);
    }
}
