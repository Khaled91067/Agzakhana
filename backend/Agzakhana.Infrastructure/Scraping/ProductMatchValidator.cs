using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.Availability;

namespace Agzakhana.Infrastructure.Scraping;

public record ScrapedProductCandidate(
    string TitleEn,
    string? TitleAr,
    decimal? PriceEgp,
    bool IsAvailable,
    string? ProductUrl,
    string? ImageUrl = null);

public static partial class ProductMatchValidator
{
    [GeneratedRegex(@"[\u064B-\u065F\u0670\u0640]", RegexOptions.CultureInvariant)]
    private static partial Regex ArabicDiacriticsRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(GM|G|MG|MCG|UG|IU|ML|%)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SimpleConcentrationRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9.])(\d+(?:\.\d+)?)\s*(?:(MG|GM|G|MCG|UG|IU|%)(?![A-Za-z0-9])|(مجم|ملجم|جم|ميكروجرام))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrengthTokenRegex();

    [GeneratedRegex(
        @"(?<!/\s*)(?<![A-Za-z0-9])(\d+)\s*(?:F\.?\s*C\.?\s*|S\.?\s*C\.?\s*|E\.?\s*C\.?\s*|SUGAR\s*C\.?\s*|FILM\s*COATED\s*|CHEWABLE\s*|EFFERVESCENT\s*|OPTIZORB\s*|CAPLETS?\s*)?(?:TABS?\.?|TABLETS?|CAPS?\.?|CAPSULES?|SACHETS?|VIALS?|AMPS?\.?|AMPOULES?|SUPP(?:OSITORIES)?|BOTTLES?|STRIPS?|BLISTERS?|قرص|اقراص|أقراص|كبسول|كبسولة|كبسولات|اكياس|أكياس)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackCountRegex();

    [GeneratedRegex(
        @"(?<!/\s*)(?<![A-Za-z0-9])(\d+)\s*(?:ML|مل)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VolumePackRegex();

    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9]*", RegexOptions.CultureInvariant)]
    private static partial Regex FirstEnglishWordRegex();

    public static ScrapedProductCandidate? SelectBestMatch(
        IEnumerable<ScrapedProductCandidate> candidates,
        DrugSearchContext context)
    {
        var brandEn = context.BrandTokenEn.Trim();
        var normalizedArFull = NormalizeArabic(context.CommercialNameAr);
        var primaryArToken = ExtractPrimaryArabicToken(normalizedArFull);
        var concentrationVariants = BuildConcentrationVariants(context.Concentration);
        var targetStrengths = ExtractStrengths(context.Concentration);
        if (targetStrengths.Count == 0)
        {
            targetStrengths = ExtractStrengths(context.RawCommercialNameEn ?? context.CleanedQueryEn);
        }
        var extraQueryWords = ExtractExtraQueryWords(context.CleanedQueryEn, brandEn);
        var targetPackCount = ExtractPackCount(context.RawCommercialNameEn ?? context.CleanedQueryEn);

        ScrapedProductCandidate? bestCandidate = null;
        var bestScore = int.MinValue;

        foreach (var candidate in candidates)
        {
            var titleEn = candidate.TitleEn?.Trim() ?? string.Empty;
            var titleAr = candidate.TitleAr?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(titleEn) && string.IsNullOrWhiteSpace(titleAr))
            {
                continue;
            }

            var matchesBrandEn = !string.IsNullOrWhiteSpace(brandEn) &&
                ContainsPrimaryBrandTokenEn(titleEn, brandEn);

            var normalizedCandidateAr = NormalizeArabic($"{titleAr} {titleEn}");
            var matchesBrandAr =
                (!string.IsNullOrWhiteSpace(normalizedArFull) &&
                 normalizedArFull.Length >= 3 &&
                 normalizedCandidateAr.Contains(normalizedArFull, StringComparison.Ordinal)) ||
                (!string.IsNullOrWhiteSpace(primaryArToken) &&
                 ContainsPrimaryArabicBrandToken(normalizedCandidateAr, primaryArToken));

            // Strict primary-brand requirement: never let secondary words (e.g., COLD, ACUTE, TABS, EXTRA)
            // satisfy the match on their own, and reject unrelated products (shampoos/cosmetics/other brands).
            if (!matchesBrandEn && !matchesBrandAr)
            {
                continue;
            }

            // Strict brand-head check: prevent matching a branded product (e.g., "Panadol Advance Paracetamol")
            // when the target is a generic or different brand (e.g., "PARACETAMOL").
            if (!string.IsNullOrWhiteSpace(titleEn) && !string.IsNullOrWhiteSpace(brandEn))
            {
                var candidateHeadWord = ExtractLeadingEnglishWord(titleEn);
                if (!string.IsNullOrWhiteSpace(candidateHeadWord) &&
                    !IsCompatibleBrandHead(candidateHeadWord, brandEn, context.CleanedQueryEn))
                {
                    continue;
                }
            }

            // Strict concentration / strength matching: if both target and candidate specify a
            // strength (e.g., 375 mg vs 625 mg), reject any mismatch.
            var candidateStrengths = ExtractStrengths($"{titleEn} {titleAr}");
            var hasStrengthMatch = false;
            if (targetStrengths.Count > 0 && candidateStrengths.Count > 0)
            {
                hasStrengthMatch = StrengthsMatch(targetStrengths, candidateStrengths);
                if (!hasStrengthMatch)
                {
                    continue;
                }
            }

            // Pack-size / unit-count validation & scoring
            var candidatePackCount = ExtractPackCount($"{titleEn} {titleAr}");
            var packScoreAdjustment = 0;
            if (targetPackCount.HasValue && candidatePackCount.HasValue)
            {
                if (targetPackCount.Value == candidatePackCount.Value)
                {
                    packScoreAdjustment = 80;
                }
                else
                {
                    var ratio = Math.Max(targetPackCount.Value, candidatePackCount.Value) /
                                (double)Math.Min(targetPackCount.Value, candidatePackCount.Value);
                    if (ratio > 1.5)
                    {
                        // Reject significant pack-size mismatch (e.g. 20 tabs vs 48 tabs)
                        continue;
                    }

                    packScoreAdjustment = -25;
                }
            }

            var score = packScoreAdjustment;
            if (matchesBrandEn)
            {
                score += 50;
                if (titleEn.StartsWith(brandEn, StringComparison.OrdinalIgnoreCase))
                {
                    score += 30;
                }
            }
            if (matchesBrandAr)
            {
                score += 40;
                if (!string.IsNullOrWhiteSpace(primaryArToken) &&
                    NormalizeArabic(titleAr).StartsWith(primaryArToken, StringComparison.Ordinal))
                {
                    score += 20;
                }
            }

            // Concentration scoring (strongly prefer exact concentration match)
            if (hasStrengthMatch)
            {
                score += 100;
            }
            else if (concentrationVariants.Count > 0)
            {
                var combinedCompact = CompactForConcentration($"{titleEn} {titleAr}");
                if (concentrationVariants.Any(v => combinedCompact.Contains(v, StringComparison.OrdinalIgnoreCase)))
                {
                    score += 100;
                }
            }

            // Extra descriptor word matching (e.g., "EXTRA", "ADVANCE", "DUO", "FORTE")
            foreach (var word in extraQueryWords)
            {
                if (ContainsBrandTokenEn(titleEn, word))
                {
                    score += 20;
                }
            }

            if (candidate.IsAvailable)
            {
                score += 15;
            }

            if (candidate.PriceEgp.HasValue && candidate.PriceEgp.Value > 0)
            {
                score += 5;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestCandidate = candidate;
            }
        }

        return bestCandidate;
    }

    public static int? ExtractPackCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = PackCountRegex().Match(text);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var count) && count > 0)
        {
            return count;
        }

        var volMatch = VolumePackRegex().Match(text);
        if (volMatch.Success && int.TryParse(volMatch.Groups[1].Value, out var vol) && vol >= 15)
        {
            return vol;
        }

        return null;
    }

    private static string? ExtractLeadingEnglishWord(string text)
    {
        var match = FirstEnglishWordRegex().Match(text);
        return match.Success ? match.Value : null;
    }

    private static bool IsCompatibleBrandHead(string candidateHeadWord, string targetBrandEn, string targetQueryEn)
    {
        if (candidateHeadWord.Equals(targetBrandEn, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Allow minor brand stem inflection (e.g., "Panadol" vs "Panadols")
        if (targetBrandEn.Length >= 4 &&
            candidateHeadWord.StartsWith(targetBrandEn, StringComparison.OrdinalIgnoreCase) &&
            candidateHeadWord.Length <= targetBrandEn.Length + 2)
        {
            return true;
        }

        // Allow if the candidate's leading word is explicitly part of the target query
        if (ContainsBrandTokenEn(targetQueryEn, candidateHeadWord))
        {
            return true;
        }

        return false;
    }

    private static bool ContainsPrimaryBrandTokenEn(string text, string token)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        // Match primary commercial brand as a whole word (or word prefix for 4+ char brand stems)
        var pattern = token.Length >= 4
            ? $@"(?<![A-Za-z0-9]){Regex.Escape(token)}(?:[A-Za-z]{{0,2}})?(?![A-Za-z0-9])"
            : $@"(?<![A-Za-z0-9]){Regex.Escape(token)}(?![A-Za-z0-9])";

        return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ContainsPrimaryArabicBrandToken(string normalizedText, string primaryArToken)
    {
        if (string.IsNullOrWhiteSpace(normalizedText) || string.IsNullOrWhiteSpace(primaryArToken))
        {
            return false;
        }

        var pattern = $@"(?<![\u0600-\u06FF]){Regex.Escape(primaryArToken)}";
        return Regex.IsMatch(normalizedText, pattern, RegexOptions.CultureInvariant);
    }

    private static bool ContainsBrandTokenEn(string text, string token)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var pattern = $@"(?<![A-Za-z0-9]){Regex.Escape(token)}(?![A-Za-z0-9])";
        return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private readonly record struct NormalizedStrength(decimal Value, string UnitFamily);

    private static List<NormalizedStrength> ExtractStrengths(string? text)
    {
        var results = new List<NormalizedStrength>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return results;
        }

        foreach (Match match in StrengthTokenRegex().Matches(text))
        {
            if (!decimal.TryParse(
                    match.Groups[1].Value,
                    System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var rawValue) || rawValue <= 0)
            {
                continue;
            }

            var unit = match.Groups[2].Success
                ? match.Groups[2].Value.ToUpperInvariant()
                : match.Groups[3].Value;

            var normalized = unit switch
            {
                "G" or "GM" or "جم" => new NormalizedStrength(rawValue * 1000m, "MG"),
                "MG" or "مجم" or "ملجم" => new NormalizedStrength(rawValue, "MG"),
                "MCG" or "UG" or "ميكروجرام" => new NormalizedStrength(rawValue, "MCG"),
                "IU" => new NormalizedStrength(rawValue, "IU"),
                "%" => new NormalizedStrength(rawValue, "%"),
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
        IReadOnlyList<NormalizedStrength> targetStrengths,
        IReadOnlyList<NormalizedStrength> candidateStrengths)
    {
        static bool ValuesClose(decimal a, decimal b)
        {
            var max = Math.Max(a, b);
            return max > 0 && Math.Abs(a - b) / max <= 0.02m;
        }

        // Direct match on any strength value in the same unit family
        foreach (var target in targetStrengths)
        {
            if (candidateStrengths.Any(c => c.UnitFamily == target.UnitFamily && ValuesClose(target.Value, c.Value)))
            {
                return true;
            }
        }

        // Combination-drug sum match (e.g., 625 mg == 500 + 125 mg, or 1 g == 875 + 125 mg)
        foreach (var unitFamily in targetStrengths.Select(s => s.UnitFamily).Distinct())
        {
            var targetGroup = targetStrengths.Where(s => s.UnitFamily == unitFamily).ToList();
            var candidateGroup = candidateStrengths.Where(s => s.UnitFamily == unitFamily).ToList();
            if (candidateGroup.Count == 0)
            {
                continue;
            }

            if (targetGroup.Count == 1 && candidateGroup.Count >= 2 &&
                ValuesClose(targetGroup[0].Value, candidateGroup.Sum(c => c.Value)))
            {
                return true;
            }

            if (candidateGroup.Count == 1 && targetGroup.Count >= 2 &&
                ValuesClose(candidateGroup[0].Value, targetGroup.Sum(t => t.Value)))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> BuildConcentrationVariants(string? concentration)
    {
        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(concentration))
        {
            return new List<string>();
        }

        var compact = CompactForConcentration(concentration);
        if (!string.IsNullOrEmpty(compact))
        {
            variants.Add(compact);
        }

        var match = SimpleConcentrationRegex().Match(concentration.Trim());
        if (match.Success)
        {
            var numberStr = match.Groups[1].Value;
            var unit = match.Groups[2].Value.ToUpperInvariant();

            if (unit is "GM" or "G")
            {
                variants.Add($"{numberStr}GM");
                variants.Add($"{numberStr}G");
                variants.Add($"{numberStr}جم");
                if (decimal.TryParse(numberStr, System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out var grams))
                {
                    var mg = (grams * 1000m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    variants.Add($"{mg}MG");
                    variants.Add($"{mg}مجم");
                }
            }
            else if (unit == "MG")
            {
                variants.Add($"{numberStr}MG");
                variants.Add($"{numberStr}مجم");
                if (decimal.TryParse(numberStr, System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out var mg) && mg >= 1000m)
                {
                    var grams = (mg / 1000m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    variants.Add($"{grams}GM");
                    variants.Add($"{grams}G");
                    variants.Add($"{grams}جم");
                }
            }
        }

        return variants.ToList();
    }

    private static string CompactForConcentration(string input)
    {
        return WhitespaceRegex().Replace(input, string.Empty)
            .Replace("أ", "ا")
            .Replace("إ", "ا")
            .Replace("آ", "ا");
    }

    private static List<string> ExtractExtraQueryWords(string cleanedQueryEn, string brandTokenEn)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(cleanedQueryEn))
        {
            return result;
        }

        var unitTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MG", "GM", "G", "MCG", "UG", "ML", "L", "IU", "MEQ", "MMOL", "UNIT", "UNITS"
        };

        var parts = cleanedQueryEn.Split([' ', '-', '/', '+', ','], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var word = part.Trim('.');
            if (word.Length >= 3 &&
                word.Any(char.IsLetter) &&
                !word.Equals(brandTokenEn, StringComparison.OrdinalIgnoreCase) &&
                !unitTokens.Contains(word))
            {
                result.Add(word);
            }
        }

        return result;
    }

    public static string NormalizeArabic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var stripped = ArabicDiacriticsRegex().Replace(text, string.Empty);
        var normalized = stripped
            .Replace('أ', 'ا')
            .Replace('إ', 'ا')
            .Replace('آ', 'ا')
            .Replace('ة', 'ه')
            .Replace('ى', 'ي');

        return WhitespaceRegex().Replace(normalized, " ").Trim();
    }

    private static string ExtractPrimaryArabicToken(string normalizedArabic)
    {
        if (string.IsNullOrWhiteSpace(normalizedArabic))
        {
            return string.Empty;
        }

        var parts = normalizedArabic.Split([' ', '-', '/', '+', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part.Length >= 3 && part.Any(c => c >= '\u0600' && c <= '\u06FF'))
            {
                return part;
            }
        }

        return string.Empty;
    }

    public static string? NormalizeImageUrl(string? rawUrl, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("placeholder", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("no-image", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("no_image", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = $"https:{trimmed}";
        }
        else if (!Uri.TryCreate(trimmed, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(baseUrl))
        {
            if (Uri.TryCreate(new Uri(baseUrl), trimmed, out var resolved))
            {
                trimmed = resolved.ToString();
            }
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            var builder = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 };
            trimmed = builder.Uri.ToString();
        }
        else if (uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return trimmed.Length <= 500 ? trimmed : null;
    }
}
