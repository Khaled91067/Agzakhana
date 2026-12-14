using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Helpers;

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
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(GM|G|MG|MCG|UG|IU|ML|%)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SimpleConcentrationRegex();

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

    private sealed record MatchCriteria(
        string BrandEn,
        string CleanedQueryEn,
        string NormalizedArFull,
        string PrimaryArToken,
        List<string> ConcentrationVariants,
        List<NormalizedStrength> TargetStrengths,
        List<string> ExtraQueryWords,
        int? TargetPackCount);

    public static ScrapedProductCandidate? SelectBestMatch(
        IEnumerable<ScrapedProductCandidate> candidates,
        DrugSearchContext context)
    {
        var brandEn = context.BrandTokenEn.Trim();
        var normalizedArFull = NormalizeArabic(context.CommercialNameAr);
        var targetStrengths = DrugStrengthMatcher.ExtractStrengths(context.Concentration);
        if (targetStrengths.Count == 0)
        {
            targetStrengths = DrugStrengthMatcher.ExtractStrengths(context.RawCommercialNameEn ?? context.CleanedQueryEn);
        }

        var criteria = new MatchCriteria(
            BrandEn: brandEn,
            CleanedQueryEn: context.CleanedQueryEn,
            NormalizedArFull: normalizedArFull,
            PrimaryArToken: ExtractPrimaryArabicToken(normalizedArFull),
            ConcentrationVariants: BuildConcentrationVariants(context.Concentration),
            TargetStrengths: targetStrengths,
            ExtraQueryWords: ExtractExtraQueryWords(context.CleanedQueryEn, brandEn),
            TargetPackCount: ExtractPackCount(context.RawCommercialNameEn ?? context.CleanedQueryEn));

        ScrapedProductCandidate? bestCandidate = null;
        var bestScore = int.MinValue;

        foreach (var candidate in candidates)
        {
            var score = ScoreCandidate(candidate, criteria);
            if (score.HasValue && score.Value > bestScore)
            {
                bestScore = score.Value;
                bestCandidate = candidate;
            }
        }

        return bestCandidate;
    }

    private static int? ScoreCandidate(ScrapedProductCandidate candidate, MatchCriteria criteria)
    {
        var titleEn = candidate.TitleEn?.Trim() ?? string.Empty;
        var titleAr = candidate.TitleAr?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(titleEn) && string.IsNullOrWhiteSpace(titleAr))
        {
            return null;
        }

        var matchesBrandEn = !string.IsNullOrWhiteSpace(criteria.BrandEn) &&
            ContainsPrimaryBrandTokenEn(titleEn, criteria.BrandEn);

        var normalizedCandidateAr = NormalizeArabic($"{titleAr} {titleEn}");
        var matchesBrandAr =
            (!string.IsNullOrWhiteSpace(criteria.NormalizedArFull) &&
             criteria.NormalizedArFull.Length >= 3 &&
             normalizedCandidateAr.Contains(criteria.NormalizedArFull, StringComparison.Ordinal)) ||
            (!string.IsNullOrWhiteSpace(criteria.PrimaryArToken) &&
             ContainsPrimaryArabicBrandToken(normalizedCandidateAr, criteria.PrimaryArToken));

        if (!matchesBrandEn && !matchesBrandAr)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(titleEn) && !string.IsNullOrWhiteSpace(criteria.BrandEn))
        {
            var candidateHeadWord = ExtractLeadingEnglishWord(titleEn);
            if (!string.IsNullOrWhiteSpace(candidateHeadWord) &&
                !IsCompatibleBrandHead(candidateHeadWord, criteria.BrandEn, criteria.CleanedQueryEn))
            {
                return null;
            }
        }

        var candidateStrengths = DrugStrengthMatcher.ExtractStrengths($"{titleEn} {titleAr}");
        var hasStrengthMatch = false;
        if (criteria.TargetStrengths.Count > 0 && candidateStrengths.Count > 0)
        {
            hasStrengthMatch = DrugStrengthMatcher.StrengthsMatch(criteria.TargetStrengths, candidateStrengths);
            if (!hasStrengthMatch)
            {
                return null;
            }
        }

        var candidatePackCount = ExtractPackCount($"{titleEn} {titleAr}");
        var packScoreAdjustment = 0;
        if (criteria.TargetPackCount.HasValue && candidatePackCount.HasValue)
        {
            if (criteria.TargetPackCount.Value == candidatePackCount.Value)
            {
                packScoreAdjustment = 80;
            }
            else
            {
                var ratio = Math.Max(criteria.TargetPackCount.Value, candidatePackCount.Value) /
                            (double)Math.Min(criteria.TargetPackCount.Value, candidatePackCount.Value);
                if (ratio > 1.5)
                {
                    return null;
                }

                packScoreAdjustment = -25;
            }
        }

        var score = packScoreAdjustment;
        if (matchesBrandEn)
        {
            score += 50;
            if (titleEn.StartsWith(criteria.BrandEn, StringComparison.OrdinalIgnoreCase))
            {
                score += 30;
            }
        }
        if (matchesBrandAr)
        {
            score += 40;
            if (!string.IsNullOrWhiteSpace(criteria.PrimaryArToken) &&
                NormalizeArabic(titleAr).StartsWith(criteria.PrimaryArToken, StringComparison.Ordinal))
            {
                score += 20;
            }
        }

        if (hasStrengthMatch)
        {
            score += 100;
        }
        else if (criteria.ConcentrationVariants.Count > 0)
        {
            var combinedCompact = CompactForConcentration($"{titleEn} {titleAr}");
            if (criteria.ConcentrationVariants.Any(v => combinedCompact.Contains(v, StringComparison.OrdinalIgnoreCase)))
            {
                score += 100;
            }
        }

        foreach (var word in criteria.ExtraQueryWords)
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

        return score;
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

    public static string NormalizeArabic(string? text) =>
        ArabicTextNormalizer.Normalize(text);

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
