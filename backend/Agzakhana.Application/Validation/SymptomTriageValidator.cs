using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Application.Validation;

public sealed record SymptomTriageValidationResult(
    bool IsValid,
    string? ErrorMessage,
    SymptomTriageRequestDto? NormalizedRequest);

public static class SymptomTriageValidator
{
    public const int MinSymptomsLength = 5;
    public const int MaxSymptomsLength = 500;
    public const int MinAge = 0;
    public const int MaxAge = 120;
    public const int MaxAssociatedSymptoms = 12;
    public const int MaxAssociatedSymptomLength = 60;
    public const int MinFollowUpRound = 0;
    public const int MaxFollowUpRound = 2;
    public const int MaxFollowUpAnswers = 10;
    public const int MaxQuestionIdLength = 64;
    public const int MaxQuestionTextLength = 300;
    public const int MaxSelectedAnswerLength = 200;
    public const int MaxAdditionalNoteLength = 250;
    public const int MaxSelectedSymptomIds = 15;
    public const int MaxCurrentDrugIds = 15;

    private static readonly HashSet<string> AllowedOnsets = new(StringComparer.Ordinal)
    {
        "sudden", "gradual"
    };

    private static readonly HashSet<string> AllowedDurations = new(StringComparer.Ordinal)
    {
        "less_than_24h", "few_days", "week_or_more", "chronic"
    };

    private static readonly HashSet<string> AllowedSeverities = new(StringComparer.Ordinal)
    {
        "mild", "moderate", "severe"
    };

