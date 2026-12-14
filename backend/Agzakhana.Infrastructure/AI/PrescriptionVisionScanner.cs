using System.Net;
using System.Text.Json;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

public sealed class PrescriptionVisionScanner : IPrescriptionScanner
{
    private const string FallbackSystemPrompt =
        "You are an expert Egyptian clinical pharmacist reading handwritten or printed Egyptian medical prescriptions (English brand names + Arabic dosage instructions). " +
        "Use Arabic dosage and concentration clues to disambiguate brands and forms. Provide up to 3 plausible Egyptian brand lookalikes in alternativeGuesses when handwriting is unclear. " +
        "Ignore patient names, dates, signatures, and doctor headers. Mark unreadable lines as Low confidence instead of hallucinating.";

    private const string ScanDisclaimer =
        "AI-extracted prescription items are for convenience only and must be verified by a licensed pharmacist or physician before dispensing.";

    private const int VisionMaxThinkingBudget = 512;
    private const int VisionMaxOutputTokens = 1024;

    private static readonly Lazy<string> CachedRxSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("EgyptianRxScanner.md", FallbackSystemPrompt));

    private readonly GeminiApiClient _geminiClient;
    private readonly IDrugService _drugService;
    private readonly ILogger<PrescriptionVisionScanner> _logger;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IDrugImageHydrationService? _imageHydrationService;

    public PrescriptionVisionScanner(
        GeminiApiClient geminiClient,
        IDrugService drugService,
        ILogger<PrescriptionVisionScanner> logger,
        IServiceScopeFactory? scopeFactory = null,
        IDrugImageHydrationService? imageHydrationService = null)
    {
        _geminiClient = geminiClient;
        _drugService = drugService;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _imageHydrationService = imageHydrationService;
    }

    public async Task<PrescriptionScanResponseDto> ScanPrescriptionImageAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken ct = default)
    {
        _geminiClient.EnsureApiKeyConfigured();

        var initialCapacity = imageStream.CanSeek && imageStream.Length is > 0 and <= int.MaxValue
            ? (int)imageStream.Length
            : 0;
        using var memoryStream = new MemoryStream(initialCapacity);
        await imageStream.CopyToAsync(memoryStream, ct);
        var base64Image = memoryStream.TryGetBuffer(out var bufferSegment)
            ? Convert.ToBase64String(bufferSegment.AsSpan())
            : Convert.ToBase64String(memoryStream.ToArray());

        var configuredBudget = _geminiClient.Options.ThinkingBudget;
        var visionThinkingBudget = configuredBudget > 0 ? Math.Min(configuredBudget, VisionMaxThinkingBudget) : 0;

        Task<string> CallVisionModelAsync(string model, CancellationToken token) =>
            _geminiClient.GenerateJsonWithCapabilityFallbackAsync(
                (useThinking, useSchema) => BuildPrescriptionScanPayload(
                    base64Image,
                    mimeType,
                    thinkingBudget: useThinking ? visionThinkingBudget : 0,
                    includeSchema: useSchema),
                model,
                "prescription scan",
                allowThinkingFallback: visionThinkingBudget > 0,
                ct: token);

        var fallbackModel = _geminiClient.FallbackModel;
        var (primaryResult, usedModel) = await _geminiClient.ExecuteWithModelFallbackAsync(
            _geminiClient.GetOrderedModels(),
            async (model, token) =>
            {
                var json = await CallVisionModelAsync(model, token);
                return ParseScanResponse(json);
            },
            "Prescription scan",
            ct);

        var finalItems = primaryResult.Items;
        var finalNotes = primaryResult.Notes;

        var lowCount = primaryResult.Items.Count(i => i.Confidence.Equals("low", StringComparison.OrdinalIgnoreCase));
        var needsProFallback = !string.Equals(usedModel, fallbackModel, StringComparison.OrdinalIgnoreCase) &&
            primaryResult.Items.Count > 0 &&
            lowCount * 2 >= primaryResult.Items.Count;

        if (needsProFallback)
        {
            _logger.LogInformation(
                "Primary scan ({PrimaryModel}) returned {Count} item(s) with low/empty confidence; retrying with {FallbackModel}.",
                usedModel,
                primaryResult.Items.Count,
                fallbackModel);

            try
            {
                var proJson = await CallVisionModelAsync(fallbackModel, ct);
                var proResult = ParseScanResponse(proJson);
                (finalItems, finalNotes) = SelectBetterScanResult(primaryResult, proResult);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(
                    ex,
                    "Fallback scan on {FallbackModel} failed; returning primary {PrimaryModel} result.",
                    fallbackModel,
                    usedModel);
            }
        }

        List<DrugSearchItemDto>[] matchedPerItem;
        if (_scopeFactory is not null && finalItems.Count > 1)
        {
            var matchTasks = finalItems.Select(async item =>
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedDrugService = scope.ServiceProvider.GetRequiredService<IDrugService>();
                return await PrescriptionCandidateRanker.FindCatalogMatchesAsync(
                    item.ExtractedName,
                    item.Concentration,
                    item.DosageForm,
                    item.Confidence,
                    item.AlternativeGuesses,
                    scopedDrugService,
                    ct);
            });
            matchedPerItem = await Task.WhenAll(matchTasks);
        }
        else
        {
            matchedPerItem = new List<DrugSearchItemDto>[finalItems.Count];
            for (var i = 0; i < finalItems.Count; i++)
            {
                var item = finalItems[i];
                matchedPerItem[i] = await PrescriptionCandidateRanker.FindCatalogMatchesAsync(
                    item.ExtractedName,
                    item.Concentration,
                    item.DosageForm,
                    item.Confidence,
                    item.AlternativeGuesses,
                    _drugService,
                    ct);
            }
        }

        // Hydrate images once across only the final selected top-3 ranked matches
        if (_imageHydrationService is not null)
        {
            var uniqueMatches = matchedPerItem
                .SelectMany(list => list)
                .GroupBy(d => d.Id)
                .Select(g => g.First())
                .ToList();

            if (uniqueMatches.Count > 0)
            {
                try
                {
                    await _imageHydrationService.HydrateMissingImagesAsync(uniqueMatches, ct);
                    var hydratedById = uniqueMatches.ToDictionary(d => d.Id, d => d.ImageUrl);
                    for (var i = 0; i < matchedPerItem.Length; i++)
                    {
                        var list = matchedPerItem[i];
                        for (var j = 0; j < list.Count; j++)
                        {
                            if (hydratedById.TryGetValue(list[j].Id, out var img) && !string.IsNullOrWhiteSpace(img))
                            {
                                list[j] = list[j] with { ImageUrl = img };
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Image hydration is best-effort
                }
            }
        }

        var enrichedItems = new List<ExtractedPrescriptionItemDto>(finalItems.Count);
        for (var i = 0; i < finalItems.Count; i++)
        {
            var item = finalItems[i];
            var combinedDosage = CombineDosageLabel(item.Concentration, item.DosageForm);

            enrichedItems.Add(new ExtractedPrescriptionItemDto(
                RawText: item.RawText,
                ExtractedName: item.ExtractedName,
                Dosage: combinedDosage,
                Frequency: item.Frequency,
                Confidence: item.Confidence,
                MatchedDrugs: matchedPerItem[i]));
        }

        return new PrescriptionScanResponseDto(
            Items: enrichedItems,
            Notes: finalNotes,
            Disclaimer: ScanDisclaimer);
    }

    private static object BuildPrescriptionScanPayload(
        string base64Image,
        string mimeType,
        int thinkingBudget,
        bool includeSchema = true)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0.1,
            ["topP"] = 0.8,
            ["maxOutputTokens"] = VisionMaxOutputTokens,
            ["responseMimeType"] = "application/json"
        };

        if (includeSchema)
        {
            generationConfig["responseSchema"] = new
            {
                type = "OBJECT",
                properties = new
                {
                    items = new
                    {
                        type = "ARRAY",
                        items = new
                        {
                            type = "OBJECT",
                            properties = new
                            {
                                rawText = new { type = "STRING" },
                                extractedName = new { type = "STRING" },
                                alternativeGuesses = new
                                {
                                    type = "ARRAY",
                                    items = new { type = "STRING" }
                                },
                                concentration = new { type = "STRING", nullable = true },
                                dosageForm = new { type = "STRING", nullable = true },
                                frequency = new { type = "STRING", nullable = true },
                                confidence = new
                                {
                                    type = "STRING",
                                    @enum = new[] { "High", "Medium", "Low" }
                                }
                            },
                            required = new[] { "rawText", "extractedName", "alternativeGuesses", "confidence" }
                        }
                    },
                    notes = new { type = "STRING", nullable = true }
                },
                required = new[] { "items" }
            };
        }

        if (thinkingBudget > 0)
        {
            generationConfig["thinkingConfig"] = new { thinkingBudget };
        }

        return new
        {
            systemInstruction = new
            {
                parts = new[]
                {
                    new { text = CachedRxSystemPrompt.Value }
                }
            },
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = "Analyze this Egyptian prescription image and extract all prescribed medications strictly according to the system instructions and JSON schema." },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = mimeType,
                                data = base64Image
                            }
                        }
                    }
                }
            },
            generationConfig
        };
    }

    private static (List<RawExtractedItem> Items, string? Notes) SelectBetterScanResult(
        (List<RawExtractedItem> Items, string? Notes) primary,
        (List<RawExtractedItem> Items, string? Notes) fallback)
    {
        if (fallback.Items.Count == 0)
        {
            return primary;
        }

        if (primary.Items.Count == 0)
        {
            return fallback;
        }

        static int ConfidenceScore(List<RawExtractedItem> list) =>
            list.Sum(i => i.Confidence switch
            {
                "high" => 3,
                "medium" => 2,
                _ => 1
            });

        return ConfidenceScore(fallback.Items) >= ConfidenceScore(primary.Items)
            ? fallback
            : primary;
    }

    private static string? CombineDosageLabel(string? concentration, string? dosageForm)
    {
        var hasConc = !string.IsNullOrWhiteSpace(concentration);
        var hasForm = !string.IsNullOrWhiteSpace(dosageForm);
        if (hasConc && hasForm)
        {
            return $"{concentration!.Trim()} • {dosageForm!.Trim()}";
        }
        return hasConc ? concentration!.Trim() : hasForm ? dosageForm!.Trim() : null;
    }

    private (List<RawExtractedItem> Items, string? Notes) ParseScanResponse(string rawJson)
    {
        var items = new List<RawExtractedItem>();
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return (items, "No readable text was returned by the AI model.");
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (items, "Unexpected AI response format.");
            }

            var notes = GeminiApiClient.GetOptionalString(root, "notes");

            if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in itemsEl.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var extractedName = GeminiApiClient.GetOptionalString(el, "extractedName");
                    var rawText = GeminiApiClient.GetOptionalString(el, "rawText") ?? extractedName;
                    if (string.IsNullOrWhiteSpace(extractedName))
                    {
                        continue;
                    }

                    var concentration = GeminiApiClient.GetOptionalString(el, "concentration")
                        ?? GeminiApiClient.GetOptionalString(el, "dosage");
                    var dosageForm = GeminiApiClient.GetOptionalString(el, "dosageForm");
                    var frequency = GeminiApiClient.GetOptionalString(el, "frequency");
                    var confidence = NormalizeConfidence(GeminiApiClient.GetOptionalString(el, "confidence"));
                    var alternativeGuesses = GeminiApiClient.GetOptionalStringList(el, "alternativeGuesses");

                    items.Add(new RawExtractedItem(
                        rawText ?? extractedName,
                        extractedName,
                        alternativeGuesses,
                        concentration,
                        dosageForm,
                        frequency,
                        confidence));
                }
            }

            return (items, notes);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse Gemini prescription scan JSON.");
            return (items, "Could not parse prescription details cleanly. Please try a clearer photo.");
        }
    }

    private static string NormalizeConfidence(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "low" => "low",
        _ => "medium"
    };

    private sealed record RawExtractedItem(
        string RawText,
        string ExtractedName,
        IReadOnlyList<string> AlternativeGuesses,
        string? Concentration,
        string? DosageForm,
        string? Frequency,
        string Confidence);
}
