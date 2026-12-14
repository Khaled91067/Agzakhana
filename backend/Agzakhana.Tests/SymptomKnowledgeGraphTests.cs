using System.Text.Json;
using Agzakhana.Core.Entities;
using Agzakhana.Infrastructure.AI;
using Agzakhana.Infrastructure.Persistence.Repositories;

namespace Agzakhana.Tests;

public class SymptomKnowledgeGraphTests
{
    private sealed record SeedRow(
        string Code,
        string NameEn,
        string NameAr,
        string? SynonymsEn,
        string? SynonymsAr,
        string BodySystem,
        bool IsCriticalRedFlag);

    [Fact]
    public void SeedJson_HasValidSchemaUniqueCodesAndRequiredTriageEntries()
    {
        var seedPath = Path.Combine(
            AppContext.BaseDirectory,
            "Persistence",
            "Seeding",
            "Data",
            "symptoms-seed.json");

        Assert.True(File.Exists(seedPath), $"Expected seed file at {seedPath}");

        var json = File.ReadAllText(seedPath);
        var rows = JsonSerializer.Deserialize<List<SeedRow>>(
            json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(rows);
        Assert.True(rows!.Count >= 150, $"Expected at least 150 seeded symptoms, found {rows.Count}.");

        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Code));
            Assert.True(seenCodes.Add(row.Code), $"Duplicate symptom code found: {row.Code}");
            Assert.False(string.IsNullOrWhiteSpace(row.NameEn));
            Assert.False(string.IsNullOrWhiteSpace(row.NameAr));
            Assert.False(string.IsNullOrWhiteSpace(row.BodySystem));
        }

        string[] requiredCodes =
        [
            "fever", "dizziness", "nausea_vomiting", "shortness_of_breath",
            "numbness", "chest_pain", "neck_stiffness", "blurred_vision",
            "leg_swelling", "bleeding", "headache", "dry_cough", "fainting"
        ];

        foreach (var code in requiredCodes)
        {
            Assert.Contains(code, seenCodes);
        }
    }

    [Fact]
    public void RankSymptoms_MatchesEgyptianColloquialArabicAndEnglishWithNormalization()
    {
        var catalog = new List<Symptom>
        {
            new()
            {
                Id = 1,
                Code = "shortness_of_breath",
                NameEn = "Shortness of Breath",
                NameAr = "ضيق في التنفس",
                SynonymsEn = "dyspnea|breathlessness",
                SynonymsAr = "نهجان|كرشة نفس|ضيق نفس",
                BodySystem = "Respiratory",
                IsCriticalRedFlag = true
            },
            new()
            {
                Id = 2,
                Code = "dizziness",
                NameEn = "Dizziness or Lightheadedness",
                NameAr = "دوخة أو دوار",
                SynonymsEn = "lightheaded|woozy",
                SynonymsAr = "دوخة|لفّة دماغ|عدم اتزان",
                BodySystem = "Neurological",
                IsCriticalRedFlag = false
            },
            new()
            {
                Id = 3,
                Code = "ankle_edema",
                NameEn = "Ankle or Foot Swelling",
                NameAr = "تورم الكاحلين أو القدمين",
                SynonymsEn = "swollen ankles|pedal edema",
                SynonymsAr = "ورم في الرجل|تورم القدمين",
                BodySystem = "Cardiovascular",
                IsCriticalRedFlag = false
            }
        };

        // Colloquial Egyptian Arabic synonym match
        var nahagan = SymptomRepository.RankSymptoms(catalog, "نهجان", 10);
        Assert.Single(nahagan);
        Assert.Equal("shortness_of_breath", nahagan[0].Code);

        // Alef/Taa-Marbuta normalization match ("دوخه" -> "دوخة")
        var dokha = SymptomRepository.RankSymptoms(catalog, "دوخه", 10);
        Assert.Single(dokha);
        Assert.Equal("dizziness", dokha[0].Code);

        // English synonym match
        var pedal = SymptomRepository.RankSymptoms(catalog, "pedal edema", 10);
        Assert.Single(pedal);
        Assert.Equal("ankle_edema", pedal[0].Code);
    }

    [Fact]
    public void DeduplicateAndSplitSideEffects_PromotesSeriousSeverityOverCommon()
    {
        var rows = new[]
        {
            new SymptomRepository.SideEffectProjection(10, "nausea_vomiting", "Nausea or Vomiting", "غثيان أو قيء", SideEffectSeverity.Common, "Gastrointestinal"),
            new SymptomRepository.SideEffectProjection(10, "nausea_vomiting", "Nausea or Vomiting", "غثيان أو قيء", SideEffectSeverity.Common, "Gastrointestinal"),
            new SymptomRepository.SideEffectProjection(20, "bleeding", "Unusual or Heavy Bleeding", "نزيف غير طبيعي أو غزير", SideEffectSeverity.Common, "Hematologic"),
            new SymptomRepository.SideEffectProjection(20, "bleeding", "Unusual or Heavy Bleeding", "نزيف غير طبيعي أو غزير", SideEffectSeverity.Serious, "Hematologic")
        };

        var (common, serious) = SymptomRepository.DeduplicateAndSplitSideEffects(rows);

        Assert.Single(common);
        Assert.Equal("nausea_vomiting", common[0].Code);
        Assert.Equal("Common", common[0].Severity);
        Assert.Equal("Gastrointestinal", common[0].BodySystem);

        Assert.Single(serious);
        Assert.Equal("bleeding", serious[0].Code);
        Assert.Equal("Serious", serious[0].Severity);
        Assert.Equal("Hematologic", serious[0].BodySystem);
    }

    [Fact]
    public void ClosedVocabularyMapper_DropsUnknownCodesAndDeduplicatesPerIngredient()
    {
        const string geminiJson = """
        {
          "mappings": [
            {
              "ingredientName": "LISINOPRIL",
              "sideEffects": [
                { "code": "dry_cough", "severity": "Common" },
                { "code": "throat_swelling", "severity": "Serious" },
                { "code": "hallucinated_nonexistent_code", "severity": "Serious" },
                { "code": "dry_cough", "severity": "Common" }
              ]
            },
            {
              "ingredientName": "DICLOFENAC",
              "sideEffects": [
                { "code": "stomach_pain", "severity": "Common" },
                { "code": "stomach_pain", "severity": "Serious" },
                { "code": "invented_symptom", "severity": "Common" }
              ]
            }
          ]
        }
        """;

        var validVocab = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dry_cough",
            "throat_swelling",
            "stomach_pain"
        };

        var (validMappings, droppedCount) =
            GeminiIngredientSideEffectMapperService.ParseAndValidateBatchResponse(geminiJson, validVocab);

        Assert.Equal(2, droppedCount);
        Assert.Equal(2, validMappings.Count);

        var lisinopril = validMappings["LISINOPRIL"];
        Assert.Equal(2, lisinopril.Count);
        Assert.Contains(lisinopril, x => x.Code == "dry_cough" && x.Severity == SideEffectSeverity.Common);
        Assert.Contains(lisinopril, x => x.Code == "throat_swelling" && x.Severity == SideEffectSeverity.Serious);

        var diclofenac = validMappings["DICLOFENAC"];
        Assert.Single(diclofenac);
        Assert.Equal("stomach_pain", diclofenac[0].Code);
        Assert.Equal(SideEffectSeverity.Serious, diclofenac[0].Severity);
    }
}
