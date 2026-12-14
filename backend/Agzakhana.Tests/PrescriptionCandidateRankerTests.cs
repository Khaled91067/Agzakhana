using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Tests;

public class PrescriptionCandidateRankerTests
{
    [Fact]
    public void RankCandidates_BoostsExactConcentrationAndDosageFormMatch()
    {
        var hits = new[]
        {
            new CandidateSearchHit(
                new DrugSearchItemDto(1, "AUGMENTIN 375 MG 10 TABS", "أوجمنتين 375 مجم 10 أقراص", "375 MG", "ORAL", "GSK", 72m),
                QueryPriority: 0,
                SearchRank: 0),
            new CandidateSearchHit(
                new DrugSearchItemDto(2, "AUGMENTIN 1.2 GM VIAL", "أوجمنتين 1.2 جم فيال", "1.2 GM", "INJECTION", "GSK", 95m),
                QueryPriority: 0,
                SearchRank: 1),
            new CandidateSearchHit(
                new DrugSearchItemDto(3, "AUGMENTIN 1 GM 14 TABS", "أوجمنتين 1 جم 14 قرص", "1 GM", "ORAL", "GSK", 156m),
                QueryPriority: 0,
                SearchRank: 2),
            new CandidateSearchHit(
                new DrugSearchItemDto(4, "AUGMENTIN 156.25 MG/5ML SYRUP", "أوجمنتين شراب", "156.25 MG", "ORAL", "GSK", 65m),
                QueryPriority: 0,
                SearchRank: 3)
        };

        var ranked = PrescriptionCandidateRanker.RankCandidates(
            hits,
            extractedName: "Augmentin",
            concentration: "1000 mg",
            dosageForm: "Tabs",
            maxResults: 3);

        Assert.Equal(3, ranked.Count);
        Assert.Equal(3, ranked[0].Id); // 1 GM == 1000 mg AND Tabs
    }

    [Fact]
    public void RankCandidates_PromotesAlternativeGuessWhenConcentrationAndFormMatchArabicClue()
    {
        var hits = new[]
        {
            // Primary guess matched wrong form (tablets)
            new CandidateSearchHit(
                new DrugSearchItemDto(10, "CATAFLAM 50 MG 20 TABS", "كتافلام 50 مجم 20 قرص", "50 MG", "ORAL", "Novartis", 62m),
                QueryPriority: 0,
                SearchRank: 0),
            // Alternative guess matched exact sachets/effervescent form ("فوار") + 50 MG
            new CandidateSearchHit(
                new DrugSearchItemDto(11, "CATAFAST 50 MG 9 SACHETS", "كتافاست 50 مجم 9 أكياس فوار", "50 MG", "ORAL", "Novartis", 54m),
                QueryPriority: 1,
                SearchRank: 0)
        };

        var ranked = PrescriptionCandidateRanker.RankCandidates(
            hits,
            extractedName: "Cataflam",
            concentration: "50 mg",
            dosageForm: "فوار",
            maxResults: 3);

        Assert.Equal(2, ranked.Count);
        Assert.Equal(11, ranked[0].Id); // Catafast Sachets beats Cataflam Tabs for "فوار"
    }

    [Fact]
    public void RankCandidates_DeduplicatesByDrugIdAndRespectsMaxResults()
    {
        var drugA = new DrugSearchItemDto(20, "HIBIOTIC 1 GM 16 TABS", "هايبوتيك 1 جم 16 قرص", "1 GM", "ORAL", "Amoun", 110m);
        var drugB = new DrugSearchItemDto(21, "CURAM 1 GM 14 TABS", "كيورام 1 جم 14 قرص", "1 GM", "ORAL", "Sandoz", 120m);
        var drugC = new DrugSearchItemDto(22, "MEGAMOX 1 GM 14 TABS", "ميجاموكس 1 جم 14 قرص", "1 GM", "ORAL", "GSK", 115m);
        var drugD = new DrugSearchItemDto(23, "E-MOXCLAV 1 GM 14 TABS", "إيموكسكلاف 1 جم", "1 GM", "ORAL", "EIPICO", 105m);

        var hits = new[]
        {
            new CandidateSearchHit(drugA, QueryPriority: 0, SearchRank: 0),
            new CandidateSearchHit(drugA, QueryPriority: 1, SearchRank: 0), // Duplicate ID
            new CandidateSearchHit(drugB, QueryPriority: 1, SearchRank: 1),
            new CandidateSearchHit(drugC, QueryPriority: 2, SearchRank: 0),
            new CandidateSearchHit(drugD, QueryPriority: 3, SearchRank: 0)
        };

        var ranked = PrescriptionCandidateRanker.RankCandidates(hits, "Hibiotic", "1 GM", "Tabs", maxResults: 3);

        Assert.Equal(3, ranked.Count);
        Assert.Equal(3, ranked.Select(d => d.Id).Distinct().Count());
        Assert.Equal(20, ranked[0].Id);
    }

    [Fact]
    public void HasStrongMatch_ReturnsFalseWhenConcentrationOrFormMismatches()
    {
        var results = new[]
        {
            new DrugSearchItemDto(30, "BRUFEN 600 MG 30 TABS", "بروفين 600 مجم", "600 MG", "ORAL", "Abbott", 55m)
        };

        Assert.True(PrescriptionCandidateRanker.HasStrongMatch(results, "Brufen", "600 mg", "Tabs"));
        Assert.False(PrescriptionCandidateRanker.HasStrongMatch(results, "Brufen", "400 mg", "Tabs"));
        Assert.False(PrescriptionCandidateRanker.HasStrongMatch(results, "Brufen", "600 mg", "Syrup"));
    }
}
