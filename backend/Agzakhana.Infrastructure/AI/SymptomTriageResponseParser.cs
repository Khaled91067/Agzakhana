using System.Text.Json;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Infrastructure.AI;

internal static class SymptomTriageResponseParser
{
    public static bool TryParse(string rawJson, out SymptomTriageResponseDto result)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            result = SymptomTriagePromptBuilder.BuildFallbackTriageResponse();
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                result = SymptomTriagePromptBuilder.BuildFallbackTriageResponse();
                return false;
            }

            var urgencyLevel = NormalizeUrgency(GeminiApiClient.GetOptionalString(root, "urgencyLevel"));
            var primaryEn = GeminiApiClient.GetOptionalString(root, "primarySpecialtyEn") ?? "Internal Medicine";
            var primaryAr = GeminiApiClient.GetOptionalString(root, "primarySpecialtyAr") ?? "باطنة";

            var secondaryEn = GeminiApiClient.GetOptionalString(root, "secondarySpecialtyEn");
            var secondaryAr = GeminiApiClient.GetOptionalString(root, "secondarySpecialtyAr");
            if (string.IsNullOrWhiteSpace(secondaryEn) || string.IsNullOrWhiteSpace(secondaryAr))
            {
                secondaryEn = null;
                secondaryAr = null;
            }

            var reasoningEn = GeminiApiClient.GetOptionalString(root, "reasoningEn")
                ?? "A specialist in this clinic can properly evaluate these symptoms through a focused clinical examination.";
            var reasoningAr = GeminiApiClient.GetOptionalString(root, "reasoningAr")
                ?? "الطبيب المختص في هذا التخصص هو الأنسب لتقييم هذه الأعراض وإجراء الفحص السريري اللازم.";

            var redFlagEn = GeminiApiClient.GetOptionalString(root, "redFlagWarningEn");
            var redFlagAr = GeminiApiClient.GetOptionalString(root, "redFlagWarningAr");
            if (urgencyLevel == "emergency")
            {
                redFlagEn ??= SymptomRedFlagAnalyzer.DefaultEmergencyWarningEn;
                redFlagAr ??= SymptomRedFlagAnalyzer.DefaultEmergencyWarningAr;
            }

            var questionsEn = GeminiApiClient.GetOptionalStringList(root, "questionsForDoctorEn").Take(3).ToList();
            if (questionsEn.Count == 0)
            {
                questionsEn = [.. SymptomTriagePromptBuilder.FallbackQuestionsEn];
            }

            var questionsAr = GeminiApiClient.GetOptionalStringList(root, "questionsForDoctorAr").Take(3).ToList();
            if (questionsAr.Count == 0)
            {
                questionsAr = [.. SymptomTriagePromptBuilder.FallbackQuestionsAr];
            }

            var needsFollowUp = root.TryGetProperty("needsFollowUp", out var followUpEl) &&
                followUpEl.ValueKind == JsonValueKind.True;

            var followUpQuestions = ParseFollowUpQuestions(root);
            if (followUpQuestions.Count == 0)
            {
                needsFollowUp = false;
            }

            var confidenceLevel = NormalizeConfidence(GeminiApiClient.GetOptionalString(root, "confidenceLevel"));

            var considerationsEn = GeminiApiClient.GetOptionalStringList(root, "possibleConsiderationsEn").Take(3).ToList();
            if (considerationsEn.Count == 0)
            {
                considerationsEn = [.. SymptomTriagePromptBuilder.FallbackConsiderationsEn];
            }

            var considerationsAr = GeminiApiClient.GetOptionalStringList(root, "possibleConsiderationsAr").Take(3).ToList();
            if (considerationsAr.Count == 0)
            {
                considerationsAr = [.. SymptomTriagePromptBuilder.FallbackConsiderationsAr];
            }

            result = new SymptomTriageResponseDto(
                UrgencyLevel: urgencyLevel,
                PrimarySpecialtyEn: primaryEn,
                PrimarySpecialtyAr: primaryAr,
                SecondarySpecialtyEn: secondaryEn,
                SecondarySpecialtyAr: secondaryAr,
                ReasoningEn: reasoningEn,
                ReasoningAr: reasoningAr,
                RedFlagWarningEn: redFlagEn,
                RedFlagWarningAr: redFlagAr,
                QuestionsForDoctorEn: questionsEn,
                QuestionsForDoctorAr: questionsAr,
                DisclaimerEn: SymptomTriagePromptBuilder.TriageDisclaimerEn,
                DisclaimerAr: SymptomTriagePromptBuilder.TriageDisclaimerAr,
                EmergencyOverrideApplied: false,
                NeedsFollowUp: needsFollowUp,
                CurrentRound: 0,
                MaxRounds: SymptomTriagePromptBuilder.MaxFollowUpRounds,
                FollowUpQuestions: followUpQuestions,
                ConfidenceLevel: confidenceLevel,
                PossibleConsiderationsEn: considerationsEn,
                PossibleConsiderationsAr: considerationsAr,
                MatchedRiskRuleEn: null,
                MatchedRiskRuleAr: null,
                DrugSideEffectAlerts: Array.Empty<DrugSideEffectAlertDto>());
            return true;
        }
        catch (JsonException)
        {
            result = SymptomTriagePromptBuilder.BuildFallbackTriageResponse();
            return false;
        }
    }

    public static FollowUpQuestionDto EnsureNotSureOption(FollowUpQuestionDto question)
    {
        var optionsEn = question.OptionsEn.Where(o => !string.IsNullOrWhiteSpace(o)).Take(4).ToList();
        var optionsAr = question.OptionsAr.Where(o => !string.IsNullOrWhiteSpace(o)).Take(4).ToList();

        if (!optionsEn.Any(o => string.Equals(o.Trim(), "Not sure", StringComparison.OrdinalIgnoreCase)))
        {
            if (optionsEn.Count >= 4)
            {
                optionsEn[3] = "Not sure";
            }
            else
            {
                optionsEn.Add("Not sure");
            }
        }

        if (!optionsAr.Any(o => o.Trim().Contains("مش متأكد", StringComparison.Ordinal)))
        {
            if (optionsAr.Count >= 4)
            {
                optionsAr[3] = "مش متأكد";
            }
            else
            {
                optionsAr.Add("مش متأكد");
            }
        }

        return question with
        {
            OptionsEn = optionsEn,
            OptionsAr = optionsAr
        };
    }

    private static List<FollowUpQuestionDto> ParseFollowUpQuestions(JsonElement root)
    {
        var questions = new List<FollowUpQuestionDto>();
        if (!root.TryGetProperty("followUpQuestions", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return questions;
        }

        var index = 1;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var qEn = GeminiApiClient.GetOptionalString(item, "questionEn");
            var qAr = GeminiApiClient.GetOptionalString(item, "questionAr");
            if (string.IsNullOrWhiteSpace(qEn) && string.IsNullOrWhiteSpace(qAr))
            {
                continue;
            }

            var id = GeminiApiClient.GetOptionalString(item, "id") ?? $"q_{index}";
            var optionsEn = GeminiApiClient.GetOptionalStringList(item, "optionsEn");
            var optionsAr = GeminiApiClient.GetOptionalStringList(item, "optionsAr");

            questions.Add(EnsureNotSureOption(new FollowUpQuestionDto(
                Id: id,
                QuestionEn: qEn ?? qAr!,
                QuestionAr: qAr ?? qEn!,
                OptionsEn: optionsEn,
                OptionsAr: optionsAr)));
            index++;
        }

        return questions;
    }

    private static string NormalizeUrgency(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "emergency" => "emergency",
        "routine" => "routine",
        "soon" => "soon",
        _ => "soon"
    };

    private static string NormalizeConfidence(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "low" => "low",
        "medium" => "medium",
        _ => "medium"
    };
}
