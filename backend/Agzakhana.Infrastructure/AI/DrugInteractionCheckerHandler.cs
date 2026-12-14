using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Exceptions;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

public sealed class DrugInteractionCheckerHandler : IDrugInteractionChecker
{
    private const string FallbackInteractionSystemPrompt =
        "You are a senior Egyptian clinical pharmacist evaluating a patient's prescription list for clinically significant drug-drug interactions and therapeutic-class duplications. " +
        "Return strict bilingual English and Arabic JSON with severity (low|moderate|high) and overallRisk (none|low|moderate|high).";

    private const string InteractionDisclaimer =
        "AI drug interaction analysis is informational only and does not replace professional medical advice. Always consult your doctor or pharmacist before starting, stopping, or combining medications.";

    private static readonly Lazy<string> CachedInteractionSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("DrugInteractionChecker.md", FallbackInteractionSystemPrompt));

    private static readonly TimeSpan InteractionCacheDuration = TimeSpan.FromHours(12);
    private static readonly TimeSpan InteractionAttemptTimeout = TimeSpan.FromSeconds(28);
    private const int InteractionMaxOutputTokens = 1024;
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly GeminiApiClient _geminiClient;
    private readonly IDrugRepository _drugRepository;
    private readonly IBoundedMemoryCache _cache;
    private readonly ILogger<DrugInteractionCheckerHandler> _logger;

    public DrugInteractionCheckerHandler(
        GeminiApiClient geminiClient,
        IDrugRepository drugRepository,
        IBoundedMemoryCache cache,
        ILogger<DrugInteractionCheckerHandler> logger)
    {
        _geminiClient = geminiClient;
        _drugRepository = drugRepository;
        _cache = cache;
        _logger = logger;
    }

    public async Task<InteractionCheckResponseDto> CheckInteractionsAsync(
        IReadOnlyList<int> drugIds,
        CancellationToken ct = default)
    {
        var sortedIds = drugIds.Where(id => id > 0).Distinct().OrderBy(id => id).ToList();
        if (sortedIds.Count < 2)
        {
            return InsufficientDrugsResponse();
        }

        var cacheKey = $"ai:interactions:{string.Join(',', sortedIds)}";
        if (_cache.TryGetValue(cacheKey, out InteractionCheckResponseDto? cached) && cached is not null)
        {
            return cached;
        }

        var drugs = await _drugRepository.GetByIdsAsync(sortedIds, ct);
        if (drugs.Count < 2)
        {
            return InsufficientDrugsResponse();
        }

        var deterministicDuplicates = DrugInteractionAnalyzer.DetectDuplicateIngredients(drugs);

        // Local-first short-circuit: if fewer than 2 distinct normalized active-ingredient sets exist
        // (e.g. two brands of the exact same formula, or drugs lacking recorded ingredients),
        // there are no cross-ingredient DDIs for Gemini to discover.
        var distinctIngredientSets = drugs
            .Select(d => DrugInteractionAnalyzer.ExtractIngredientTokens(d))
            .Where(tokens => tokens.Count > 0)
            .Select(tokens => string.Join("+", tokens))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctIngredientSets.Count < 2)
        {
            var localResponse = deterministicDuplicates.Count > 0
                ? BuildLocalDuplicateOnlyResponse(deterministicDuplicates)
                : NoKnownCrossIngredientResponse();
            _cache.Set(cacheKey, localResponse, InteractionCacheDuration);
            return localResponse;
        }

        // Canonical pharmacology cache keyed by sorted (NormalizedIngredientsKey, Route)
        // so generic equivalents (e.g., Panadol + Brufen vs Abimol + Marcofen) share one AI call.
        var canonicalCacheKey = BuildCanonicalFormulaCacheKey(drugs);
        if (_cache.TryGetValue(canonicalCacheKey, out CachedCanonicalInteraction? canonicalHit) && canonicalHit is not null)
        {
            var remapped = RemapCanonicalResponse(canonicalHit, drugs, deterministicDuplicates);
            _cache.Set(cacheKey, remapped, InteractionCacheDuration);
            return remapped;
        }

        if (!_geminiClient.HasApiKey)
        {
            if (deterministicDuplicates.Count > 0)
            {
                return BuildDeterministicOnlyResponse(deterministicDuplicates);
            }

            _geminiClient.EnsureApiKeyConfigured();
        }

        var drugDescriptions = drugs.Select(d => new
        {
            commercialNameEn = d.CommercialNameEn,
            activeIngredients = d.NormalizedIngredientsKey ?? d.ScientificNameRaw ?? "Unknown",
            concentration = string.IsNullOrWhiteSpace(d.Concentration) ? null : d.Concentration,
            route = string.IsNullOrWhiteSpace(d.Route) ? null : d.Route,
            drugClass = string.IsNullOrWhiteSpace(d.DrugClass) ? null : d.DrugClass
        }).ToList();

        var drugsJson = JsonSerializer.Serialize(drugDescriptions, CompactJsonOptions);

        (InteractionCheckResponseDto Response, bool IsFallback) aiOutcome = default;
        Exception? lastError = null;
        try
        {
            (aiOutcome, _) = await _geminiClient.ExecuteWithModelFallbackAsync(
                _geminiClient.GetOrderedTextModels(),
                async (model, token) =>
                {
                    var rawJson = await _geminiClient.GenerateJsonWithCapabilityFallbackAsync(
                        (useThinking, useSchema) => BuildInteractionPayload(drugsJson, useThinking, useSchema),
                        model,
                        "interaction check",
                        attemptTimeout: InteractionAttemptTimeout,
                        ct: token);
                    var ok = TryParseInteractionResponse(rawJson, out var parsed);
                    return (parsed, !ok);
                },
                "Interaction check",
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            lastError = ex;
        }

        if (aiOutcome.Response is null)
        {
            if (deterministicDuplicates.Count > 0)
            {
                _logger.LogWarning(
                    lastError,
                    "All Gemini models failed for interaction check; returning {Count} deterministic duplicate-ingredient warning(s).",
                    deterministicDuplicates.Count);
                return BuildDeterministicOnlyResponse(deterministicDuplicates);
            }

            throw lastError as UpstreamServiceException
                ?? new UpstreamServiceException("Could not complete drug interaction check right now. Please try again.", lastError);
        }

        var aiResult = aiOutcome.Response;
        var mergedInteractions = DrugInteractionAnalyzer.MergeInteractions(
            deterministicDuplicates,
            aiResult.Interactions);

        var finalRisk = DrugInteractionAnalyzer.ComputeOverallRisk(aiResult.OverallRisk, mergedInteractions);

        var summaryEn = aiResult.SummaryEn;
        var summaryAr = aiResult.SummaryAr;
        if (deterministicDuplicates.Count > 0 && aiResult.Interactions.Count == 0)
        {
            summaryEn = $"Detected {mergedInteractions.Count} active-ingredient duplication warning(s). Please review with your pharmacist or doctor.";
            summaryAr = $"تم رصد {mergedInteractions.Count} تحذير(ات) بسبب تكرار المادة الفعالة. يرجى المراجعة مع الصيدلي أو الطبيب.";
        }

        var finalResponse = new InteractionCheckResponseDto(
            OverallRisk: finalRisk,
            Interactions: mergedInteractions,
            SummaryEn: summaryEn,
            SummaryAr: summaryAr,
            Disclaimer: InteractionDisclaimer);

        // Never cache broken/fallback responses from malformed JSON
        if (!aiOutcome.IsFallback)
        {
            _cache.Set(cacheKey, finalResponse, InteractionCacheDuration);
            var nameByFormula = BuildFormulaToNameMap(drugs);
            _cache.Set(canonicalCacheKey, new CachedCanonicalInteraction(aiResult, nameByFormula), InteractionCacheDuration);
        }

        return finalResponse;
    }

    private static object BuildInteractionPayload(string drugsJson, bool includeThinkingZero, bool includeSchema)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0.1,
            ["topP"] = 0.8,
            ["maxOutputTokens"] = InteractionMaxOutputTokens,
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
                    overallRisk = new
                    {
                        type = "STRING",
                        @enum = new[] { "none", "low", "moderate", "high" }
                    },
                    interactions = new
                    {
                        type = "ARRAY",
                        items = new
                        {
                            type = "OBJECT",
                            properties = new
                            {
                                drugA = new { type = "STRING" },
                                drugB = new { type = "STRING" },
                                severity = new
                                {
                                    type = "STRING",
                                    @enum = new[] { "low", "moderate", "high" }
                                },
                                descriptionEn = new { type = "STRING" },
                                descriptionAr = new { type = "STRING" },
                                recommendationEn = new { type = "STRING" },
                                recommendationAr = new { type = "STRING" }
                            },
                            required = new[] { "drugA", "drugB", "severity", "descriptionEn", "descriptionAr", "recommendationEn", "recommendationAr" }
                        }
                    },
                    summaryEn = new { type = "STRING" },
                    summaryAr = new { type = "STRING" }
                },
                required = new[] { "overallRisk", "interactions", "summaryEn", "summaryAr" }
            };
        }

        return new
        {
            systemInstruction = new
            {
                parts = new[]
                {
                    new { text = CachedInteractionSystemPrompt.Value }
                }
            },
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = $"Evaluate the following patient medications for drug-drug interactions and therapeutic duplications:\n{drugsJson}" }
                    }
                }
            },
            generationConfig
        };
    }

    internal bool TryParseInteractionResponse(string rawJson, out InteractionCheckResponseDto result)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            result = FallbackInteractionResponse();
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                result = FallbackInteractionResponse();
                return false;
            }

            var interactions = new List<DrugInteractionDto>();
            if (root.TryGetProperty("interactions", out var listEl) && listEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in listEl.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var drugA = GeminiApiClient.GetOptionalString(el, "drugA") ?? "Medication A";
                    var drugB = GeminiApiClient.GetOptionalString(el, "drugB") ?? "Medication B";
                    var severity = NormalizeSeverity(GeminiApiClient.GetOptionalString(el, "severity"));
                    var descEn = GeminiApiClient.GetOptionalString(el, "descriptionEn") ?? "Potential interaction detected.";
                    var descAr = GeminiApiClient.GetOptionalString(el, "descriptionAr") ?? "تم رصد تفاعل دوائي محتمل.";
                    var recEn = GeminiApiClient.GetOptionalString(el, "recommendationEn") ?? "Consult your pharmacist or physician.";
                    var recAr = GeminiApiClient.GetOptionalString(el, "recommendationAr") ?? "يرجى استشارة الطبيب أو الصيدلي.";

                    interactions.Add(new DrugInteractionDto(
                        drugA,
                        drugB,
                        severity,
                        descEn,
                        descAr,
                        recEn,
                        recAr));
                }
            }

            var overallRisk = NormalizeRisk(GeminiApiClient.GetOptionalString(root, "overallRisk"), interactions);
            var summaryEn = GeminiApiClient.GetOptionalString(root, "summaryEn") ??
                (interactions.Count == 0
                    ? "No clinically significant drug-drug interactions were identified."
                    : $"Identified {interactions.Count} potential drug interaction(s). Please review with your pharmacist.");
            var summaryAr = GeminiApiClient.GetOptionalString(root, "summaryAr") ??
                (interactions.Count == 0
                    ? "لم يتم رصد تفاعلات دوائية ملحوظة بين الأدوية المختارة."
                    : $"تم رصد {interactions.Count} تفاعل(ات) دوائية محتملة. يرجى المراجعة مع الصيدلي أو الطبيب.");

            result = new InteractionCheckResponseDto(
                OverallRisk: overallRisk,
                Interactions: interactions,
                SummaryEn: summaryEn,
                SummaryAr: summaryAr,
                Disclaimer: InteractionDisclaimer);
            return true;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse Gemini drug interaction JSON.");
            result = FallbackInteractionResponse();
            return false;
        }
    }

    internal static string BuildCanonicalFormulaCacheKey(IReadOnlyList<Drug> drugs)
    {
        var tuples = drugs
            .Select(BuildDrugFormulaSignature)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase);

        var joined = string.Join("||", tuples);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        return $"ai:interactions:formula:v1:{Convert.ToHexString(hash)}";
    }

    private static string BuildDrugFormulaSignature(Drug drug)
    {
        var tokens = DrugInteractionAnalyzer.ExtractIngredientTokens(drug);
        var formula = tokens.Count > 0 ? string.Join("+", tokens) : "UNKNOWN";
        var route = string.IsNullOrWhiteSpace(drug.Route) ? "ANY" : drug.Route.Trim().ToUpperInvariant();
        return $"{formula}@{route}";
    }

    private static Dictionary<string, string> BuildFormulaToNameMap(IReadOnlyList<Drug> drugs)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var drug in drugs)
        {
            var sig = BuildDrugFormulaSignature(drug);
            map.TryAdd(sig, drug.CommercialNameEn);
        }
        return map;
    }

    private static InteractionCheckResponseDto RemapCanonicalResponse(
        CachedCanonicalInteraction cached,
        IReadOnlyList<Drug> currentDrugs,
        List<DrugInteractionDto> deterministicDuplicates)
    {
        var currentNameByFormula = BuildFormulaToNameMap(currentDrugs);
        var oldNameToNewName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sig, oldName) in cached.NameByFormula)
        {
            if (currentNameByFormula.TryGetValue(sig, out var newName))
            {
                oldNameToNewName[oldName] = newName;
            }
        }

        var remappedAi = cached.AiResult.Interactions
            .Select(i => i with
            {
                DrugA = oldNameToNewName.TryGetValue(i.DrugA, out var mappedA) ? mappedA : i.DrugA,
                DrugB = oldNameToNewName.TryGetValue(i.DrugB, out var mappedB) ? mappedB : i.DrugB
            })
            .ToList();

        var merged = DrugInteractionAnalyzer.MergeInteractions(deterministicDuplicates, remappedAi);
        var finalRisk = DrugInteractionAnalyzer.ComputeOverallRisk(cached.AiResult.OverallRisk, merged);
        return cached.AiResult with
        {
            OverallRisk = finalRisk,
            Interactions = merged
        };
    }

    private static InteractionCheckResponseDto BuildLocalDuplicateOnlyResponse(List<DrugInteractionDto> duplicates)
    {
        var risk = DrugInteractionAnalyzer.ComputeOverallRisk(null, duplicates);
        return new InteractionCheckResponseDto(
            OverallRisk: risk,
            Interactions: duplicates,
            SummaryEn: $"Detected {duplicates.Count} duplicate active-ingredient warning(s). Please review with your pharmacist or doctor.",
            SummaryAr: $"تم رصد {duplicates.Count} تحذير(ات) بسبب تكرار المادة الفعالة. يرجى المراجعة مع الصيدلي أو الطبيب.",
            Disclaimer: InteractionDisclaimer);
    }

    private static InteractionCheckResponseDto NoKnownCrossIngredientResponse() => new(
        OverallRisk: "none",
        Interactions: Array.Empty<DrugInteractionDto>(),
        SummaryEn: "No clinically significant drug-drug interactions were identified among the available active-ingredient profiles.",
        SummaryAr: "لم يتم رصد تفاعلات دوائية ملحوظة بين المواد الفعالة المسجلة للأدوية المختارة.",
        Disclaimer: InteractionDisclaimer);

    private sealed record CachedCanonicalInteraction(
        InteractionCheckResponseDto AiResult,
        Dictionary<string, string> NameByFormula);

    private static InteractionCheckResponseDto InsufficientDrugsResponse() => new(
        OverallRisk: "none",
        Interactions: Array.Empty<DrugInteractionDto>(),
        SummaryEn: "At least two valid catalog medications are required to check for interactions.",
        SummaryAr: "يجب اختيار دواءين صالحين على الأقل لفحص التفاعلات الدوائية.",
        Disclaimer: InteractionDisclaimer);

    private static InteractionCheckResponseDto BuildDeterministicOnlyResponse(List<DrugInteractionDto> duplicates)
    {
        var risk = DrugInteractionAnalyzer.ComputeOverallRisk(null, duplicates);
        return new InteractionCheckResponseDto(
            OverallRisk: risk,
            Interactions: duplicates,
            SummaryEn: $"Detected {duplicates.Count} duplicate active-ingredient warning(s) locally. Extended AI interaction analysis is temporarily unavailable.",
            SummaryAr: $"تم رصد {duplicates.Count} تحذير(ات) لتكرار المادة الفعالة محلياً. التحليل الموسّع بالذكاء الاصطناعي غير متاح مؤقتاً.",
            Disclaimer: InteractionDisclaimer);
    }

    private static InteractionCheckResponseDto FallbackInteractionResponse() => new(
        OverallRisk: "none",
        Interactions: Array.Empty<DrugInteractionDto>(),
        SummaryEn: "Unable to parse interaction analysis right now. Please try again or consult a pharmacist.",
        SummaryAr: "تعذر تحليل التفاعلات الدوائية حالياً. يرجى المحاولة مرة أخرى أو استشارة الصيدلي.",
        Disclaimer: InteractionDisclaimer);

    private static string NormalizeSeverity(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "low" => "low",
        _ => "moderate"
    };

    private static string NormalizeRisk(string? raw, List<DrugInteractionDto> interactions)
    {
        var normalized = raw?.Trim().ToLowerInvariant();
        if (normalized is "none" or "low" or "moderate" or "high")
        {
            return normalized;
        }

        if (interactions.Count == 0)
        {
            return "none";
        }

        if (interactions.Any(i => i.Severity == "high"))
        {
            return "high";
        }

        if (interactions.Any(i => i.Severity == "moderate"))
        {
            return "moderate";
        }

        return "low";
    }
}
