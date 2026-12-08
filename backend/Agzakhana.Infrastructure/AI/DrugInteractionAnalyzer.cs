using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Core.Entities;

namespace Agzakhana.Infrastructure.AI;

public static partial class DrugInteractionAnalyzer
{
    private static readonly HashSet<string> HighRiskDuplicateIngredients = new(StringComparer.OrdinalIgnoreCase)
    {
        "PARACETAMOL", "ACETAMINOPHEN",
        "DICLOFENAC", "DICLOFENAC SODIUM", "DICLOFENAC POTASSIUM",
        "IBUPROFEN", "KETOPROFEN", "NAPROXEN", "MELOXICAM", "PIROXICAM", "CELECOXIB", "ETORICOXIB", "INDOMETHACIN",
        "ASPIRIN", "ACETYLSALICYLIC ACID",
        "WARFARIN", "RIVAROXABAN", "APIXABAN", "DABIGATRAN", "ENOXAPARIN", "CLOPIDOGREL", "TICAGRELOR",
        "DIGOXIN", "LITHIUM", "AMIODARONE", "THEOPHYLLINE",
        "INSULIN", "GLIMEPIRIDE", "GLIBENCLAMIDE", "GLICLAZIDE", "METFORMIN",
        "TRAMADOL", "CODEINE", "MORPHINE", "PREGABALIN", "GABAPENTIN"
    };

