namespace Agzakhana.Application.DTOs.AI;

public record FollowUpAnswerDto(
    string QuestionId,
    string QuestionText,
    string SelectedAnswer,
    string? AdditionalNote = null);

public record FollowUpQuestionDto(
    string Id,
    string QuestionEn,
    string QuestionAr,
    IReadOnlyList<string> OptionsEn,
    IReadOnlyList<string> OptionsAr);

public record DrugSideEffectAlertDto(
    int DrugId,
    string DrugNameEn,
    string DrugNameAr,
    string ActiveIngredientName,
    int SymptomId,
    string SymptomCode,
    string SymptomNameEn,
    string SymptomNameAr,
    string Severity);

public record SymptomTriageRequestDto(
    string Symptoms,
    int? Age,
    string? Gender,
    string? Onset = null,
    string? Duration = null,
    string? Severity = null,
    IReadOnlyList<string>? AssociatedSymptoms = null,
    int FollowUpRound = 0,
    IReadOnlyList<FollowUpAnswerDto>? FollowUpAnswers = null,
    bool ForceFinalResult = false,
    IReadOnlyList<int>? SelectedSymptomIds = null,
    IReadOnlyList<int>? CurrentDrugIds = null);

public record SymptomTriageResponseDto(
    string UrgencyLevel,
    string PrimarySpecialtyEn,
    string PrimarySpecialtyAr,
    string? SecondarySpecialtyEn,
    string? SecondarySpecialtyAr,
    string ReasoningEn,
    string ReasoningAr,
    string? RedFlagWarningEn,
    string? RedFlagWarningAr,
    IReadOnlyList<string> QuestionsForDoctorEn,
    IReadOnlyList<string> QuestionsForDoctorAr,
    string DisclaimerEn,
    string DisclaimerAr,
    bool EmergencyOverrideApplied,
    bool NeedsFollowUp = false,
    int CurrentRound = 0,
    int MaxRounds = 2,
    IReadOnlyList<FollowUpQuestionDto>? FollowUpQuestions = null,
    string ConfidenceLevel = "medium",
    IReadOnlyList<string>? PossibleConsiderationsEn = null,
    IReadOnlyList<string>? PossibleConsiderationsAr = null,
    string? MatchedRiskRuleEn = null,
    string? MatchedRiskRuleAr = null,
    IReadOnlyList<DrugSideEffectAlertDto>? DrugSideEffectAlerts = null)
{
    public IReadOnlyList<FollowUpQuestionDto> FollowUpQuestions { get; init; } =
        FollowUpQuestions ?? Array.Empty<FollowUpQuestionDto>();

    public IReadOnlyList<string> PossibleConsiderationsEn { get; init; } =
        PossibleConsiderationsEn ?? Array.Empty<string>();

    public IReadOnlyList<string> PossibleConsiderationsAr { get; init; } =
        PossibleConsiderationsAr ?? Array.Empty<string>();

    public IReadOnlyList<DrugSideEffectAlertDto> DrugSideEffectAlerts { get; init; } =
        DrugSideEffectAlerts ?? Array.Empty<DrugSideEffectAlertDto>();
}
