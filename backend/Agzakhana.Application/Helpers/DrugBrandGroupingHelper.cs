using System.Text.RegularExpressions;

namespace Agzakhana.Application.Helpers;

public static partial class DrugBrandGroupingHelper
{
    public sealed record BrandExtractionResult(
        string BaseBrandName,
        string? BaseBrandNameAr,
        string Slug,
        string DosageLabel);

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z])(\d+(?:\.\d+)?\s*(?:MG|GM|G|MCG|UG|IU|MEQ|MMOL|%|ML|L)(?:\s*/\s*\d*(?:\.\d+)?\s*(?:ML|G|GM|L|MG))?)(?![A-Za-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrengthTokenRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z])(\d+)\s*(?:F\.?\s*C\.?\s*|S\.?\s*C\.?\s*|E\.?\s*C\.?\s*|SUGAR\s*C\.?\s*|FILM\s*COATED\s*|CHEWABLE\s*|EFFERVESCENT\s*|SR\s*|XR\s*|CR\s*|MR\s*)?(TABS?|TABLETS?|CAPS?|CAPSULES?|VIALS?|AMPS?|AMPOULES?|SACHETS?|SUPP(?:OSITORIES)?|BOTTLES?|STRIPS?|BLISTERS?|SYRINGES?|PENS?|TUBES?|DROPS?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackAndFormRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z])(\d+(?:\.\d+)?)\s*(ML|GM|G)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VolumeOrWeightPackRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z])(?:F\.?\s*C\.?\s*TABS?\.?|S\.?\s*C\.?\s*TABS?\.?|SUGAR\s*C\.?\s*TABS?\.?|E\.?\s*C\.?\s*TABS?\.?|TABS?\.?|TABLETS?|CAPS?\.?|CAPSULES?|SYRUP|SYR\.?|SUSP\.?|SUSPENSION|VIALS?\.?|AMPS?\.?|AMPOULES?|CREAM|GEL|OINT\.?|OINTMENT|DROPS?\.?|SACHETS?\.?|SUPP\.?|SUPPOSITORIES|SPRAY|INHALER|SOLUTION|SOLN\.?|LOTION|SHAMPOO|POWDER|EFFERVESCENT|EMULSION|INJECTION|INJ\.?|EYE\s+DROPS|EAR\s+DROPS|NASAL\s+SPRAY)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FormKeywordRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])\d{2,4}(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneStrengthNumberRegex();

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonSlugCharsRegex();

    [GeneratedRegex(
        @"(\d+.*|(?:^|\s)(?:مجم|جم|مل|قرص|اقراص|أقراص|كبسول|كبسولة|كبسولات|شراب|معلق|امبول|أمبول|امبولات|فيال|كريم|جل|مرهم|قطرة|قطره|نقط|اكياس|أكياس|كيس|لبوس|اقماع|أقماع|بخاخ|بخاخة|محلول|لوشن|شامبو|بودرة|فوار).*)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ArabicDosageTailRegex();

    public static BrandExtractionResult ExtractBrandAndDosage(
        string rawName,
        string? rawNameAr,
        string? concentration,
        string? route)
    {
        var normalizedRaw = MultiSpaceRegex().Replace((rawName ?? string.Empty).Trim(), " ");
        var upperRaw = normalizedRaw.ToUpperInvariant();

        var baseBrand = ExtractBaseBrandName(upperRaw);
        var baseBrandAr = ExtractBaseBrandNameAr(rawNameAr);
        var slug = BuildSlug(baseBrand);
        var dosageLabel = BuildDosageLabel(upperRaw, concentration, route);

        return new BrandExtractionResult(
            BaseBrandName: Truncate(baseBrand, 200),
            BaseBrandNameAr: string.IsNullOrWhiteSpace(baseBrandAr) ? null : Truncate(baseBrandAr, 200),
            Slug: Truncate(slug, 220),
            DosageLabel: Truncate(dosageLabel, 150));
    }

    private static string ExtractBaseBrandName(string upperRaw)
    {
        if (string.IsNullOrWhiteSpace(upperRaw))
        {
            return "UNKNOWN";
        }

        var cutIndex = upperRaw.Length;

        void ConsiderMatch(Match match)
        {
            if (match.Success && match.Index > 0 && match.Index < cutIndex)
            {
                cutIndex = match.Index;
            }
        }

        ConsiderMatch(StrengthTokenRegex().Match(upperRaw));
        ConsiderMatch(PackAndFormRegex().Match(upperRaw));
        ConsiderMatch(FormKeywordRegex().Match(upperRaw));

        var standaloneNum = StandaloneStrengthNumberRegex().Match(upperRaw);
        if (standaloneNum.Success && standaloneNum.Index > 0 && standaloneNum.Index < cutIndex)
        {
            cutIndex = standaloneNum.Index;
        }

        var candidate = upperRaw[..cutIndex].Trim(' ', '-', '/', '+', '.', ',', '(', ')', '[', ']');
        candidate = MultiSpaceRegex().Replace(candidate, " ").Trim();

        // Fallback if stripping removed everything (e.g., brand starts with a number like "1-2-3")
        if (candidate.Length < 2)
        {
            var formMatch = FormKeywordRegex().Match(upperRaw);
            if (formMatch.Success && formMatch.Index > 0)
            {
                candidate = upperRaw[..formMatch.Index].Trim(' ', '-', '/', '+', '.', ',');
            }
            else
            {
                candidate = upperRaw;
            }
        }

        return string.IsNullOrWhiteSpace(candidate) ? upperRaw : candidate;
    }

    private static string? ExtractBaseBrandNameAr(string? rawNameAr)
    {
        if (string.IsNullOrWhiteSpace(rawNameAr))
        {
            return null;
        }

        var cleaned = MultiSpaceRegex().Replace(rawNameAr.Trim(), " ");
        var stripped = ArabicDosageTailRegex().Replace(cleaned, string.Empty)
            .Trim(' ', '-', '/', '+', '.', ',', '(', ')');

        return string.IsNullOrWhiteSpace(stripped) ? cleaned : stripped;
    }

    private static string BuildDosageLabel(string upperRaw, string? concentration, string? route)
    {
        var parts = new List<string>();

        // 1. Strength / concentration
        var strengthMatches = StrengthTokenRegex().Matches(upperRaw);
        string? primaryStrength = null;
        string? volumePart = null;

        foreach (Match m in strengthMatches)
        {
            var token = MultiSpaceRegex().Replace(m.Groups[1].Value.Trim(), " ");
            token = token.Replace(" / ", "/");

            if (primaryStrength is null &&
                !token.EndsWith(" ML", StringComparison.OrdinalIgnoreCase) &&
                !token.EndsWith(" L", StringComparison.OrdinalIgnoreCase))
            {
                primaryStrength = token;
            }
            else if (volumePart is null &&
                     (token.EndsWith(" ML", StringComparison.OrdinalIgnoreCase) ||
                      token.EndsWith(" L", StringComparison.OrdinalIgnoreCase)))
            {
                volumePart = token;
            }
        }

        if (string.IsNullOrWhiteSpace(primaryStrength) && !string.IsNullOrWhiteSpace(concentration))
        {
            primaryStrength = MultiSpaceRegex().Replace(concentration.Trim().ToUpperInvariant(), " ");
        }

        if (!string.IsNullOrWhiteSpace(primaryStrength))
        {
            parts.Add(primaryStrength);
        }

        // 2. Pack count + normalized form
        var packMatch = PackAndFormRegex().Match(upperRaw);
        if (packMatch.Success)
        {
            var count = packMatch.Groups[1].Value;
            var form = NormalizeFormLabel(packMatch.Groups[2].Value);
            parts.Add($"{count} {form}");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(volumePart) &&
                (primaryStrength is null || !primaryStrength.Contains(volumePart, StringComparison.OrdinalIgnoreCase)))
            {
                parts.Add(volumePart);
            }

            var formMatch = FormKeywordRegex().Match(upperRaw);
            if (formMatch.Success)
            {
                var form = NormalizeFormLabel(formMatch.Value);
                if (!parts.Any(p => p.Contains(form, StringComparison.OrdinalIgnoreCase)))
                {
                    parts.Add(form);
                }
            }
            else if (parts.Count == 0)
            {
                var volMatch = VolumeOrWeightPackRegex().Match(upperRaw);
                if (volMatch.Success)
                {
                    parts.Add($"{volMatch.Groups[1].Value} {volMatch.Groups[2].Value.ToUpperInvariant()}");
                }
            }
        }

        if (parts.Count > 0)
        {
            return string.Join(" • ", parts);
        }

        if (!string.IsNullOrWhiteSpace(concentration))
        {
            return concentration.Trim();
        }

        if (!string.IsNullOrWhiteSpace(route))
        {
            return route.Trim();
        }

        return "Standard";
    }

    private static string NormalizeFormLabel(string rawForm)
    {
        var upper = rawForm.Trim().TrimEnd('.').ToUpperInvariant();
        if (upper.Contains("TAB")) return "Tabs";
        if (upper.Contains("CAP")) return "Caps";
        if (upper.Contains("SYR")) return "Syrup";
        if (upper.Contains("SUSP")) return "Susp";
        if (upper.Contains("VIAL")) return "Vials";
        if (upper.Contains("AMP")) return "Amps";
        if (upper.Contains("SACHET")) return "Sachets";
        if (upper.Contains("SUPP")) return "Supp";
        if (upper.Contains("CREAM")) return "Cream";
        if (upper.Contains("OINT")) return "Oint";
        if (upper.Contains("GEL")) return "Gel";
        if (upper.Contains("DROP")) return "Drops";
        if (upper.Contains("SPRAY")) return "Spray";
        if (upper.Contains("INHALER")) return "Inhaler";
        if (upper.Contains("SOL")) return "Solution";
        if (upper.Contains("LOTION")) return "Lotion";
        if (upper.Contains("SHAMPOO")) return "Shampoo";
        if (upper.Contains("POWDER")) return "Powder";
        if (upper.Contains("INJ")) return "Inj";
        if (upper.Contains("BOTTLE")) return "Bottle";
        if (upper.Contains("TUBE")) return "Tube";
        if (upper.Contains("PEN")) return "Pen";
        if (upper.Contains("SYRINGE")) return "Syringe";

        return char.ToUpperInvariant(upper[0]) + upper[1..].ToLowerInvariant();
    }

    public static string BuildSlug(string baseBrandName)
    {
        var lower = (baseBrandName ?? string.Empty).Trim().ToLowerInvariant();
        var slug = NonSlugCharsRegex().Replace(lower, "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "brand" : slug;
    }

    public static string ResolveStockStatus(bool hasCachedRows, bool anyInStock)
    {
        if (!hasCachedRows)
        {
            return "unknown";
        }

        return anyInStock ? "in_stock" : "out_of_stock";
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