    public static SymptomTriageValidationResult Validate(SymptomTriageRequestDto? request)
    {
        if (request is null)
        {
            return Fail("Symptoms description is required.");
        }

        if (!TryNormalizeIdList(request.SelectedSymptomIds, MaxSelectedSymptomIds, "SelectedSymptomIds", out var normalizedSymptomIds, out var symptomIdsError))
        {
            return Fail(symptomIdsError!);
        }

        if (!TryNormalizeIdList(request.CurrentDrugIds, MaxCurrentDrugIds, "CurrentDrugIds", out var normalizedDrugIds, out var drugIdsError))
        {
            return Fail(drugIdsError!);
        }

        var hasSelectedSymptoms = normalizedSymptomIds is { Count: > 0 };
        var trimmedSymptoms = request.Symptoms?.Trim() ?? string.Empty;

        if (!hasSelectedSymptoms)
        {
            if (string.IsNullOrWhiteSpace(trimmedSymptoms))
            {
                return Fail("Symptoms description is required.");
            }

            if (trimmedSymptoms.Length < MinSymptomsLength)
            {
                return Fail($"Symptoms description must be at least {MinSymptomsLength} characters.");
            }
        }

        if (trimmedSymptoms.Length > MaxSymptomsLength)
        {
            return Fail($"Symptoms description must not exceed {MaxSymptomsLength} characters.");
        }

        if (request.Age.HasValue && (request.Age.Value < MinAge || request.Age.Value > MaxAge))
        {
            return Fail($"Age must be between {MinAge} and {MaxAge}.");
        }

        string? normalizedGender = null;
        if (!string.IsNullOrWhiteSpace(request.Gender))
        {
            var candidate = request.Gender.Trim().ToLowerInvariant();
            if (candidate is not ("male" or "female"))
            {
                return Fail("Gender must be 'male', 'female', or omitted.");
            }

            normalizedGender = candidate;
        }

        if (!TryNormalizeEnum(request.Onset, AllowedOnsets, "Onset must be 'sudden', 'gradual', or omitted.", out var normalizedOnset, out var onsetError))
        {
            return Fail(onsetError!);
        }

        if (!TryNormalizeEnum(request.Duration, AllowedDurations, "Duration must be 'less_than_24h', 'few_days', 'week_or_more', 'chronic', or omitted.", out var normalizedDuration, out var durationError))
        {
            return Fail(durationError!);
        }

        if (!TryNormalizeEnum(request.Severity, AllowedSeverities, "Severity must be 'mild', 'moderate', 'severe', or omitted.", out var normalizedSeverity, out var severityError))
        {
            return Fail(severityError!);
        }

        IReadOnlyList<string>? normalizedAssociated = null;
        if (request.AssociatedSymptoms is not null)
        {
            if (request.AssociatedSymptoms.Count > MaxAssociatedSymptoms)
            {
                return Fail($"AssociatedSymptoms must not contain more than {MaxAssociatedSymptoms} items.");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>(request.AssociatedSymptoms.Count);
            foreach (var rawItem in request.AssociatedSymptoms)
            {
                if (string.IsNullOrWhiteSpace(rawItem))
                {
                    continue;
                }

                var trimmedItem = rawItem.Trim().ToLowerInvariant();
                if (trimmedItem.Length > MaxAssociatedSymptomLength)
                {
                    return Fail($"Each associated symptom must not exceed {MaxAssociatedSymptomLength} characters.");
                }

                if (seen.Add(trimmedItem))
                {
                    list.Add(trimmedItem);
                }
            }

            normalizedAssociated = list.Count > 0 ? list : null;
        }

        if (request.FollowUpRound < MinFollowUpRound || request.FollowUpRound > MaxFollowUpRound)
        {
            return Fail($"FollowUpRound must be between {MinFollowUpRound} and {MaxFollowUpRound}.");
        }

        IReadOnlyList<FollowUpAnswerDto>? normalizedAnswers = null;
        if (request.FollowUpAnswers is not null)
        {
            if (request.FollowUpAnswers.Count > MaxFollowUpAnswers)
            {
                return Fail($"FollowUpAnswers must not contain more than {MaxFollowUpAnswers} items.");
            }

            var answerList = new List<FollowUpAnswerDto>(request.FollowUpAnswers.Count);
            foreach (var answer in request.FollowUpAnswers)
            {
                if (answer is null)
                {
                    return Fail("FollowUpAnswers cannot contain null entries.");
                }

                if (string.IsNullOrWhiteSpace(answer.QuestionId))
                {
                    return Fail("Each follow-up answer must include a valid QuestionId.");
                }

                var qId = answer.QuestionId.Trim();
                if (qId.Length > MaxQuestionIdLength)
                {
                    return Fail($"QuestionId must not exceed {MaxQuestionIdLength} characters.");
                }

                if (string.IsNullOrWhiteSpace(answer.QuestionText))
                {
                    return Fail("Each follow-up answer must include QuestionText.");
                }

                var qText = answer.QuestionText.Trim();
                if (qText.Length > MaxQuestionTextLength)
                {
                    return Fail($"QuestionText must not exceed {MaxQuestionTextLength} characters.");
                }

                if (string.IsNullOrWhiteSpace(answer.SelectedAnswer))
                {
                    return Fail("Each follow-up answer must include SelectedAnswer.");
                }

                var selected = answer.SelectedAnswer.Trim();
                if (selected.Length > MaxSelectedAnswerLength)
                {
                    return Fail($"SelectedAnswer must not exceed {MaxSelectedAnswerLength} characters.");
                }

                string? note = null;
                if (!string.IsNullOrWhiteSpace(answer.AdditionalNote))
                {
                    note = answer.AdditionalNote.Trim();
                    if (note.Length > MaxAdditionalNoteLength)
                    {
                        return Fail($"AdditionalNote must not exceed {MaxAdditionalNoteLength} characters.");
                    }
                }

                answerList.Add(new FollowUpAnswerDto(qId, qText, selected, note));
            }

            normalizedAnswers = answerList.Count > 0 ? answerList : null;
        }

        return new SymptomTriageValidationResult(
            true,
            null,
            new SymptomTriageRequestDto(
                trimmedSymptoms,
                request.Age,
                normalizedGender,
                normalizedOnset,
                normalizedDuration,
                normalizedSeverity,
                normalizedAssociated,
                request.FollowUpRound,
                normalizedAnswers,
                request.ForceFinalResult,
                normalizedSymptomIds,
                normalizedDrugIds));
    }

    private static bool TryNormalizeIdList(
        IReadOnlyList<int>? rawIds,
        int maxCount,
        string fieldName,
        out IReadOnlyList<int>? normalized,
        out string? error)
    {
        if (rawIds is null || rawIds.Count == 0)
        {
            normalized = null;
            error = null;
            return true;
        }

        if (rawIds.Count > maxCount)
        {
            normalized = null;
            error = $"{fieldName} must not contain more than {maxCount} items.";
            return false;
        }

        var seen = new HashSet<int>();
        var list = new List<int>(rawIds.Count);
        foreach (var id in rawIds)
        {
            if (id <= 0)
            {
                normalized = null;
                error = $"All {fieldName} entries must be positive integers.";
                return false;
            }

            if (seen.Add(id))
            {
                list.Add(id);
            }
        }

        normalized = list;
        error = null;
        return true;
    }

    private static bool TryNormalizeEnum(
        string? raw,
        HashSet<string> allowed,
        string errorMessage,
        out string? normalized,
        out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            error = null;
            return true;
        }

        var candidate = raw.Trim().ToLowerInvariant();
        if (!allowed.Contains(candidate))
        {
            normalized = null;
            error = errorMessage;
            return false;
        }

        normalized = candidate;
        error = null;
        return true;
    }

    private static SymptomTriageValidationResult Fail(string message) =>
        new(false, message, null);
}
