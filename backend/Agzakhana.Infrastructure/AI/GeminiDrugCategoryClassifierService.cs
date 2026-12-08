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
    private static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan Retry429Delay = TimeSpan.FromSeconds(3);

    private readonly AppDbContext _dbContext;
    private readonly GeminiApiClient _geminiClient;
    private readonly ILogger<GeminiDrugCategoryClassifierService> _logger;

    internal GeminiDrugCategoryClassifierService(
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
        _geminiClient.EnsureApiKeyConfigured();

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

        var emptyScientificUpdated = await _dbContext.Drugs
            .Where(d => d.CategoryId == null && (d.ScientificNameRaw == null || d.ScientificNameRaw == ""))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, otherCategoryId), ct);
        drugsUpdated += emptyScientificUpdated;

        var distinctScientificNames = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => d.CategoryId == null && d.ScientificNameRaw != null && d.ScientificNameRaw != "")
            .Select(d => d.ScientificNameRaw!)
            .Distinct()
            .OrderBy(name => name)
            .ToListAsync(ct);

        var validSlugs = categories.Select(c => c.Slug).ToList();
        var totalBatches = (int)Math.Ceiling(distinctScientificNames.Count / (double)BatchSize);
        var distinctProcessed = 0;
        var batchesRun = 0;

        for (var offset = 0; offset < distinctScientificNames.Count; offset += BatchSize)
        {
            if (maxBatches.HasValue && batchesRun >= maxBatches.Value)
            {
                break;
            }

            ct.ThrowIfCancellationRequested();

            var batch = distinctScientificNames.Skip(offset).Take(BatchSize).ToList();
            batchesRun++;

            _logger.LogInformation(
                "Classifying drug category batch {Batch}/{TotalBatches} ({Count} distinct active ingredients)...",
                batchesRun,
                totalBatches,
                batch.Count);

            var mapping = await ClassifyBatchWithGeminiAsync(batch, validSlugs, ct);

            var namesByCategoryId = new Dictionary<int, List<string>>();
            foreach (var rawName in batch)
            {
                var resolvedSlug = mapping.TryGetValue(rawName, out var slug) &&
                                   slugToId.ContainsKey(slug)
                    ? slug
                    : "other";

                var categoryId = slugToId[resolvedSlug];
                if (!namesByCategoryId.TryGetValue(categoryId, out var list))
                {
                    list = new List<string>();
                    namesByCategoryId[categoryId] = list;
                }

                list.Add(rawName);
            }

            var batchUpdated = 0;
            foreach (var (categoryId, names) in namesByCategoryId)
            {
                var affected = await _dbContext.Drugs
                    .Where(d => d.CategoryId == null && d.ScientificNameRaw != null && names.Contains(d.ScientificNameRaw))
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, categoryId), ct);
                batchUpdated += affected;
            }

            drugsUpdated += batchUpdated;
            distinctProcessed += batch.Count;

            _logger.LogInformation(
                "Completed batch {Batch}/{TotalBatches}: updated {DrugsUpdated} drugs.",
                batchesRun,
                totalBatches,
                batchUpdated);

            if (offset + BatchSize < distinctScientificNames.Count &&
                (!maxBatches.HasValue || batchesRun < maxBatches.Value))
            {
                await Task.Delay(BatchDelay, ct);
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

    private async Task<Dictionary<string, string>> ClassifyBatchWithGeminiAsync(
        IReadOnlyList<string> scientificNames,
        IReadOnlyList<string> validSlugs,
        CancellationToken ct)
    {
        var slugList = string.Join(", ", validSlugs);
        var itemsJson = JsonSerializer.Serialize(scientificNames);

        var prompt =
            $"You are a clinical pharmacist classifying Egyptian medications by their active ingredient(s).\n" +
            $"Map EVERY input string in the JSON array below to EXACTLY ONE of these category slugs:\n" +
            $"[{slugList}]\n\n" +
            $"Rules:\n" +
            $"- Return ONLY a valid JSON object where each key is the exact input string and each value is one of the allowed slugs.\n" +
            $"- Use \"other\" if the ingredient is unclear, cosmetic, non-medicinal, or does not clearly belong to the other 11 categories.\n" +
            $"- Do not omit any input string.\n\n" +
            $"Input array:\n{itemsJson}";

        var requestBody = new
        {
            contents = new[]
            {
                new
                {
                    parts = new[] { new { text = prompt } }
                }
            },
            generationConfig = new
            {
                responseMimeType = "application/json",
                temperature = 0.1
            }
        };

        var cleanedJson = await _geminiClient.GenerateContentAsync(
            requestBody,
            retry429Delay: Retry429Delay,
            ct: ct);

        return ParseGeminiMapping(cleanedJson);
    }

    private static Dictionary<string, string> ParseGeminiMapping(string cleanedJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(cleanedJson))
        {
            return result;
        }

        using var mapDoc = JsonDocument.Parse(cleanedJson);
        if (mapDoc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var prop in mapDoc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var slug = prop.Value.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    result[prop.Name] = slug;
                }
            }
        }

        return result;
    }
}
