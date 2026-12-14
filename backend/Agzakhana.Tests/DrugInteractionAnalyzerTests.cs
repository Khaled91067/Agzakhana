using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Core.Entities;

namespace Agzakhana.Tests;

public class DrugInteractionAnalyzerTests
{
    [Fact]
    public void DetectDuplicateIngredients_FlagsExactHighRiskParacetamolDuplication()
    {
        var drugs = new List<Drug>
        {
            new()
            {
                Id = 1,
                CommercialNameEn = "PANADOL ADVANCE 500MG 24 TABS",
                CommercialNameAr = "بانادول أدفانس 500 مجم",
                NormalizedIngredientsKey = "PARACETAMOL"
            },
            new()
            {
                Id = 2,
                CommercialNameEn = "ABIMOL 500MG 20 TABS",
                CommercialNameAr = "أبيمول 500 مجم",
                NormalizedIngredientsKey = "PARACETAMOL"
            }
        };

        var duplicates = DrugInteractionAnalyzer.DetectDuplicateIngredients(drugs);

        Assert.Single(duplicates);
        Assert.Equal("high", duplicates[0].Severity);
        Assert.Contains("PARACETAMOL", duplicates[0].DescriptionEn, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PARACETAMOL", duplicates[0].DescriptionAr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetectDuplicateIngredients_FlagsOverlappingIngredientInCombinationProduct()
    {
        var drugs = new List<Drug>
        {
            new()
            {
                Id = 10,
                CommercialNameEn = "AUGMENTIN 1 GM 14 TABS",
                CommercialNameAr = "أوجمنتين 1 جم",
                NormalizedIngredientsKey = "AMOXICILLIN + CLAVULANIC ACID"
            },
            new()
            {
                Id = 11,
                CommercialNameEn = "EMOX 500 MG CAPS",
                CommercialNameAr = "إيموكس 500 مجم",
                NormalizedIngredientsKey = "AMOXICILLIN"
            }
        };

        var duplicates = DrugInteractionAnalyzer.DetectDuplicateIngredients(drugs);

        Assert.Single(duplicates);
        Assert.Equal("moderate", duplicates[0].Severity);
        Assert.Contains("AMOXICILLIN", duplicates[0].DescriptionEn, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetectDuplicateIngredients_ReturnsEmptyForUnrelatedDrugs()
    {
        var drugs = new List<Drug>
        {
            new()
            {
                Id = 20,
                CommercialNameEn = "CONCOR 5 MG 30 TABS",
                CommercialNameAr = "كونكور 5 مجم",
                NormalizedIngredientsKey = "BISOPROLOL"
            },
            new()
            {
                Id = 21,
                CommercialNameEn = "ANTINAL 200 MG CAPS",
                CommercialNameAr = "أنتينال 200 مجم",
                NormalizedIngredientsKey = "NIFUROXAZIDE"
            }
        };

        var duplicates = DrugInteractionAnalyzer.DetectDuplicateIngredients(drugs);
        Assert.Empty(duplicates);
    }

    [Fact]
    public void MergeInteractions_DeduplicatesOrderInsensitivePairsAndUpgradesSeverity()
    {
        var deterministic = new List<DrugInteractionDto>
        {
            new("Drug A", "Drug B", "moderate", "Dup EN", "Dup AR", "Rec EN", "Rec AR")
        };

        var ai = new List<DrugInteractionDto>
        {
            // Same pair reversed, higher severity from AI
            new("Drug B", "Drug A", "high", "AI EN", "AI AR", "AI Rec EN", "AI Rec AR"),
            // Distinct pair
            new("Drug A", "Drug C", "low", "Minor EN", "Minor AR", "Minor Rec EN", "Minor Rec AR")
        };

        var merged = DrugInteractionAnalyzer.MergeInteractions(deterministic, ai);

        Assert.Equal(2, merged.Count);
        Assert.Equal("high", merged[0].Severity);
        Assert.Equal("Drug A", merged[0].DrugA);
        Assert.Equal("low", merged[1].Severity);
        Assert.Equal("high", DrugInteractionAnalyzer.ComputeOverallRisk("low", merged));
    }
}
