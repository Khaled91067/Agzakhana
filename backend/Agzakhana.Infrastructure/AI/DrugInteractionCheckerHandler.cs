using System.Net;
using System.Text.Json;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

internal sealed class DrugInteractionCheckerHandler
{
    private const string FallbackInteractionSystemPrompt =
        "You are a senior Egyptian clinical pharmacist evaluating a patient's prescription list for clinically significant drug-drug interactions and therapeutic-class duplications. " +
        "Return strict bilingual English and Arabic JSON with severity (low|moderate|high) and overallRisk (none|low|moderate|high).";

    private const string InteractionDisclaimer =
        "AI drug interaction analysis is informational only and does not replace professional medical advice. Always consult your doctor or pharmacist before starting, stopping, or combining medications.";

    private static readonly Lazy<string> CachedInteractionSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("DrugInteractionChecker.md", FallbackInteractionSystemPrompt));

    private static readonly TimeSpan InteractionCacheDuration = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan InteractionAttemptTimeout = TimeSpan.FromSeconds(28);

    private readonly GeminiApiClient _geminiClient;
    private readonly IDrugRepository _drugRepository;
    private readonly IMemoryCache _cache;
    private readonly ILogger<DrugInteractionCheckerHandler> _logger;

    public DrugInteractionCheckerHandler(
        GeminiApiClient geminiClient,
        IDrugRepository drugRepository,
        IMemoryCache cache,
        ILogger<DrugInteractionCheckerHandler> logger)
    {
        _geminiClient = geminiClient;
        _drugRepository = drugRepository;
        _cache = cache;
        _logger = logger;
    }

    public async Task<InteractionCheckResponseDto> CheckAsync(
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
            commercialNameAr = d.CommercialNameAr,
            activeIngredients = d.ScientificNameRaw ?? d.NormalizedIngredientsKey ?? "Unknown",
            concentration = d.Concentration,
            route = d.Route,
            drugClass = d.DrugClass
        }).ToList();

        var drugsJson = JsonSerializer.Serialize(drugDescriptions);

        InteractionCheckResponseDto? aiResult = null;
        Exception? lastError = null;
        try
        {
            (aiResult, _) = await _geminiClient.ExecuteWithModelFallbackAsync(
                _geminiClient.GetOrderedModels(),
                async (model, token) =>
                {
                    var rawJson = await SendInteractionWithGracefulFallbackAsync(drugsJson, model, token);
                    return ParseInteractionResponse(rawJson);
                },
                "Interaction check",
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            lastError = ex;
        }

        if (aiResult is null)
        {
            if (deterministicDuplicates.Count > 0)
            {
                _logger.LogWarning(
                    lastError,
                    "All Gemini models failed for interaction check; returning {Count} deterministic duplicate-ingredient warning(s).",
                    deterministicDuplicates.Count);
                return BuildDeterministicOnlyResponse(deterministicDuplicates);
            }

            throw lastError as InvalidOperationException
                ?? new InvalidOperationException("Could not complete drug interaction check right now. Please try again.", lastError);
        }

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

        _cache.Set(cacheKey, finalResponse, InteractionCacheDuration);
        return finalResponse;
    }

    private async Task<string> SendInteractionWithGracefulFallbackAsync(
        string drugsJson,
        string model,
        CancellationToken ct)
    {
        var payload = BuildInteractionPayload(drugsJson, includeSchema: true);
        try
        {
            return await _geminiClient.GenerateContentAsync(
                payload,
                modelOverride: model,
                attemptTimeout: InteractionAttemptTimeout,
                ct: ct);
        }
        catch (GeminiApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            _logger.LogWarning(
                "Model '{Model}' rejected interaction responseSchema with HTTP 400; retrying with plain JSON mode. Details: {Body}",
                model,
                ex.ResponseBody);

            var withoutSchema = BuildInteractionPayload(drugsJson, includeSchema: false);
            return await _geminiClient.GenerateContentAsync(
                withoutSchema,
                modelOverride: model,
                attemptTimeout: InteractionAttemptTimeout,
                ct: ct);
        }
    }

    private static object BuildInteractionPayload(string drugsJson, bool includeSchema)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0.1,
            ["topP"] = 0.8,
            ["responseMimeType"] = "application/json"
        };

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

    private InteractionCheckResponseDto ParseInteractionResponse(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return FallbackInteractionResponse();
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return FallbackInteractionResponse();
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

            return new InteractionCheckResponseDto(
                OverallRisk: overallRisk,
                Interactions: interactions,
                SummaryEn: summaryEn,
                SummaryAr: summaryAr,
                Disclaimer: InteractionDisclaimer);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse Gemini drug interaction JSON.");
            return FallbackInteractionResponse();
        }
    }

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
