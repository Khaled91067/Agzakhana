using System.Globalization;
using System.Text.RegularExpressions;

namespace Agzakhana.Application.Helpers;

public readonly record struct NormalizedStrength(decimal Value, string UnitFamily);

public static partial class DrugStrengthMatcher
{
    [GeneratedRegex(
        @"(?<![A-Za-z0-9.])(\d+(?:\.\d+)?)\s*(?:(MG|GM|G|MCG|UG|IU|%)(?![A-Za-z0-9])|(مجم|ملجم|جم|ميكروجرام))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrengthTokenRegex();

    public static List<NormalizedStrength> ExtractStrengths(string? text)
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
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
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

    public static bool StrengthsMatch(
        IReadOnlyList<NormalizedStrength> targetStrengths,
        IReadOnlyList<NormalizedStrength> candidateStrengths)
    {
        static bool ValuesClose(decimal a, decimal b)
        {
            var max = Math.Max(a, b);
            return max > 0 && Math.Abs(a - b) / max <= 0.02m;
        }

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
}
