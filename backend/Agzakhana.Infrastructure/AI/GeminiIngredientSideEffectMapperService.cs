using System.Net;
using System.Text.Json;
using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Agzakhana.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

public sealed class GeminiIngredientSideEffectMapperService : IIngredientSideEffectMapperService
{
    private const int BatchSize = 60;
    private const int MapperMaxOutputTokens = 2048;
    private static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan Retry429Delay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(45);

    private static readonly string[] CosmeticOnlyClassMarkers =
    [
        "HAIR CARE", "SKIN CARE", "SUN BLOCK", "SUNSCREEN", "MASSAGE CREAM", "ORAL CARE", "COSMETIC", "SHAMPOO"
    ];

    private const string FallbackSystemPrompt =
        "You are a senior clinical pharmacologist mapping active ingredients to medically established side effects using ONLY the provided validSymptomCodes list. " +
        "Return strict JSON matching { \"mappings\": [ { \"ingredientName\": \"...\", \"sideEffects\": [ { \"code\": \"...\", \"severity\": \"Common\" | \"Serious\" } ] } ] }.";

    private static readonly Lazy<string> CachedSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("IngredientSideEffectMapper.md", FallbackSystemPrompt));

    private readonly AppDbContext _dbContext;
    private readonly GeminiApiClient _geminiClient;
    private readonly ILogger<GeminiIngredientSideEffectMapperService> _logger;

    public GeminiIngredientSideEffectMapperService(
        AppDbContext dbContext,
        GeminiApiClient geminiClient,
        ILogger<GeminiIngredientSideEffectMapperService> logger)
    {
        _dbContext = dbContext;
        _geminiClient = geminiClient;
        _logger = logger;
    }

    public async Task<SideEffectMappingResultDto> MapUnmappedIngredientsAsync(
        bool forceRemap = false,
        int? maxBatches = null,
        CancellationToken ct = default)
    {
        _geminiClient.EnsureApiKeyConfigured();

        var symptoms = await _dbContext.Symptoms
            .AsNoTracking()
            .OrderBy(s => s.Code)
            .ToListAsync(ct);

        if (symptoms.Count == 0)
        {
            throw new InvalidOperationException("Symptoms vocabulary is empty. Ensure SymptomDatabaseSeeder has run before mapping.");
        }

        var codeToSymptomId = symptoms.ToDictionary(s => s.Code, s => s.Id, StringComparer.OrdinalIgnoreCase);
        var validCodesSet = new HashSet<string>(codeToSymptomId.Keys, StringComparer.OrdinalIgnoreCase);
        var validCodesOrdered = symptoms.Select(s => s.Code).ToList();

        var query = _dbContext.ActiveIngredients
            .AsNoTracking()
            .AsQueryable();

        if (!forceRemap)
        {
            query = query.Where(a => a.SideEffectsMappedAtUtc == null);
        }

        var targetIngredients = await query
            .OrderByDescending(a => a.DrugIngredients.Count)
            .ThenBy(a => a.Id)
            .Select(a => new IngredientTarget(
                a.Id,
                a.Name,
                a.DrugIngredients.Select(di => di.Drug.DrugClass ?? string.Empty).Distinct().ToList()))
            .ToListAsync(ct);

        // Local-first pre-filter: mark cosmetic-only ingredients (hair care, sunblock, oral care, etc.)
        // as mapped with 0 side-effect links without burning Gemini tokens.
        var cosmeticIds = targetIngredients
            .Where(t => IsCosmeticOnly(t.DrugClasses))
            .Select(t => t.Id)
            .ToList();

        var ingredientsProcessed = 0;
        var linksCreated = 0;
        var droppedUnknownCodes = 0;
        var batchesRun = 0;

        if (cosmeticIds.Count > 0)
        {
            var nowCosmetic = DateTime.UtcNow;
            for (var i = 0; i < cosmeticIds.Count; i += 500)
            {
                var chunk = cosmeticIds.Skip(i).Take(500).ToList();
                await _dbContext.ActiveIngredients
                    .Where(a => chunk.Contains(a.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.SideEffectsMappedAtUtc, nowCosmetic), ct);
            }
            ingredientsProcessed += cosmeticIds.Count;
            var cosmeticSet = cosmeticIds.ToHashSet();
            targetIngredients = targetIngredients.Where(t => !cosmeticSet.Contains(t.Id)).ToList();
        }

        for (var offset = 0; offset < targetIngredients.Count; offset += BatchSize)
        {
            if (maxBatches.HasValue && batchesRun >= maxBatches.Value)
            {
                break;
            }

            ct.ThrowIfCancellationRequested();

            var batch = targetIngredients.Skip(offset).Take(BatchSize).ToList();
            batchesRun++;

            _logger.LogInformation(
                "Mapping side effects batch {Batch} ({Count} active ingredients)...",
                batchesRun,
                batch.Count);

            var batchNames = batch.Select(b => b.Name).ToList();
            var rawJson = await MapBatchWithFallbackAsync(batchNames, validCodesOrdered, ct);
            var (validMappings, batchDropped) = ParseAndValidateBatchResponse(rawJson, validCodesSet, batchNames);
            droppedUnknownCodes += batchDropped;

            linksCreated += await PersistBatchMappingsAsync(batch, validMappings, codeToSymptomId, ct);
            ingredientsProcessed += batch.Count;

            if (offset + BatchSize < targetIngredients.Count &&
                (!maxBatches.HasValue || batchesRun < maxBatches.Value))
            {
                await Task.Delay(BatchDelay, ct);
            }
        }

        var remainingUnmapped = await _dbContext.ActiveIngredients
            .AsNoTracking()
            .CountAsync(a => a.SideEffectsMappedAtUtc == null, ct);

        return new SideEffectMappingResultDto(
            IngredientsProcessed: ingredientsProcessed,
            LinksCreated: linksCreated,
            DroppedUnknownCodes: droppedUnknownCodes,
            BatchesRun: batchesRun,
            RemainingUnmapped: remainingUnmapped);
    }

    private async Task<int> PersistBatchMappingsAsync(
        IReadOnlyList<IngredientTarget> batch,
        Dictionary<string, List<(string Code, SideEffectSeverity Severity)>> validMappings,
        Dictionary<string, int> codeToSymptomId,
        CancellationToken ct)
    {
        var batchIds = batch.Select(b => b.Id).ToList();
        var now = DateTime.UtcNow;

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

        await _dbContext.ActiveIngredientSideEffects
            .Where(se => batchIds.Contains(se.ActiveIngredientId))
            .ExecuteDeleteAsync(ct);

        var toInsert = new List<ActiveIngredientSideEffect>();
        foreach (var item in batch)
        {
            if (!validMappings.TryGetValue(item.Name, out var pairs))
            {
                continue;
            }

            var seenSymptomIds = new HashSet<int>();
            foreach (var (code, severity) in pairs)
            {
                if (codeToSymptomId.TryGetValue(code, out var symptomId) && seenSymptomIds.Add(symptomId))
                {
                    toInsert.Add(new ActiveIngredientSideEffect
                    {
                        ActiveIngredientId = item.Id,
                        SymptomId = symptomId,
                        Severity = severity
                    });
                }
            }
        }

        if (toInsert.Count > 0)
        {
            await _dbContext.ActiveIngredientSideEffects.AddRangeAsync(toInsert, ct);
            await _dbContext.SaveChangesAsync(ct);
            _dbContext.ChangeTracker.Clear();
        }

        await _dbContext.ActiveIngredients
            .Where(a => batchIds.Contains(a.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SideEffectsMappedAtUtc, now), ct);

        await transaction.CommitAsync(ct);
        return toInsert.Count;
    }

    private async Task<string> MapBatchWithFallbackAsync(
        IReadOnlyList<string> ingredientNames,
        IReadOnlyList<string> validCodes,
        CancellationToken ct)
    {
        var indexedInputs = ingredientNames.Select((name, idx) => new { index = idx, name }).ToList();
        var userPayload = JsonSerializer.Serialize(new { ingredients = indexedInputs });
        var systemPromptWithVocab =
            $"{CachedSystemPrompt.Value}\n\n" +
            $"Valid symptom codes (STRICT CLOSED VOCABULARY):\n[{string.Join(",", validCodes)}]\n" +
            "Return JSON matching {\"mappings\":[{\"index\":0,\"sideEffects\":[{\"code\":\"...\",\"severity\":\"Common\"|\"Serious\"}]}]} using the integer index instead of repeating ingredientName.";

        var (rawJson, _) = await _geminiClient.ExecuteWithModelFallbackAsync(
            _geminiClient.GetOrderedTextModels(),
            (model, token) => _geminiClient.GenerateJsonWithCapabilityFallbackAsync(
                (useThinking, useSchema) => BuildPayload(systemPromptWithVocab, userPayload, useThinking, useSchema),
                model,
                "side-effect mapping",
                attemptTimeout: AttemptTimeout,
                retry429Delay: Retry429Delay,
                ct: token),
            "Side-effect mapping",
            ct);

        return rawJson;
    }

    private static object BuildPayload(string systemPrompt, string userPayload, bool includeThinkingZero, bool includeSchema)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0.1,
            ["topP"] = 0.8,
            ["maxOutputTokens"] = MapperMaxOutputTokens,
            ["responseMimeType"] = "application/json"
        };

        if (includeThinkingZero)
        {
            generationConfig["thinkingConfig"] = new { thinkingBudget = 0 };
        }

        if (includeSchema)
        {
            generationConfig["responseSchema"] = new
            {
                type = "OBJECT",
                properties = new
                {
                    mappings = new
                    {
                        type = "ARRAY",
                        items = new
                        {
                            type = "OBJECT",
                            properties = new
                            {
                                index = new { type = "INTEGER" },
                                sideEffects = new
                                {
                                    type = "ARRAY",
                                    items = new
                                    {
                                        type = "OBJECT",
                                        properties = new
                                        {
                                            code = new { type = "STRING" },
                                            severity = new
                                            {
                                                type = "STRING",
                                                @enum = new[] { "Common", "Serious" }
                                            }
                                        },
                                        required = new[] { "code", "severity" }
                                    }
                                }
                            },
                            required = new[] { "index", "sideEffects" }
                        }
                    }
                },
                required = new[] { "mappings" }
            };
        }

        return new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = systemPrompt } }
            },
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = $"Map each indexed active ingredient below to established side effects using ONLY validSymptomCodes:\n{userPayload}" }
                    }
                }
            },
            generationConfig
        };
    }

    internal static (Dictionary<string, List<(string Code, SideEffectSeverity Severity)>> ValidMappings, int DroppedUnknownCodes)
        ParseAndValidateBatchResponse(
            string rawJson,
            IReadOnlySet<string> validCodes,
            IReadOnlyList<string>? batchNames = null)
    {
        var mappings = new Dictionary<string, List<(string Code, SideEffectSeverity Severity)>>(StringComparer.OrdinalIgnoreCase);
        var dropped = 0;

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return (mappings, dropped);
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("mappings", out var listEl) ||
                listEl.ValueKind != JsonValueKind.Array)
            {
                return (mappings, dropped);
            }

            foreach (var entry in listEl.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? ingredientName = null;
                if (batchNames is not null &&
                    entry.TryGetProperty("index", out var indexEl) &&
                    indexEl.ValueKind == JsonValueKind.Number &&
                    indexEl.TryGetInt32(out var idx) &&
                    idx >= 0 && idx < batchNames.Count)
                {
                    ingredientName = batchNames[idx];
                }
                else
                {
                    ingredientName = GeminiApiClient.GetOptionalString(entry, "ingredientName");
                }

                if (string.IsNullOrWhiteSpace(ingredientName))
                {
                    continue;
                }

                var perCode = new Dictionary<string, SideEffectSeverity>(StringComparer.OrdinalIgnoreCase);
                if (entry.TryGetProperty("sideEffects", out var effectsEl) && effectsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var effectEl in effectsEl.EnumerateArray())
                    {
                        if (effectEl.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var code = GeminiApiClient.GetOptionalString(effectEl, "code")?.ToLowerInvariant();
                        if (string.IsNullOrWhiteSpace(code) || !validCodes.Contains(code))
                        {
                            dropped++;
                            continue;
                        }

                        var sevStr = GeminiApiClient.GetOptionalString(effectEl, "severity");
                        var severity = string.Equals(sevStr, nameof(SideEffectSeverity.Serious), StringComparison.OrdinalIgnoreCase)
                            ? SideEffectSeverity.Serious
                            : SideEffectSeverity.Common;

                        if (perCode.TryGetValue(code, out var existingSev))
                        {
                            if (severity == SideEffectSeverity.Serious && existingSev != SideEffectSeverity.Serious)
                            {
                                perCode[code] = severity;
                            }
                        }
                        else
                        {
                            perCode[code] = severity;
                        }
                    }
                }

                mappings[ingredientName] = perCode
                    .Select(kvp => (kvp.Key, kvp.Value))
                    .ToList();
            }

            return (mappings, dropped);
        }
        catch (JsonException)
        {
            return (mappings, dropped);
        }
    }

    private static bool IsCosmeticOnly(IReadOnlyList<string> drugClasses)
    {
        var nonEmpty = drugClasses.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        if (nonEmpty.Count == 0)
        {
            return false;
        }

        return nonEmpty.All(c =>
            CosmeticOnlyClassMarkers.Any(marker => c.Contains(marker, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed record IngredientTarget(int Id, string Name, List<string> DrugClasses);
}