    private static readonly HashSet<string> NoiseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNKNOWN", "N/A", "NA", "NONE", "NULL", "MG", "GM", "G", "ML", "MCG", "IU"
    };

    [GeneratedRegex(@"\b\d+(?:\.\d+)?\s*(?:MG|GM|G|MCG|UG|IU|ML|%)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DosageNoiseRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    public static List<string> ExtractIngredientTokens(Drug drug)
    {
        var raw = !string.IsNullOrWhiteSpace(drug.NormalizedIngredientsKey)
            ? drug.NormalizedIngredientsKey
            : drug.ScientificNameRaw;

        return ExtractIngredientTokens(raw);
    }

    public static List<string> ExtractIngredientTokens(string? rawIngredients)
    {
        if (string.IsNullOrWhiteSpace(rawIngredients))
        {
            return new List<string>();
        }

        var cleaned = DosageNoiseRegex().Replace(rawIngredients, string.Empty);
        var parts = cleaned.Split(['+', ',', '/', ';', '&', '|'], StringSplitOptions.RemoveEmptyEntries);
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in parts)
        {
            var normalized = WhitespaceRegex().Replace(part.Trim().Trim('.', '(', ')', '-', ':'), " ").Trim().ToUpperInvariant();
            if (normalized.Length < 3 || NoiseTokens.Contains(normalized) || normalized.All(c => char.IsDigit(c) || c == '.'))
            {
                continue;
            }

            tokens.Add(normalized);
        }

        return tokens.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<DrugInteractionDto> DetectDuplicateIngredients(IReadOnlyList<Drug> drugs)
    {
        var findings = new List<DrugInteractionDto>();
        if (drugs.Count < 2)
        {
            return findings;
        }

        var tokensByDrug = drugs.Select(d => (Drug: d, Tokens: ExtractIngredientTokens(d))).ToList();

        for (var i = 0; i < tokensByDrug.Count; i++)
        {
            if (tokensByDrug[i].Tokens.Count == 0)
            {
                continue;
            }

            for (var j = i + 1; j < tokensByDrug.Count; j++)
            {
                if (tokensByDrug[j].Tokens.Count == 0)
                {
                    continue;
                }

                var shared = tokensByDrug[i].Tokens
                    .Intersect(tokensByDrug[j].Tokens, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (shared.Count == 0)
                {
                    continue;
                }

                var drugA = tokensByDrug[i].Drug;
                var drugB = tokensByDrug[j].Drug;

                var isExactSameFormula = shared.Count == tokensByDrug[i].Tokens.Count &&
                                         shared.Count == tokensByDrug[j].Tokens.Count;
                var isHighRisk = isExactSameFormula ||
                                 shared.Any(s => HighRiskDuplicateIngredients.Contains(s) ||
                                                 HighRiskDuplicateIngredients.Any(h => s.Contains(h, StringComparison.OrdinalIgnoreCase)));

                var severity = isHighRisk ? "high" : "moderate";
                var sharedLabel = string.Join(", ", shared);

                var descEn = isExactSameFormula
                    ? $"Duplicate active ingredient(s) detected: both medications contain {sharedLabel}. Taking both together can cause accidental double-dosing."
                    : $"Overlapping active ingredient detected ({sharedLabel}). Combining these products may lead to excessive dosing or additive side effects.";

                var descAr = isExactSameFormula
                    ? $"تم رصد تكرار نفس المادة الفعالة ({sharedLabel}) في الدواءين. تناول الدواءين معاً قد يؤدي إلى مضاعفة الجرعة دون قصد."
                    : $"تم رصد تداخل في المادة الفعالة ({sharedLabel}) بين الدواءين، مما قد يزيد خطر الجرعة الزائدة أو الآثار الجانبية.";

                var recEn = "Do not take both medications together without confirming with your doctor or pharmacist; you may only need one of them.";
                var recAr = "لا تتناول الدواءين معاً قبل مراجعة الطبيب أو الصيدلي، فقد يكفي استخدام أحدهما فقط.";

                findings.Add(new DrugInteractionDto(
                    DrugA: drugA.CommercialNameEn,
                    DrugB: drugB.CommercialNameEn,
                    Severity: severity,
                    DescriptionEn: descEn,
                    DescriptionAr: descAr,
                    RecommendationEn: recEn,
                    RecommendationAr: recAr));
            }
        }

        return findings;
    }

    public static List<DrugInteractionDto> MergeInteractions(
        IReadOnlyList<DrugInteractionDto> deterministic,
        IReadOnlyList<DrugInteractionDto> aiInteractions)
    {
        var merged = new List<DrugInteractionDto>(deterministic.Count + aiInteractions.Count);
        var pairIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in deterministic)
        {
            var key = BuildPairKey(item.DrugA, item.DrugB);
            if (!pairIndex.ContainsKey(key))
            {
                pairIndex[key] = merged.Count;
                merged.Add(item);
            }
        }

        foreach (var ai in aiInteractions)
        {
            var key = BuildPairKey(ai.DrugA, ai.DrugB);
            if (pairIndex.TryGetValue(key, out var existingIdx))
            {
                // Keep deterministic duplicate warning, but upgrade severity if AI rated it higher
                var existing = merged[existingIdx];
                if (SeverityRank(ai.Severity) > SeverityRank(existing.Severity))
                {
                    merged[existingIdx] = existing with { Severity = ai.Severity };
                }
            }
            else
            {
                pairIndex[key] = merged.Count;
                merged.Add(ai);
            }
        }

        return merged
            .OrderByDescending(i => SeverityRank(i.Severity))
            .ToList();
    }

    public static string ComputeOverallRisk(string? aiOverallRisk, IReadOnlyList<DrugInteractionDto> interactions)
    {
        var highestFromItems = interactions.Count == 0
            ? 0
            : interactions.Max(i => SeverityRank(i.Severity));

        var aiRank = RiskRank(aiOverallRisk);
        var finalRank = Math.Max(highestFromItems, aiRank);

        return finalRank switch
        {
            3 => "high",
            2 => "moderate",
            1 => "low",
            _ => "none"
        };
    }

    private static string BuildPairKey(string a, string b)
    {
        var normA = NormalizeDrugPairToken(a);
        var normB = NormalizeDrugPairToken(b);
        return string.Compare(normA, normB, StringComparison.OrdinalIgnoreCase) <= 0
            ? $"{normA}||{normB}"
            : $"{normB}||{normA}";
    }

    private static string NormalizeDrugPairToken(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }
        return WhitespaceRegex().Replace(name.Trim().ToUpperInvariant(), " ");
    }

    private static int SeverityRank(string? severity) => severity?.Trim().ToLowerInvariant() switch
    {
        "high" => 3,
        "moderate" => 2,
        "low" => 1,
        _ => 0
    };

    private static int RiskRank(string? risk) => risk?.Trim().ToLowerInvariant() switch
    {
        "high" => 3,
        "moderate" => 2,
        "low" => 1,
        _ => 0
    };
}
