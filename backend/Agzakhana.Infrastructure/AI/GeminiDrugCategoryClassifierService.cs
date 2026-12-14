using System.Text.Json;
using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.Interfaces;
using Agzakhana.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

public sealed class GeminiDrugCategoryClassifierService : IDrugCategoryClassifierService
{
    private const int BatchSize = 120;
    private const int ClassifierMaxOutputTokens = 2048;
    private static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan Retry429Delay = TimeSpan.FromSeconds(3);

    private readonly AppDbContext _dbContext;
    private readonly GeminiApiClient _geminiClient;
    private readonly ILogger<GeminiDrugCategoryClassifierService> _logger;

    public GeminiDrugCategoryClassifierService(
        AppDbContext dbContext,
        GeminiApiClient geminiClient,
        ILogger<GeminiDrugCategoryClassifierService> logger)
    {
        _dbContext = dbContext;
        _geminiClient = geminiClient;
        _logger = logger;
    }

    public async Task<CategoryClassificationResultDto> ClassifyUnclassifiedDrugsAsync(
        bool forceReclassify = false,
        int? maxBatches = null,
        CancellationToken ct = default)
    {
        var categories = await _dbContext.Categories
            .AsNoTracking()
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync(ct);

        var slugToId = categories.ToDictionary(c => c.Slug, c => c.Id, StringComparer.OrdinalIgnoreCase);
        if (!slugToId.TryGetValue("other", out var otherCategoryId))
        {
            throw new InvalidOperationException("Required fallback category 'other' is missing from the Categories table.");
        }

        var drugsUpdated = 0;

        if (forceReclassify)
        {
            await _dbContext.Drugs
                .Where(d => d.CategoryId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, (int?)null), ct);
        }

