using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;

namespace Agzakhana.Application.Clinical;

public sealed record CandidateSearchHit(
    DrugSearchItemDto Drug,
    int QueryPriority,
    int SearchRank);

public static class PrescriptionCandidateRanker
{
    /// <summary>
    /// Queries the catalog across primary extracted name, concentration, first-word fallback,
    /// and OCR alternative guesses, then returns the top ranked matches.
    /// </summary>
    public static async Task<List<DrugSearchItemDto>> FindCatalogMatchesAsync(
        string extractedName,
        string? concentration,
        string? dosageForm,
        string confidence,
        IReadOnlyList<string> alternativeGuesses,
        IDrugService drugService,
        CancellationToken ct = default)
    {
        var allHits = new List<CandidateSearchHit>();
        var primaryResults = new List<DrugSearchItemDto>();

        var name = extractedName.Trim();
        var conc = concentration?.Trim();

        if (!string.IsNullOrWhiteSpace(conc) && name.Length >= 2)
        {
            var withConc = await drugService.SearchAsync($"{name} {conc}", page: 1, pageSize: 6, hydrateImages: false, ct: ct);
            for (var i = 0; i < withConc.Items.Count; i++)
            {
                primaryResults.Add(withConc.Items[i]);
                allHits.Add(new CandidateSearchHit(withConc.Items[i], QueryPriority: 0, SearchRank: i));
            }
        }

        if (name.Length >= 2 && primaryResults.Count < 3)
        {
            var byName = await drugService.SearchAsync(name, page: 1, pageSize: 6, hydrateImages: false, ct: ct);
            for (var i = 0; i < byName.Items.Count; i++)
            {
                primaryResults.Add(byName.Items[i]);
                allHits.Add(new CandidateSearchHit(byName.Items[i], QueryPriority: 0, SearchRank: i));
            }
        }

        if (primaryResults.Count == 0)
        {
            var firstWord = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(firstWord) &&
                firstWord.Length >= 3 &&
                !string.Equals(firstWord, name, StringComparison.OrdinalIgnoreCase))
            {
                var byFirstWord = await drugService.SearchAsync(firstWord, page: 1, pageSize: 6, hydrateImages: false, ct: ct);
                for (var i = 0; i < byFirstWord.Items.Count; i++)
                {
                    primaryResults.Add(byFirstWord.Items[i]);
                    allHits.Add(new CandidateSearchHit(byFirstWord.Items[i], QueryPriority: 0, SearchRank: i));
                }
            }
        }

        var hasStrongPrimary = confidence.Equals("high", StringComparison.OrdinalIgnoreCase) &&
            HasStrongMatch(primaryResults, name, conc, dosageForm);

        if (!hasStrongPrimary && alternativeGuesses.Count > 0)
        {
            var queried = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            var guessIndex = 0;
            foreach (var rawGuess in alternativeGuesses.Take(3))
            {
                var guess = rawGuess?.Trim();
                if (string.IsNullOrWhiteSpace(guess) || guess.Length < 2 || !queried.Add(guess))
                {
                    continue;
                }

                guessIndex++;
                var guessQuery = string.IsNullOrWhiteSpace(conc) ? guess : $"{guess} {conc}";
                var guessResults = await drugService.SearchAsync(guessQuery, page: 1, pageSize: 4, hydrateImages: false, ct: ct);
                if (guessResults.Items.Count == 0 && !string.IsNullOrWhiteSpace(conc))
                {
                    guessResults = await drugService.SearchAsync(guess, page: 1, pageSize: 4, hydrateImages: false, ct: ct);
                }

                for (var i = 0; i < guessResults.Items.Count; i++)
                {
                    allHits.Add(new CandidateSearchHit(guessResults.Items[i], QueryPriority: guessIndex, SearchRank: i));
                }
            }
        }

        if (allHits.Count == 0)
        {
            return new List<DrugSearchItemDto>();
        }

        return RankCandidates(allHits, extractedName, concentration, dosageForm, maxResults: 3);
    }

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
        var targetStrengths = DrugStrengthMatcher.ExtractStrengths(concentration);
        var targetForm = NormalizeDosageForm(dosageForm);
        var primaryBrand = ExtractFirstWord(extractedName);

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

        var targetStrengths = DrugStrengthMatcher.ExtractStrengths(concentration);
        if (targetStrengths.Count > 0)
        {
            var candidateStrengths = DrugStrengthMatcher.ExtractStrengths($"{top.Concentration} {top.CommercialNameEn}");
            if (candidateStrengths.Count > 0 && !DrugStrengthMatcher.StrengthsMatch(targetStrengths, candidateStrengths))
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
            0 => 35,
            1 => 20,
            2 => 15,
            _ => 10
        };

        score += Math.Max(0, 12 - hit.SearchRank * 2);

        if (!string.IsNullOrWhiteSpace(primaryBrand) &&
            hit.Drug.CommercialNameEn.StartsWith(primaryBrand, StringComparison.OrdinalIgnoreCase))
        {
            score += 15;
        }

        if (targetStrengths.Count > 0)
        {
            var candidateStrengths = DrugStrengthMatcher.ExtractStrengths($"{hit.Drug.Concentration} {hit.Drug.CommercialNameEn}");
            if (candidateStrengths.Count > 0)
            {
                score += DrugStrengthMatcher.StrengthsMatch(targetStrengths, candidateStrengths) ? 60 : -25;
            }
        }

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
}
