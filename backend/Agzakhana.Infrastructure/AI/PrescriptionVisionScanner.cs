using System.Net;
using System.Text.Json;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

internal sealed class PrescriptionVisionScanner
{
    private const string FallbackSystemPrompt =
        "You are an expert Egyptian clinical pharmacist reading handwritten or printed Egyptian medical prescriptions (English brand names + Arabic dosage instructions). " +
        "Use Arabic dosage and concentration clues to disambiguate brands and forms. Provide up to 3 plausible Egyptian brand lookalikes in alternativeGuesses when handwriting is unclear. " +
        "Ignore patient names, dates, signatures, and doctor headers. Mark unreadable lines as Low confidence instead of hallucinating.";

    private const string ScanDisclaimer =
        "AI-extracted prescription items are for convenience only and must be verified by a licensed pharmacist or physician before dispensing.";

    private static readonly Lazy<string> CachedRxSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("EgyptianRxScanner.md", FallbackSystemPrompt));

    private readonly GeminiApiClient _geminiClient;
    private readonly IDrugService _drugService;
    private readonly ILogger<PrescriptionVisionScanner> _logger;

    public PrescriptionVisionScanner(
        GeminiApiClient geminiClient,
        IDrugService drugService,
        ILogger<PrescriptionVisionScanner> logger)
    {
        _geminiClient = geminiClient;
        _drugService = drugService;
        _logger = logger;
    }

    public async Task<PrescriptionScanResponseDto> ScanAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken ct = default)
    {
        _geminiClient.EnsureApiKeyConfigured();

        using var memoryStream = new MemoryStream();
        await imageStream.CopyToAsync(memoryStream, ct);
        var base64Image = Convert.ToBase64String(memoryStream.ToArray());

        var fallbackModel = _geminiClient.FallbackModel;
        var (primaryResult, usedModel) = await _geminiClient.ExecuteWithModelFallbackAsync(
            _geminiClient.GetOrderedModels(),
            async (model, token) =>
            {
                var json = await SendScanWithGracefulFallbackAsync(base64Image, mimeType, model, token);
                return ParseScanResponse(json);
            },
            "Prescription scan",
            ct);

        var finalItems = primaryResult.Items;
        var finalNotes = primaryResult.Notes;

        var needsProFallback = !string.Equals(usedModel, fallbackModel, StringComparison.OrdinalIgnoreCase) &&
            (primaryResult.Items.Count == 0 ||
             primaryResult.Items.Any(i => i.Confidence.Equals("low", StringComparison.OrdinalIgnoreCase)));

        if (needsProFallback)
        {
            _logger.LogInformation(
                "Primary scan ({PrimaryModel}) returned {Count} item(s) with low/empty confidence; retrying with {FallbackModel}.",
                usedModel,
                primaryResult.Items.Count,
                fallbackModel);

            try
            {
                var proJson = await SendScanWithGracefulFallbackAsync(base64Image, mimeType, fallbackModel, ct);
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

        var enrichedItems = new List<ExtractedPrescriptionItemDto>(finalItems.Count);
        foreach (var item in finalItems)
        {
            var matched = await FindCatalogMatchesAsync(item, ct);
            var combinedDosage = CombineDosageLabel(item.Concentration, item.DosageForm);

            enrichedItems.Add(new ExtractedPrescriptionItemDto(
                RawText: item.RawText,
                ExtractedName: item.ExtractedName,
                Dosage: combinedDosage,
                Frequency: item.Frequency,
                Confidence: item.Confidence,
                MatchedDrugs: matched));
        }

        return new PrescriptionScanResponseDto(
            Items: enrichedItems,
            Notes: finalNotes,
            Disclaimer: ScanDisclaimer);
    }

    private async Task<string> SendScanWithGracefulFallbackAsync(
        string base64Image,
        string mimeType,
        string model,
        CancellationToken ct)
    {
        var thinkingBudget = _geminiClient.Options.ThinkingBudget;
        var payload = BuildPrescriptionScanPayload(base64Image, mimeType, thinkingBudget, includeSchema: true);

        try
        {
            return await _geminiClient.GenerateContentAsync(payload, modelOverride: model, ct: ct);
        }
        catch (GeminiApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest && thinkingBudget > 0)
        {
            _logger.LogWarning(
                "Model '{Model}' rejected scan payload with HTTP 400 (thinkingBudget={Budget}); retrying without thinkingConfig. Details: {Body}",
                model,
                thinkingBudget,
                ex.ResponseBody);

            var withoutThinking = BuildPrescriptionScanPayload(base64Image, mimeType, thinkingBudget: 0, includeSchema: true);
            try
            {
                return await _geminiClient.GenerateContentAsync(withoutThinking, modelOverride: model, ct: ct);
            }
            catch (GeminiApiException ex2) when (ex2.StatusCode == HttpStatusCode.BadRequest)
            {
                _logger.LogWarning(
                    "Model '{Model}' also rejected responseSchema with HTTP 400; retrying with plain JSON mode. Details: {Body}",
                    model,
                    ex2.ResponseBody);

                var withoutSchema = BuildPrescriptionScanPayload(base64Image, mimeType, thinkingBudget: 0, includeSchema: false);
                return await _geminiClient.GenerateContentAsync(withoutSchema, modelOverride: model, ct: ct);
            }
        }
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

    private async Task<List<DrugSearchItemDto>> FindCatalogMatchesAsync(
        RawExtractedItem item,
        CancellationToken ct)
    {
        var allHits = new List<CandidateSearchHit>();
        var primaryResults = new List<DrugSearchItemDto>();

        var name = item.ExtractedName.Trim();
        var conc = item.Concentration?.Trim();

        if (!string.IsNullOrWhiteSpace(conc) && name.Length >= 2)
        {
            var withConc = await _drugService.SearchAsync($"{name} {conc}", page: 1, pageSize: 6, ct);
            for (var i = 0; i < withConc.Items.Count; i++)
            {
                primaryResults.Add(withConc.Items[i]);
                allHits.Add(new CandidateSearchHit(withConc.Items[i], QueryPriority: 0, SearchRank: i));
            }
        }

        if (name.Length >= 2 && primaryResults.Count < 3)
        {
            var byName = await _drugService.SearchAsync(name, page: 1, pageSize: 6, ct);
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
                var byFirstWord = await _drugService.SearchAsync(firstWord, page: 1, pageSize: 6, ct);
                for (var i = 0; i < byFirstWord.Items.Count; i++)
                {
                    primaryResults.Add(byFirstWord.Items[i]);
                    allHits.Add(new CandidateSearchHit(byFirstWord.Items[i], QueryPriority: 0, SearchRank: i));
                }
            }
        }

        var hasStrongPrimary = item.Confidence.Equals("high", StringComparison.OrdinalIgnoreCase) &&
            PrescriptionCandidateRanker.HasStrongMatch(primaryResults, name, conc, item.DosageForm);

        if (!hasStrongPrimary && item.AlternativeGuesses.Count > 0)
        {
            var queried = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            var guessIndex = 0;
            foreach (var rawGuess in item.AlternativeGuesses.Take(3))
            {
                var guess = rawGuess?.Trim();
                if (string.IsNullOrWhiteSpace(guess) || guess.Length < 2 || !queried.Add(guess))
                {
                    continue;
                }

                guessIndex++;
                var guessQuery = string.IsNullOrWhiteSpace(conc) ? guess : $"{guess} {conc}";
                var guessResults = await _drugService.SearchAsync(guessQuery, page: 1, pageSize: 4, ct);
                if (guessResults.Items.Count == 0 && !string.IsNullOrWhiteSpace(conc))
                {
                    guessResults = await _drugService.SearchAsync(guess, page: 1, pageSize: 4, ct);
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

        return PrescriptionCandidateRanker.RankCandidates(
            allHits,
            item.ExtractedName,
            item.Concentration,
            item.DosageForm,
            maxResults: 3);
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
