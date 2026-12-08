using System.Globalization;
using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Infrastructure.AI;

public sealed record CandidateSearchHit(
    DrugSearchItemDto Drug,
    int QueryPriority,
    int SearchRank);

public static partial class PrescriptionCandidateRanker
{
    [GeneratedRegex(
        @"(?<![A-Za-z0-9.])(\d+(?:\.\d+)?)\s*(?:(MG|GM|G|MCG|UG|IU|%)(?![A-Za-z0-9])|(مجم|ملجم|جم|ميكروجرام))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrengthRegex();

    private readonly record struct NormalizedStrength(decimal Value, string UnitFamily);

    /// <summary>
    /// Re-ranks deduplicated catalog search candidates by query origin, search rank,
    /// concentration match, and dosage form match, returning the top <paramref name="maxResults"/> items.
    /// </summary>
    public static List<DrugSearchItemDto> RankCandidates(
        IEnumerable<CandidateSearchHit> hits,
        string extractedName,
        string? concentration,
        string? dosageForm,
        int maxResults = 3)
    {
        var targetStrengths = ExtractStrengths(concentration);
        var targetForm = NormalizeDosageForm(dosageForm);
        var primaryBrand = ExtractFirstWord(extractedName);

        // Deduplicate by Drug.Id, keeping the best (lowest) QueryPriority / SearchRank hit
        var bestHitByDrugId = new Dictionary<int, CandidateSearchHit>();
        foreach (var hit in hits)
        {
            if (!bestHitByDrugId.TryGetValue(hit.Drug.Id, out var existing) ||
                hit.QueryPriority < existing.QueryPriority ||
                (hit.QueryPriority == existing.QueryPriority && hit.SearchRank < existing.SearchRank))
            {
                bestHitByDrugId[hit.Drug.Id] = hit;
            }
        }

        return bestHitByDrugId.Values
            .Select(hit => new
            {
                hit.Drug,
                Score = ScoreCandidate(hit, primaryBrand, targetStrengths, targetForm),
                hit.QueryPriority,
                hit.SearchRank
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.QueryPriority)
            .ThenBy(x => x.SearchRank)
            .Take(maxResults)
            .Select(x => x.Drug)
            .ToList();
    }

    public static bool HasStrongMatch(
        IReadOnlyList<DrugSearchItemDto> primaryResults,
        string extractedName,
        string? concentration,
        string? dosageForm)
    {
        if (primaryResults.Count == 0)
        {
            return false;
        }

        var top = primaryResults[0];
        var primaryBrand = ExtractFirstWord(extractedName);
        if (string.IsNullOrWhiteSpace(primaryBrand) ||
            !top.CommercialNameEn.Contains(primaryBrand, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var targetStrengths = ExtractStrengths(concentration);
        if (targetStrengths.Count > 0)
        {
            var candidateStrengths = ExtractStrengths($"{top.Concentration} {top.CommercialNameEn}");
            if (candidateStrengths.Count > 0 && !StrengthsMatch(targetStrengths, candidateStrengths))
            {
                return false;
            }
        }

        var targetForm = NormalizeDosageForm(dosageForm);
        if (!string.IsNullOrEmpty(targetForm))
        {
            var candidateForm = DetectCandidateDosageForm(top);
            if (!string.IsNullOrEmpty(candidateForm) && candidateForm != targetForm)
            {
                return false;
            }
        }

        return true;
    }

    private static int ScoreCandidate(
        CandidateSearchHit hit,
        string primaryBrand,
        List<NormalizedStrength> targetStrengths,
        string? targetForm)
    {
        var score = hit.QueryPriority switch
        {
            0 => 35, // Primary extractedName query
            1 => 20, // First alternativeGuess
            2 => 15, // Second alternativeGuess
            _ => 10  // Third+ alternativeGuess
        };

        score += Math.Max(0, 12 - hit.SearchRank * 2);

        if (!string.IsNullOrWhiteSpace(primaryBrand) &&
            hit.Drug.CommercialNameEn.StartsWith(primaryBrand, StringComparison.OrdinalIgnoreCase))
        {
            score += 15;
        }

        // Concentration / strength boost or mismatch penalty
        if (targetStrengths.Count > 0)
        {
            var candidateStrengths = ExtractStrengths($"{hit.Drug.Concentration} {hit.Drug.CommercialNameEn}");
            if (candidateStrengths.Count > 0)
            {
                score += StrengthsMatch(targetStrengths, candidateStrengths) ? 60 : -25;
            }
        }

        // Dosage form boost or mismatch penalty
        if (!string.IsNullOrEmpty(targetForm))
        {
            var candidateForm = DetectCandidateDosageForm(hit.Drug);
            if (!string.IsNullOrEmpty(candidateForm))
            {
                score += candidateForm == targetForm ? 45 : -15;
            }
        }

        return score;
    }

    public static string? NormalizeDosageForm(string? rawForm)
    {
        if (string.IsNullOrWhiteSpace(rawForm))
        {
            return null;
        }

        var text = rawForm.Trim().ToUpperInvariant();

        if (ContainsAny(text, "TAB", "CAPLET", "قرص", "أقراص", "اقراص")) return "tabs";
        if (ContainsAny(text, "CAP", "كبسول")) return "caps";
        if (ContainsAny(text, "SYR", "SUSP", "DRINK", "شراب", "معلق")) return "syrup";
        if (ContainsAny(text, "VIAL", "فيال")) return "vials";
        if (ContainsAny(text, "AMP", "أمبول", "امبول", "INJ", "حقن")) return "ampoules";
        if (ContainsAny(text, "SACHET", "EFF", "GRANULE", "POWDER", "فوار", "كيس", "أكياس", "اكياس")) return "sachets";
        if (ContainsAny(text, "SUPP", "لبوس")) return "suppositories";
        if (ContainsAny(text, "CREAM", "OINT", "GEL", "LOTION", "كريم", "مرهم", "جل")) return "topical";
        if (ContainsAny(text, "DROP", "قطرة", "نقط")) return "drops";
        if (ContainsAny(text, "SPRAY", "INHAL", "بخاخ", "بخاخة")) return "spray";

        return null;
    }

    private static string? DetectCandidateDosageForm(DrugSearchItemDto drug)
    {
        var combined = $"{drug.CommercialNameEn} {drug.CommercialNameAr} {drug.Route}";
        return NormalizeDosageForm(combined);
    }

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string ExtractFirstWord(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }
        return text.Trim().Split([' ', '-', '/', '+'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
    }

    private static List<NormalizedStrength> ExtractStrengths(string? text)
    {
        var results = new List<NormalizedStrength>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return results;
        }

        foreach (Match match in StrengthRegex().Matches(text))
        {
            if (!decimal.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var val) ||
                val <= 0)
            {
                continue;
            }

            var unit = match.Groups[2].Success
                ? match.Groups[2].Value.ToUpperInvariant()
                : match.Groups[3].Value;

            var normalized = unit switch
            {
                "G" or "GM" or "جم" => new NormalizedStrength(val * 1000m, "MG"),
                "MG" or "مجم" or "ملجم" => new NormalizedStrength(val, "MG"),
                "MCG" or "UG" or "ميكروجرام" => new NormalizedStrength(val, "MCG"),
                "IU" => new NormalizedStrength(val, "IU"),
                "%" => new NormalizedStrength(val, "%"),
                _ => default
            };

            if (!string.IsNullOrEmpty(normalized.UnitFamily))
            {
                results.Add(normalized);
            }
        }

        return results;
    }

    private static bool StrengthsMatch(
        IReadOnlyList<NormalizedStrength> target,
        IReadOnlyList<NormalizedStrength> candidate)
    {
        static bool Close(decimal a, decimal b)
        {
            var max = Math.Max(a, b);
            return max > 0 && Math.Abs(a - b) / max <= 0.02m;
        }

        foreach (var t in target)
        {
            if (candidate.Any(c => c.UnitFamily == t.UnitFamily && Close(t.Value, c.Value)))
            {
                return true;
            }
        }

        // Combination-drug sum match (e.g., 625 mg == 500 + 125 mg, 1 g == 875 + 125 mg)
        foreach (var family in target.Select(s => s.UnitFamily).Distinct())
        {
            var tGroup = target.Where(s => s.UnitFamily == family).ToList();
            var cGroup = candidate.Where(s => s.UnitFamily == family).ToList();
            if (cGroup.Count == 0) continue;

            if (tGroup.Count == 1 && cGroup.Count >= 2 && Close(tGroup[0].Value, cGroup.Sum(c => c.Value)))
            {
                return true;
            }

            if (cGroup.Count == 1 && tGroup.Count >= 2 && Close(cGroup[0].Value, tGroup.Sum(t => t.Value)))
            {
                return true;
            }
        }

        return false;
    }
}
