using Agzakhana.Application.Helpers;

namespace Agzakhana.Tests;

public class DrugBrandGroupingHelperTests
{
    [Theory]
    [InlineData("AUGMENTIN 1 GM 14 F.C. TABS.", "أوجمنتين 1 جم 14 قرص", "1 GM", "ORAL.SOLID", "AUGMENTIN", "augmentin", "1 GM • 14 Tabs")]
    [InlineData("AUGMENTIN 625 MG 10 F.C. TABS.", "أوجمنتين 625 مجم 10 أقراص", "625 MG", "ORAL.SOLID", "AUGMENTIN", "augmentin", "625 MG • 10 Tabs")]
    [InlineData("PANADOL EXTRA 24 TABS.", "بانادول إكسترا 24 قرص", null, "ORAL.SOLID", "PANADOL EXTRA", "panadol-extra", "24 Tabs")]
    [InlineData("PANADOL ADVANCE 500 MG 24 F.C. TABS.", "بانادول أدفانس 500 مجم 24 قرص", "500 MG", "ORAL.SOLID", "PANADOL ADVANCE", "panadol-advance", "500 MG • 24 Tabs")]
    [InlineData("CATAFLAM 50 MG 20 SUGAR C.TABS.", "كتافلام 50 مجم 20 قرص", "50 MG", "ORAL.SOLID", "CATAFLAM", "cataflam", "50 MG • 20 Tabs")]
    [InlineData("CONCOR 5 MG 30 F.C. TABS.", "كونكور 5 مجم 30 قرص", "5 MG", "ORAL.SOLID", "CONCOR", "concor", "5 MG • 30 Tabs")]
    [InlineData("CONCOR COR 2.5 MG 30 F.C. TABS.", "كونكور كور 2.5 مجم 30 قرص", "2.5 MG", "ORAL.SOLID", "CONCOR COR", "concor-cor", "2.5 MG • 30 Tabs")]
    public void ExtractBrandAndDosage_ParsesEgyptianCommercialNamesAccurately(
        string rawName,
        string rawNameAr,
        string? concentration,
        string? route,
        string expectedBrand,
        string expectedSlug,
        string expectedDosageLabel)
    {
        var result = DrugBrandGroupingHelper.ExtractBrandAndDosage(rawName, rawNameAr, concentration, route);

        Assert.Equal(expectedBrand, result.BaseBrandName);
        Assert.Equal(expectedSlug, result.Slug);
        Assert.Equal(expectedDosageLabel, result.DosageLabel);
        Assert.False(string.IsNullOrWhiteSpace(result.BaseBrandNameAr));
    }

    [Theory]
    [InlineData(false, false, "unknown")]
    [InlineData(false, true, "unknown")]
    [InlineData(true, true, "in_stock")]
    [InlineData(true, false, "out_of_stock")]
    public void ResolveStockStatus_MapsCachedAvailabilityDeterministically(
        bool hasCachedRows,
        bool anyInStock,
        string expectedStatus)
    {
        var status = DrugBrandGroupingHelper.ResolveStockStatus(hasCachedRows, anyInStock);
        Assert.Equal(expectedStatus, status);
    }
}
