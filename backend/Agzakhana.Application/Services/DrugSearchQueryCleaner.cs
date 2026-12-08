using System.Text.RegularExpressions;

namespace Agzakhana.Application.Services;

public static partial class DrugSearchQueryCleaner
{
    // Strips parenthetical aliases such as "(ONE TWO THREE)"
    [GeneratedRegex(@"\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex ParentheticalRegex();

    // Strips pack count + optional release/coating modifier + dosage form and anything trailing
    // e.g. "14 F.C. TABS.", "30 TABS.", "20 F.C.TABS.", "10 CAPS", "6 AMPOULES", "12 SACHETS"
    [GeneratedRegex(
        @"\b\d+\s*(?:(?:F\.?\s*C\.?|S\.?\s*R\.?|E\.?\s*R\.?|M\.?\s*R\.?|X\.?\s*R\.?|C\.?\s*R\.?|D\.?\s*R\.?|CHEWABLE|EFF\.?|HARD|SOFT|GELATIN|COATED|FILM\s*COATED|ENTERIC|ORAL|VAGINAL|RECTAL)\s*)*(?:TABS?\.?|TABLETS?|CAPS?\.?|CAPSULES?|AMP\.?|AMPOULES?|VIALS?|SACHETS?|SUPP\.?|SUPPOSITORIES?|BOTTLES?|TUBES?|SYRINGES?|PENS?|STRIPS?|BLISTERS?|PATCHES?|LOZENGES?|OVULES?|DROPS?|PACKS?)\b.*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackAndFormSuffixRegex();

    // Strips standalone bottle volumes (e.g., "120 ML", "60ML") when not part of a concentration ratio ("/5 ML")
    [GeneratedRegex(@"(?<!/\s*\d*\s*)\b\d+(?:\.\d+)?\s*ML\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BottleVolumeRegex();

    // Strips standalone dosage form keywords and coating abbreviations
    [GeneratedRegex(
        @"\b(?:F\.?\s*C\.?\s*T\.?|F\.?\s*C\.?|S\.?\s*R\.?|E\.?\s*R\.?|M\.?\s*R\.?|TABS?\.?|TABLETS?|CAPS?\.?|CAPSULES?|AMP\.?|AMPOULES?|VIALS?|SYRUP|SYR\.?|SUSP\.?|SUSPENSION|CREAM|OINT\.?|OINTMENT|GEL|LOTION|SPRAY|DROPS?|SOLUTION|SOLN\.?|POWDER|SACHETS?|SUPP\.?|SUPPOSITORIES?|INJ\.?|INJECTION|INFUSION|LOZENGES?|SHAMPOO|WASH|FOAM)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DosageFormTokensRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    public static string Clean(string? commercialNameEn)
    {
        if (string.IsNullOrWhiteSpace(commercialNameEn))
        {
            return string.Empty;
        }

        var original = WhitespaceRegex().Replace(commercialNameEn.Trim(), " ");
        var cleaned = ParentheticalRegex().Replace(original, " ");
        cleaned = PackAndFormSuffixRegex().Replace(cleaned, " ");
        cleaned = BottleVolumeRegex().Replace(cleaned, " ");
        cleaned = DosageFormTokensRegex().Replace(cleaned, " ");
        cleaned = WhitespaceRegex().Replace(cleaned, " ").Trim(' ', '.', ',', '-', '/', ';', ':');

        return string.IsNullOrWhiteSpace(cleaned) ? original : cleaned;
    }

    public static string ExtractBrandToken(string? cleanedQueryEn)
    {
        if (string.IsNullOrWhiteSpace(cleanedQueryEn))
        {
            return string.Empty;
        }

        var tokens = cleanedQueryEn.Split([' ', '-', '/', '+', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var trimmed = token.Trim('.');
            if (trimmed.Length >= 2 && trimmed.Any(char.IsLetter))
            {
                return trimmed;
            }
        }

        return cleanedQueryEn.Trim();
    }
}
