using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Exceptions;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.AI;

public sealed class SymptomSpecialtyTriageHandler : ISymptomTriageService
{
    internal const int MaxFollowUpRounds = SymptomTriagePromptBuilder.MaxFollowUpRounds;
    internal const string TriageDisclaimerEn = SymptomTriagePromptBuilder.TriageDisclaimerEn;
    internal const string TriageDisclaimerAr = SymptomTriagePromptBuilder.TriageDisclaimerAr;

    private static readonly TimeSpan TriageCacheDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan TriageAttemptTimeout = TimeSpan.FromSeconds(28);

    private readonly GeminiApiClient _geminiClient;
    private readonly ISymptomRepository _symptomRepository;
    private readonly IBoundedMemoryCache _cache;
    private readonly ILogger<SymptomSpecialtyTriageHandler> _logger;

    public SymptomSpecialtyTriageHandler(
        GeminiApiClient geminiClient,
        ISymptomRepository symptomRepository,
        IBoundedMemoryCache cache,
        ILogger<SymptomSpecialtyTriageHandler> logger)
    {
        _geminiClient = geminiClient;
        _symptomRepository = symptomRepository;
        _cache = cache;
        _logger = logger;
    }

    public async Task<SymptomTriageResponseDto> SuggestSpecialtyAsync(
        SymptomTriageRequestDto request,
        CancellationToken ct = default)
    {
        var cacheKey = BuildCacheKey(request);
        if (_cache.TryGetValue(cacheKey, out SymptomTriageResponseDto? cached) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<Symptom> resolvedSymptoms = request.SelectedSymptomIds is { Count: > 0 }
            ? await _symptomRepository.GetByIdsAsync(request.SelectedSymptomIds, ct)
            : Array.Empty<Symptom>();

        IReadOnlyList<DrugSideEffectAlertDto> sideEffectAlerts =
            request.SelectedSymptomIds is { Count: > 0 } && request.CurrentDrugIds is { Count: > 0 }
                ? await _symptomRepository.FindDrugSideEffectAlertsAsync(
                    request.CurrentDrugIds,
                    request.SelectedSymptomIds,
                    ct)
                : Array.Empty<DrugSideEffectAlertDto>();

        var redFlag = SymptomRedFlagAnalyzer.Analyze(request, resolvedSymptoms);
        var currentRound = Math.Clamp(request.FollowUpRound, 0, MaxFollowUpRounds);

        // Local-first P0: deterministic red-flag emergencies never wait for or spend Gemini tokens.
        if (redFlag.IsEmergency)
        {
            var emergencyResponse = SymptomTriagePromptBuilder.BuildDeterministicEmergencyResponse(
                redFlag, currentRound, sideEffectAlerts);
            _cache.Set(cacheKey, emergencyResponse, TriageCacheDuration);
            return emergencyResponse;
        }

        // Local-first: unambiguous chip-only presentations resolve from the Symptom Knowledge Graph.
        if (TryResolveLocalSingleSpecialty(request, resolvedSymptoms, sideEffectAlerts, currentRound, out var localResponse))
        {
            _cache.Set(cacheKey, localResponse!, TriageCacheDuration);
            return localResponse!;
        }

        var allowFollowUp = !request.ForceFinalResult && currentRound < MaxFollowUpRounds;

        _geminiClient.EnsureApiKeyConfigured();

        var userPayload = SymptomTriagePromptBuilder.SerializeUserPayload(
            request, resolvedSymptoms, sideEffectAlerts, currentRound, allowFollowUp);

        (SymptomTriageResponseDto Response, bool IsFallback) aiOutcome = default;
        Exception? lastError = null;
        try
        {
            (aiOutcome, _) = await _geminiClient.ExecuteWithModelFallbackAsync(
                _geminiClient.GetOrderedTextModels(),
                async (model, token) =>
                {
                    var rawJson = await _geminiClient.GenerateJsonWithCapabilityFallbackAsync(
                        (useThinking, useSchema) => SymptomTriagePromptBuilder.BuildRequestBody(
                            userPayload,
                            thinkingBudget: useThinking ? SymptomTriagePromptBuilder.TriageThinkingBudget : 0,
                            includeSchema: useSchema),
                        model,
                        "triage",
                        attemptTimeout: TriageAttemptTimeout,
                        ct: token);
                    var ok = SymptomTriageResponseParser.TryParse(rawJson, out var parsed);
                    return (parsed, !ok);
                },
                "Symptom specialty triage",
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            lastError = ex;
        }

        if (aiOutcome.Response is null)
        {
            throw lastError as UpstreamServiceException
                ?? new UpstreamServiceException("Could not complete symptom triage right now. Please try again.", lastError);
        }

        var finalResponse = FinalizeResponse(aiOutcome.Response, request, redFlag, sideEffectAlerts);
        if (!aiOutcome.IsFallback)
        {
            _cache.Set(cacheKey, finalResponse, TriageCacheDuration);
        }

        return finalResponse;
    }

    internal static SymptomTriageResponseDto ParseTriageResponse(string rawJson)
    {
        SymptomTriageResponseParser.TryParse(rawJson, out var parsed);
        return parsed;
    }

    internal static bool TryResolveLocalSingleSpecialty(
        SymptomTriageRequestDto request,
        IReadOnlyList<Symptom> resolvedSymptoms,
        IReadOnlyList<DrugSideEffectAlertDto> sideEffectAlerts,
        int currentRound,
        out SymptomTriageResponseDto? response)
    {
        response = null;
        if (!string.IsNullOrWhiteSpace(request.Symptoms) ||
            resolvedSymptoms.Count == 0 ||
            sideEffectAlerts.Count > 0 ||
            currentRound > 0 ||
            request.FollowUpAnswers is { Count: > 0 })
        {
            return false;
        }

        (string En, string Ar)? resolvedSpecialty = null;
        foreach (var symptom in resolvedSymptoms)
        {
            var mapped = MapSymptomToUnambiguousSpecialty(symptom, request.Age);
            if (mapped is null)
            {
                return false;
            }

            if (resolvedSpecialty is null)
            {
                resolvedSpecialty = mapped;
            }
            else if (!string.Equals(resolvedSpecialty.Value.En, mapped.Value.En, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (resolvedSpecialty is null)
        {
            return false;
        }

        var urgency = string.Equals(request.Severity, "severe", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(request.Onset, "sudden", StringComparison.OrdinalIgnoreCase)
            ? "soon"
            : "routine";

        var symptomNamesEn = string.Join(", ", resolvedSymptoms.Select(s => s.NameEn));
        var symptomNamesAr = string.Join("، ", resolvedSymptoms.Select(s => s.NameAr));

        response = new SymptomTriageResponseDto(
            UrgencyLevel: urgency,
            PrimarySpecialtyEn: resolvedSpecialty.Value.En,
            PrimarySpecialtyAr: resolvedSpecialty.Value.Ar,
            SecondarySpecialtyEn: null,
            SecondarySpecialtyAr: null,
            ReasoningEn: $"The selected symptom(s) ({symptomNamesEn}) fall directly within {resolvedSpecialty.Value.En}, making this clinic the most appropriate starting point for focused clinical evaluation.",
            ReasoningAr: $"الأعراض المختارة ({symptomNamesAr}) تندرج بشكل مباشر ضمن اختصاص {resolvedSpecialty.Value.Ar}، مما يجعل هذه العيادة نقطة البداية الأنسب للفحص والتقييم الطبي.",
            RedFlagWarningEn: null,
            RedFlagWarningAr: null,
            QuestionsForDoctorEn: SymptomTriagePromptBuilder.FallbackQuestionsEn,
            QuestionsForDoctorAr: SymptomTriagePromptBuilder.FallbackQuestionsAr,
            DisclaimerEn: TriageDisclaimerEn,
            DisclaimerAr: TriageDisclaimerAr,
            EmergencyOverrideApplied: false,
            NeedsFollowUp: false,
            CurrentRound: currentRound,
            MaxRounds: MaxFollowUpRounds,
            FollowUpQuestions: Array.Empty<FollowUpQuestionDto>(),
            ConfidenceLevel: "high",
            PossibleConsiderationsEn: SymptomTriagePromptBuilder.FallbackConsiderationsEn,
            PossibleConsiderationsAr: SymptomTriagePromptBuilder.FallbackConsiderationsAr,
            MatchedRiskRuleEn: null,
            MatchedRiskRuleAr: null,
            DrugSideEffectAlerts: sideEffectAlerts);
        return true;
    }

    internal static SymptomTriageResponseDto FinalizeResponse(
        SymptomTriageResponseDto parsed,
        SymptomTriageRequestDto request,
        SymptomRedFlagResult redFlag,
        IReadOnlyList<DrugSideEffectAlertDto>? sideEffectAlerts = null)
    {
        var alerts = sideEffectAlerts ?? Array.Empty<DrugSideEffectAlertDto>();
        var currentRound = Math.Clamp(request.FollowUpRound, 0, MaxFollowUpRounds);
        var allowFollowUp = !request.ForceFinalResult &&
            currentRound < MaxFollowUpRounds &&
            !redFlag.IsEmergency &&
            !string.Equals(parsed.UrgencyLevel, "emergency", StringComparison.OrdinalIgnoreCase);

        IReadOnlyList<FollowUpQuestionDto> finalQuestions;
        bool needsFollowUp;

        if (!allowFollowUp || !parsed.NeedsFollowUp || parsed.FollowUpQuestions.Count == 0)
        {
            needsFollowUp = false;
            finalQuestions = Array.Empty<FollowUpQuestionDto>();
        }
        else
        {
            needsFollowUp = true;
            var maxForRound = currentRound == 0 ? 3 : 2;
            finalQuestions = parsed.FollowUpQuestions
                .Take(maxForRound)
                .Select(SymptomTriageResponseParser.EnsureNotSureOption)
                .ToList();
        }

        var urgency = parsed.UrgencyLevel;
        if (string.Equals(urgency, "routine", StringComparison.OrdinalIgnoreCase) &&
            alerts.Any(a => string.Equals(a.Severity, nameof(SideEffectSeverity.Serious), StringComparison.OrdinalIgnoreCase)))
        {
            urgency = "soon";
        }

        var updated = parsed with
        {
            UrgencyLevel = urgency,
            NeedsFollowUp = needsFollowUp,
            CurrentRound = currentRound,
            MaxRounds = MaxFollowUpRounds,
            FollowUpQuestions = finalQuestions,
            DrugSideEffectAlerts = alerts
        };

        return SymptomRedFlagAnalyzer.ApplyOverride(updated, redFlag);
    }

    internal static string BuildCacheKey(SymptomTriageRequestDto request)
    {
        var normalizedSymptoms = ArabicTextNormalizer.Normalize(request.Symptoms).ToLowerInvariant();
        var associatedPart = request.AssociatedSymptoms is { Count: > 0 }
            ? string.Join(',', request.AssociatedSymptoms
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal))
            : "none";
        var selectedSymptomIds = request.SelectedSymptomIds is { Count: > 0 }
            ? request.SelectedSymptomIds.Distinct().OrderBy(id => id).ToArray()
            : Array.Empty<int>();
        var currentDrugIds = request.CurrentDrugIds is { Count: > 0 }
            ? request.CurrentDrugIds.Distinct().OrderBy(id => id).ToArray()
            : Array.Empty<int>();
        var canonicalAnswers = request.FollowUpAnswers is { Count: > 0 }
            ? request.FollowUpAnswers
                .OrderBy(a => a.QuestionId, StringComparer.OrdinalIgnoreCase)
                .Select(a => new
                {
                    id = a.QuestionId.Trim().ToLowerInvariant(),
                    ans = ArabicTextNormalizer.Normalize(a.SelectedAnswer).ToLowerInvariant(),
                    note = string.IsNullOrWhiteSpace(a.AdditionalNote)
                        ? null
                        : ArabicTextNormalizer.Normalize(a.AdditionalNote).ToLowerInvariant()
                })
                .ToArray()
            : null;

        var canonical = JsonSerializer.Serialize(new
        {
            symptoms = normalizedSymptoms,
            selectedSymptomIds,
            currentDrugIds,
            age = request.Age,
            gender = string.IsNullOrWhiteSpace(request.Gender) ? null : request.Gender.Trim().ToLowerInvariant(),
            onset = string.IsNullOrWhiteSpace(request.Onset) ? null : request.Onset.Trim().ToLowerInvariant(),
            duration = string.IsNullOrWhiteSpace(request.Duration) ? null : request.Duration.Trim().ToLowerInvariant(),
            severity = string.IsNullOrWhiteSpace(request.Severity) ? null : request.Severity.Trim().ToLowerInvariant(),
            associated = associatedPart,
            round = request.FollowUpRound,
            forceFinal = request.ForceFinalResult,
            answers = canonicalAnswers
        }, SymptomTriagePromptBuilder.CompactJsonOptions);

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return $"ai:triage:v4:{Convert.ToHexString(hashBytes)}";
    }

    private static (string En, string Ar)? MapSymptomToUnambiguousSpecialty(Symptom symptom, int? age)
    {
        var code = symptom.Code.Trim().ToLowerInvariant();
        if (code is "toothache" or "gum_swelling")
        {
            return ("Dentistry", "أسنان");
        }

        if (code is "irregular_menstruation" or "vaginal_bleeding" or "vaginal_itching" or "pelvic_pain")
        {
            return ("OB-GYN", "نساء وتوليد");
        }

        if (age is < 14 && symptom.BodySystem is not ("Ophthalmic" or "Dermatological" or "ENT"))
        {
            return ("Pediatrics", "أطفال");
        }

        return symptom.BodySystem switch
        {
            "Ophthalmic" => ("Ophthalmology", "رمد"),
            "Dermatological" => ("Dermatology", "جلدية"),
            "Musculoskeletal" => ("Orthopedics", "عظام"),
            "Psychiatric" => ("Psychiatry", "نفسية وعصبية"),
            "ENT" => ("ENT", "أنف وأذن وحنجرة"),
            "Gastrointestinal" => ("Gastroenterology", "جهاز هضمي وكبد"),
            "Endocrine" => ("Endocrinology", "غدد صماء وسكر"),
            "Genitourinary" => ("Urology", "مسالك بولية"),
            _ => null
        };
    }
}