        // 1. Local-first deterministic pass: classify ~75-85% of catalog directly from Drug.DrugClass
        var distinctDrugClasses = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.CategoryId == null && d.DrugClass != null && d.DrugClass != "")
            .Select(d => d.DrugClass!)
            .Distinct()
            .ToListAsync(ct);

        var classesByCategoryId = new Dictionary<int, List<string>>();
        foreach (var rawClass in distinctDrugClasses)
        {
            var mappedSlug = TryMapDrugClassToCategorySlug(rawClass);
            if (mappedSlug is null || !slugToId.TryGetValue(mappedSlug, out var catId))
            {
                continue;
            }

            if (!classesByCategoryId.TryGetValue(catId, out var list))
            {
                list = new List<string>();
                classesByCategoryId[catId] = list;
            }
            list.Add(rawClass);
        }

        foreach (var (categoryId, classNames) in classesByCategoryId)
        {
            for (var i = 0; i < classNames.Count; i += 200)
            {
                var chunk = classNames.Skip(i).Take(200).ToList();
                var affected = await _dbContext.Drugs
                    .Where(d => d.CategoryId == null && d.DrugClass != null && chunk.Contains(d.DrugClass))
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, categoryId), ct);
                drugsUpdated += affected;
            }
        }

        // Drugs with neither DrugClass match nor active ingredients go directly to 'other'
        var emptyScientificUpdated = await _dbContext.Drugs
            .Where(d => d.CategoryId == null &&
                        (d.NormalizedIngredientsKey == null || d.NormalizedIngredientsKey == "") &&
                        (d.ScientificNameRaw == null || d.ScientificNameRaw == ""))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, otherCategoryId), ct);
        drugsUpdated += emptyScientificUpdated;

        // 2. Remaining unclassified drugs grouped by canonical (DrugClass, NormalizedIngredientsKey)
        var remainingRows = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.CategoryId == null)
            .Select(d => new
            {
                d.Id,
                DrugClass = d.DrugClass ?? string.Empty,
                FormulaKey = d.NormalizedIngredientsKey ?? d.ScientificNameRaw ?? string.Empty
            })
            .ToListAsync(ct);

        var groupedTargets = remainingRows
            .GroupBy(r => (DrugClass: r.DrugClass.Trim(), FormulaKey: r.FormulaKey.Trim()))
            .Select(g => new ClassificationGroup(
                DrugClass: g.Key.DrugClass,
                FormulaKey: g.Key.FormulaKey,
                DrugIds: g.Select(x => x.Id).ToList()))
            .OrderBy(g => g.DrugClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.FormulaKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var distinctProcessed = 0;
        var batchesRun = 0;

        if (groupedTargets.Count > 0)
        {
            _geminiClient.EnsureApiKeyConfigured();

            var validSlugs = categories.Select(c => c.Slug).ToList();
            var totalBatches = (int)Math.Ceiling(groupedTargets.Count / (double)BatchSize);

            for (var offset = 0; offset < groupedTargets.Count; offset += BatchSize)
            {
                if (maxBatches.HasValue && batchesRun >= maxBatches.Value)
                {
                    break;
                }

                ct.ThrowIfCancellationRequested();

                var batch = groupedTargets.Skip(offset).Take(BatchSize).ToList();
                batchesRun++;

                _logger.LogInformation(
                    "Classifying remaining drug category batch {Batch}/{TotalBatches} ({Count} distinct groups)...",
                    batchesRun,
                    totalBatches,
                    batch.Count);

                var labels = batch
                    .Select(g => string.IsNullOrWhiteSpace(g.DrugClass) ? g.FormulaKey : $"[{g.DrugClass}] {g.FormulaKey}")
                    .ToList();

                var slugsByIndex = await ClassifyBatchWithGeminiAsync(labels, validSlugs, ct);

                var idsByCategoryId = new Dictionary<int, List<int>>();
                for (var idx = 0; idx < batch.Count; idx++)
                {
                    var resolvedSlug = slugsByIndex.TryGetValue(idx, out var slug) && slugToId.ContainsKey(slug)
                        ? slug
                        : "other";

                    var categoryId = slugToId[resolvedSlug];
                    if (!idsByCategoryId.TryGetValue(categoryId, out var idList))
                    {
                        idList = new List<int>();
                        idsByCategoryId[categoryId] = idList;
                    }
                    idList.AddRange(batch[idx].DrugIds);
                }

                var batchUpdated = 0;
                foreach (var (categoryId, drugIds) in idsByCategoryId)
                {
                    for (var i = 0; i < drugIds.Count; i += 500)
                    {
                        var chunk = drugIds.Skip(i).Take(500).ToList();
                        var affected = await _dbContext.Drugs
                            .Where(d => d.CategoryId == null && chunk.Contains(d.Id))
                            .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, categoryId), ct);
                        batchUpdated += affected;
                    }
                }

                drugsUpdated += batchUpdated;
                distinctProcessed += batch.Count;

                if (offset + BatchSize < groupedTargets.Count &&
                    (!maxBatches.HasValue || batchesRun < maxBatches.Value))
                {
                    await Task.Delay(BatchDelay, ct);
                }
            }
        }

        var remainingUnclassified = await _dbContext.Drugs
            .AsNoTracking()
            .CountAsync(d => d.CategoryId == null, ct);

        return new CategoryClassificationResultDto(
            DistinctIngredientsProcessed: distinctProcessed,
            DrugsUpdated: drugsUpdated,
            BatchesRun: batchesRun,
            RemainingUnclassified: remainingUnclassified);
    }

    internal static string? TryMapDrugClassToCategorySlug(string? drugClass)
    {
        if (string.IsNullOrWhiteSpace(drugClass))
        {
            return null;
        }

        var upper = drugClass.Trim().ToUpperInvariant();
        if (upper is "." or "-" or "N/A")
        {
            return null;
        }

        // Clear therapeutic classes
        if (upper.Contains("ANTIBIOTIC") || upper.Contains("ANTIBACTERIAL") || upper.Contains("PENICILLIN") ||
            upper.Contains("CEPHALOSPORIN") || upper.Contains("MACROLIDE") || upper.Contains("QUINOLONE") ||
            upper.Contains("TETRACYCLINE") || upper.Contains("AMINOGLYCOSIDE") || upper.Contains("SULFONAMIDE"))
            return "antibiotics";

        if (upper.Contains("ANTIDIABETIC") || upper.Contains("INSULIN") || upper.Contains("HYPOGLYCEMIC") ||
            upper.Contains("DIABET"))
            return "diabetes";

        if (upper.Contains("OPHTHALMIC") || upper.Contains("OTIC") || upper.Contains("EYE ") || upper.Contains("EAR "))
            return "eye-ear";

        if (upper.Contains("COLD ") || upper.Contains("FLU ") || upper.Contains("COUGH") || upper.Contains("DECONGESTANT"))
            return "cold-flu";

        if (upper.Contains("BRONCHODILATOR") || upper.Contains("ASTHMA") || upper.Contains("ANTI-HISTAMINE") ||
            upper.Contains("ANTIHISTAMINE") || upper.Contains("ANTI-ALLERGY") || upper.Contains("RESPIRATORY") ||
            upper.Contains("EXPECTORANT") || upper.Contains("MUCOLYTIC"))
            return "respiratory";

        if (upper.Contains("NSAID") || upper.Contains("ANALGESIC") || upper.Contains("ANTIPYRETIC") ||
            upper.Contains("ANTI-MIGRAINE") || upper.Contains("MUSCLE RELAXANT") || upper.Contains("ANTI-RHEUMATIC"))
            return "pain-fever";

        if (upper.Contains("PEPTIC") || upper.Contains("PROTON PUMP") || upper.Contains("GASTRO") ||
            upper.Contains("ANTACID") || upper.Contains("LAXATIVE") || upper.Contains("ANTIDIARRHEAL") ||
            upper.Contains("ANTISPASMODIC") || upper.Contains("ANTI-EMETIC") || upper.Contains("ANTIEMETIC") ||
            upper.Contains("HEPAT") || upper.Contains("DIGESTIVE"))
            return "gastrointestinal";

        if (upper.Contains("ANTIHYPERTENSIVE") || upper.Contains("ANTIHYPERLIPIDEMIC") || upper.Contains("STATIN") ||
            upper.Contains("CARDIO") || upper.Contains("BETA-BLOCKER") || upper.Contains("ACE INHIBITOR") ||
            upper.Contains("CALCIUM CHANNEL") || upper.Contains("ANTICOAGULANT") || upper.Contains("ANTIPLATELET") ||
            upper.Contains("ANTIARRHYTHMIC") || upper.Contains("DIURETIC") || upper.Contains("VASODILATOR"))
            return "cardiovascular";

        if (upper.Contains("PSYCHIATRIC") || upper.Contains("ANTI-EPILEPTIC") || upper.Contains("ANTIEPILEPTIC") ||
            upper.Contains("ANTIDEPRESSANT") || upper.Contains("ANTIPSYCHOTIC") || upper.Contains("ANXIOLYTIC") ||
            upper.Contains("NEUROL") || upper.Contains("ANTICONVULSANT") || upper.Contains("PARKINSON"))
            return "neurology";

        if (upper.Contains("VITAMIN") || upper.Contains("SUPPLEMENT") || upper.Contains("MINERAL") ||
            upper.Contains("IRON ") || upper.Contains("CALCIUM ") || upper.Contains("OMEGA") || upper.Contains("TONIC"))
            return "vitamins";

        if (upper.Contains("SKIN CARE") || upper.Contains("DERMATOL") || upper.Contains("SUN BLOCK") ||
            upper.Contains("SUNSCREEN") || upper.Contains("ACNE") || upper.Contains("EMOLLIENT") ||
            upper.Contains("MASSAGE CREAM") || upper.Contains("SCABICIDE") || upper.Contains("TOPICAL"))
            return "dermatology";

        if (upper.Contains("HAIR CARE") || upper.Contains("ORAL CARE") || upper.Contains("ANTINEOPLASTIC") ||
            upper.Contains("SEXUAL") || upper.Contains("CONTRACEPTIVE") || upper.Contains("COSMETIC") ||
            upper.Contains("BABY CARE") || upper.Contains("SHAMPOO"))
            return "other";

        return null;
    }

    private async Task<Dictionary<int, string>> ClassifyBatchWithGeminiAsync(
        IReadOnlyList<string> labels,
        IReadOnlyList<string> validSlugs,
        CancellationToken ct)
    {
        var slugList = string.Join(", ", validSlugs);
        var systemPrompt =
            "You are a clinical pharmacist classifying Egyptian medications into exactly one category slug from: " +
            $"[{slugList}]. " +
            "Use \"other\" if unclear, cosmetic, or non-medicinal. " +
            "Return ONLY JSON matching {\"slugs\":[\"<slug0>\",\"<slug1>\",...]} with the exact same length and order as the input array. Do not repeat input strings.";

        var itemsJson = JsonSerializer.Serialize(labels);

        object BuildPayload(bool includeThinkingZero)
        {
            var generationConfig = new Dictionary<string, object>
            {
                ["responseMimeType"] = "application/json",
                ["temperature"] = 0.1,
                ["maxOutputTokens"] = ClassifierMaxOutputTokens
            };
            if (includeThinkingZero)
            {
                generationConfig["thinkingConfig"] = new { thinkingBudget = 0 };
            }

            return new
            {
                systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
                contents = new[]
                {
                    new { parts = new[] { new { text = $"Classify these {labels.Count} medication groups in exact order:\n{itemsJson}" } } }
                },
                generationConfig
            };
        }

        var (cleanedJson, _) = await _geminiClient.ExecuteWithModelFallbackAsync(
            _geminiClient.GetOrderedTextModels(),
            (model, token) => _geminiClient.GenerateJsonWithCapabilityFallbackAsync(
                (useThinking, _) => BuildPayload(useThinking),
                model,
                "category classification",
                retry429Delay: Retry429Delay,
                allowSchemaFallback: false,
                ct: token),
            "Category classification",
            ct);

        return ParseIndexedSlugs(cleanedJson, labels.Count);
    }

    internal static Dictionary<int, string> ParseIndexedSlugs(string cleanedJson, int expectedCount)
    {
        var result = new Dictionary<int, string>(expectedCount);
        if (string.IsNullOrWhiteSpace(cleanedJson))
        {
            return result;
        }

        try
        {
            using var mapDoc = JsonDocument.Parse(cleanedJson);
            if (mapDoc.RootElement.ValueKind == JsonValueKind.Object &&
                mapDoc.RootElement.TryGetProperty("slugs", out var slugsEl) &&
                slugsEl.ValueKind == JsonValueKind.Array)
            {
                var idx = 0;
                foreach (var item in slugsEl.EnumerateArray())
                {
                    if (idx >= expectedCount)
                    {
                        break;
                    }
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var slug = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(slug))
                        {
                            result[idx] = slug;
                        }
                    }
                    idx++;
                }
            }
        }
        catch (JsonException)
        {
            // Return whatever was parsed
        }

        return result;
    }

    private sealed record ClassificationGroup(
        string DrugClass,
        string FormulaKey,
        List<int> DrugIds);
}
