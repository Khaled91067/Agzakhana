using System.Text;
using System.Text.RegularExpressions;

namespace Agzakhana.Application.Helpers;

public static partial class ArabicTextNormalizer
{
    [GeneratedRegex(@"[\u064B-\u065F\u0670\u0640]", RegexOptions.CultureInvariant)]
    private static partial Regex ArabicDiacriticsAndTatweelRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    /// <summary>
    /// Strips Arabic diacritics/tatweel, normalizes Alef (أ/إ/آ/ٱ -> ا), Ta-Marbuta (ة -> ه),
    /// and Alif Maqsura (ى -> ي), and collapses whitespace.
    /// </summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var stripped = ArabicDiacriticsAndTatweelRegex().Replace(input, string.Empty);
        var sb = new StringBuilder(stripped.Length);
        foreach (var ch in stripped)
        {
            sb.Append(ch switch
            {
                '\u0623' or '\u0625' or '\u0622' or '\u0671' => '\u0627', // أ إ آ ٱ -> ا
                '\u0629' => '\u0647',                                     // ة -> ه
                '\u0649' => '\u064A',                                     // ى -> ي
                _ => ch
            });
        }

        return WhitespaceRegex().Replace(sb.ToString().Trim(), " ");
    }

    /// <summary>
    /// Normalizes Arabic/Latin names into lowercased alphanumeric tokens separated by single spaces
    /// (suitable for pharmacy brand/chain matching).
    /// </summary>
    public static string NormalizeAlphanumericLower(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        var lastWasSpace = true;

        foreach (var ch in input)
        {
            if ((ch >= '\u064B' && ch <= '\u065F') || ch == '\u0670' || ch == '\u0640')
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                var mapped = ch switch
                {
                    'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                    'ؤ' => 'و',
                    'ئ' or 'ى' => 'ي',
                    'ة' => 'ه',
                    _ => char.ToLowerInvariant(ch)
                };
                sb.Append(mapped);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }
}
