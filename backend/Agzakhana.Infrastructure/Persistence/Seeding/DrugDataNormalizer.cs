using System.Text.RegularExpressions;

namespace Agzakhana.Infrastructure.Persistence.Seeding;

public static partial class DrugDataNormalizer
{
    [GeneratedRegex(
        @"(?<![A-Z0-9.])(\d+(?:\.\d+)?)\s*(MG|MCG|UG|GM|G|I\.?U\.?|%|MEQ|MMOL|UNITS?)(?:\s*/\s*(\d+(?:\.\d+)?)?\s*(ML|L|MG|GM|G|DOSE|PUFF|ACTUATION|DROP))?(?![A-Z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConcentrationRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    public static string? ExtractConcentration(string? commercialNameEn)
    {
        if (string.IsNullOrWhiteSpace(commercialNameEn))
        {
            return null;
        }

        var matches = ConcentrationRegex().Matches(commercialNameEn);
        if (matches.Count == 0)
        {
            return null;
        }

        var distinctConcentrations = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in matches)
        {
            var number = match.Groups[1].Value;
            var unit = NormalizeUnit(match.Groups[2].Value);

            string formatted;
            if (match.Groups[4].Success)
            {
                var denomNumber = match.Groups[3].Value;
                var denomUnit = NormalizeUnit(match.Groups[4].Value);
                formatted = string.IsNullOrEmpty(denomNumber)
                    ? $"{number} {unit}/{denomUnit}"
                    : $"{number} {unit}/{denomNumber} {denomUnit}";
            }
            else
            {
                formatted = $"{number} {unit}";
            }

            if (seen.Add(formatted))
            {
                distinctConcentrations.Add(formatted);
            }
        }

        return distinctConcentrations.Count > 0
            ? string.Join(" + ", distinctConcentrations)
            : null;
    }

    public static (IReadOnlyList<string> Ingredients, string? NormalizedIngredientsKey) ParseIngredients(
        string? scientificName)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            return (Array.Empty<string>(), null);
        }

        var parts = scientificName.Split('+', StringSplitOptions.RemoveEmptyEntries);
        var uniqueIngredients = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawPart in parts)
        {
            var normalized = WhitespaceRegex().Replace(rawPart.Trim(), " ").ToUpperInvariant();
            if (!string.IsNullOrEmpty(normalized))
            {
                uniqueIngredients.Add(normalized);
            }
        }

        if (uniqueIngredients.Count == 0)
        {
            return (Array.Empty<string>(), null);
        }

        var sorted = uniqueIngredients.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var key = string.Join("+", sorted);

        return (sorted, key);
    }

    private static string NormalizeUnit(string rawUnit)
    {
        var upper = rawUnit.Trim().ToUpperInvariant();
        return upper switch
        {
            "I.U." or "I.U" or "IU." => "IU",
            _ => upper
        };
    }
}
