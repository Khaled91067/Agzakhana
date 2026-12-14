using System.Text.Json;
using System.Text.Json.Serialization;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Core.Entities;

namespace Agzakhana.Infrastructure.AI;

internal static class SymptomTriagePromptBuilder
{
    public const int MaxFollowUpRounds = 2;
    public const int TriageThinkingBudget = 256;
    public const int TriageMaxOutputTokens = 1024;

    private const string FallbackTriageSystemPrompt =
        "You are an Egyptian clinical triage navigator helping patients identify the most appropriate medical specialty clinic in Egypt. " +
        "Never diagnose diseases, never recommend or prescribe medications, and never tell patients to stop prescribed medications on their own. " +
        "Return strict bilingual English and Arabic JSON with urgencyLevel, specialty names, confidenceLevel, possibleConsiderationsEn/Ar, optional bounded followUpQuestions (always including Not sure / مش متأكد), and 2-3 questionsForDoctor.";

    public const string TriageDisclaimerEn =
        "This tool provides medical specialty guidance only and does not diagnose conditions or recommend medications. Never stop prescribed medications without consulting your physician. If symptoms worsen or feel severe, seek immediate medical care.";

    public const string TriageDisclaimerAr =
        "هذه الأداة إرشادية لاختيار التخصص الطبي المناسب فقط، ولا تقدم تشخيصاً طبياً أو توصيات دوائية. لا توقف أي دواء موصوف دون استشارة طبيبك. في حال تفاقم الأعراض أو شدتها، يرجى التوجه للرعاية الطبية فوراً.";

    public static readonly IReadOnlyList<string> FallbackQuestionsEn =
    [
        "When did these symptoms first start and how have they changed over time?",
        "What makes the symptoms feel better or worse?",
        "Do you have any chronic medical conditions or regular medications I should know about?"
    ];

    public static readonly IReadOnlyList<string> FallbackQuestionsAr =
    [
        "متى بدأت هذه الأعراض بالضبط وكيف تطورت مع الوقت؟",
        "ما العوامل التي تزيد الأعراض أو تخففها؟",
        "هل لديك أي أمراض مزمنة أو أدوية تتناولها بانتظام؟"
    ];

    public static readonly IReadOnlyList<string> FallbackConsiderationsEn =
    [
        "Evaluating whether the symptom duration and pattern require targeted lab tests or imaging",
        "Reviewing potential triggers, lifestyle factors, or overlapping body-system causes with your physician"
    ];

    public static readonly IReadOnlyList<string> FallbackConsiderationsAr =
    [
        "تقييم ما إذا كانت مدة الأعراض ونمطها يستدعيان فحوصات معملية أو أشعة محددة",
        "مراجعة المحفزات المحتملة أو العوامل اليومية أو الأسباب المتداخلة مع الطبيب المختص"
    ];

    public static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly Lazy<string> CachedTriageSystemPrompt = new(
        () => GeminiApiClient.LoadPromptFile("SymptomSpecialtyTriage.md", FallbackTriageSystemPrompt));

    public static string SerializeUserPayload(
        SymptomTriageRequestDto request,
        IReadOnlyList<Symptom> resolvedSymptoms,
        IReadOnlyList<DrugSideEffectAlertDto> sideEffectAlerts,
        int currentRound,
        bool allowFollowUp) =>
        JsonSerializer.Serialize(new
        {
            symptoms = string.IsNullOrWhiteSpace(request.Symptoms) ? null : request.Symptoms,
            selectedSymptoms = resolvedSymptoms.Count > 0
                ? resolvedSymptoms.Select(s => new
                {
                    code = s.Code,
                    nameEn = s.NameEn,
                    bodySystem = s.BodySystem
                })
                : null,
            drugSideEffectAlerts = sideEffectAlerts.Count > 0
                ? sideEffectAlerts.Select(a => new
                {
                    drugNameEn = a.DrugNameEn,
                    activeIngredient = a.ActiveIngredientName,
                    symptomCode = a.SymptomCode,
                    symptomNameEn = a.SymptomNameEn,
                    severity = a.Severity
                })
                : null,
            age = request.Age,
            gender = request.Gender,
            onset = request.Onset,
            duration = request.Duration,
            severity = request.Severity,
            associatedSymptoms = request.AssociatedSymptoms is { Count: > 0 } ? request.AssociatedSymptoms : null,
            followUpRound = currentRound,
            maxRounds = MaxFollowUpRounds,
            allowFollowUp,
            forceFinalResult = request.ForceFinalResult ? true : (bool?)null,
            followUpAnswers = request.FollowUpAnswers is { Count: > 0 } ? request.FollowUpAnswers : null
        }, CompactJsonOptions);

    public static object BuildRequestBody(string userPayload, int thinkingBudget, bool includeSchema)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0.1,
            ["topP"] = 0.8,
            ["maxOutputTokens"] = TriageMaxOutputTokens,
            ["responseMimeType"] = "application/json"
        };

        if (thinkingBudget >= 0)
        {
            generationConfig["thinkingConfig"] = new { thinkingBudget };
        }

        if (includeSchema)
        {
            generationConfig["responseSchema"] = new
            {
                type = "OBJECT",
                properties = new
                {
                    urgencyLevel = new
                    {
                        type = "STRING",
                        @enum = new[] { "routine", "soon", "emergency" }
                    },
                    primarySpecialtyEn = new { type = "STRING" },
                    primarySpecialtyAr = new { type = "STRING" },
                    secondarySpecialtyEn = new { type = "STRING", nullable = true },
                    secondarySpecialtyAr = new { type = "STRING", nullable = true },
                    reasoningEn = new { type = "STRING" },
                    reasoningAr = new { type = "STRING" },
                    redFlagWarningEn = new { type = "STRING", nullable = true },
                    redFlagWarningAr = new { type = "STRING", nullable = true },
                    questionsForDoctorEn = new { type = "ARRAY", items = new { type = "STRING" } },
                    questionsForDoctorAr = new { type = "ARRAY", items = new { type = "STRING" } },
                    needsFollowUp = new { type = "BOOLEAN" },
                    followUpQuestions = new
                    {
                        type = "ARRAY",
                        items = new
                        {
                            type = "OBJECT",
                            properties = new
                            {
                                id = new { type = "STRING" },
                                questionEn = new { type = "STRING" },
                                questionAr = new { type = "STRING" },
                                optionsEn = new { type = "ARRAY", items = new { type = "STRING" } },
                                optionsAr = new { type = "ARRAY", items = new { type = "STRING" } }
                            },
                            required = new[] { "id", "questionEn", "questionAr", "optionsEn", "optionsAr" }
                        }
                    },
                    confidenceLevel = new
                    {
                        type = "STRING",
                        @enum = new[] { "high", "medium", "low" }
                    },
                    possibleConsiderationsEn = new { type = "ARRAY", items = new { type = "STRING" } },
                    possibleConsiderationsAr = new { type = "ARRAY", items = new { type = "STRING" } }
                },
                required = new[]
                {
                    "urgencyLevel",
                    "primarySpecialtyEn",
                    "primarySpecialtyAr",
                    "reasoningEn",
                    "reasoningAr",
                    "questionsForDoctorEn",
                    "questionsForDoctorAr",
                    "needsFollowUp",
                    "followUpQuestions",
                    "confidenceLevel",
                    "possibleConsiderationsEn",
                    "possibleConsiderationsAr"
                }
            };
        }

        return new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = CachedTriageSystemPrompt.Value } }
            },
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = $"Evaluate this structured clinical triage presentation and either ask bounded clarifying questions (only when allowFollowUp is true and ambiguity spans distinct specialties) or provide the final Egyptian medical specialty recommendation without diagnosing or suggesting medications:\n{userPayload}" }
                    }
                }
            },
            generationConfig
        };
    }

    public static SymptomTriageResponseDto BuildDeterministicEmergencyResponse(
        SymptomRedFlagResult redFlag,
        int currentRound,
        IReadOnlyList<DrugSideEffectAlertDto>? sideEffectAlerts = null) => new(
        UrgencyLevel: "emergency",
        PrimarySpecialtyEn: "Emergency Medicine",
        PrimarySpecialtyAr: "طب الطوارئ",
        SecondarySpecialtyEn: null,
        SecondarySpecialtyAr: null,
        ReasoningEn: "Critical warning symptoms were detected that require immediate urgent medical evaluation in a hospital Emergency Room rather than waiting for an outpatient clinic visit.",
        ReasoningAr: "تم رصد أعراض تحذيرية حرجة تستدعي تقييماً طبياً عاجلاً في قسم الطوارئ بالمستشفى فوراً بدلاً من انتظار موعد عيادة خارجية.",
        RedFlagWarningEn: redFlag.WarningEn ?? SymptomRedFlagAnalyzer.DefaultEmergencyWarningEn,
        RedFlagWarningAr: redFlag.WarningAr ?? SymptomRedFlagAnalyzer.DefaultEmergencyWarningAr,
        QuestionsForDoctorEn:
        [
            "Exact time the acute symptoms started and whether they are worsening",
            "Any history of heart, respiratory, neurological conditions, or severe allergies",
            "Current medications or recent triggers before symptoms began"
        ],
        QuestionsForDoctorAr:
        [
            "متى بدأت هذه الأعراض الحادة بالضبط وهل تزداد سوءاً؟",
            "هل يوجد تاريخ مرضي لأمراض القلب أو الصدر أو الأعصاب أو حساسية شديدة؟",
            "ما الأدوية الحالية أو المثيرات التي سبقت ظهور الأعراض؟"
        ],
        DisclaimerEn: TriageDisclaimerEn,
        DisclaimerAr: TriageDisclaimerAr,
        EmergencyOverrideApplied: true,
        NeedsFollowUp: false,
        CurrentRound: currentRound,
        MaxRounds: MaxFollowUpRounds,
        FollowUpQuestions: Array.Empty<FollowUpQuestionDto>(),
        ConfidenceLevel: "high",
        PossibleConsiderationsEn:
        [
            "Urgent stabilization and vital-signs assessment in an Emergency Department",
            "Rapid rule-out of time-sensitive acute conditions by an emergency physician"
        ],
        PossibleConsiderationsAr:
        [
            "تقييم العلامات الحيوية واستقرار الحالة بشكل عاجل في قسم الطوارئ",
            "استبعاد الحالات الحادة الحرجة سريعاً بواسطة طبيب الطوارئ"
        ],
        MatchedRiskRuleEn: redFlag.MatchedRiskRuleEn,
        MatchedRiskRuleAr: redFlag.MatchedRiskRuleAr,
        DrugSideEffectAlerts: sideEffectAlerts ?? Array.Empty<DrugSideEffectAlertDto>());

    public static SymptomTriageResponseDto BuildFallbackTriageResponse() => new(
        UrgencyLevel: "soon",
        PrimarySpecialtyEn: "Internal Medicine / Family Medicine",
        PrimarySpecialtyAr: "باطنة عامة / طب أسرة",
        SecondarySpecialtyEn: null,
        SecondarySpecialtyAr: null,
        ReasoningEn: "An Internal Medicine / Family Medicine specialist is a reliable first clinic to evaluate general or overlapping symptoms and direct further testing if needed.",
        ReasoningAr: "عيادة الباطنة العامة / طب الأسرة هي نقطة البداية المناسبة لتقييم الأعراض العامة أو المتداخلة وتحديد الفحوصات اللازمة.",
        RedFlagWarningEn: null,
        RedFlagWarningAr: null,
        QuestionsForDoctorEn: FallbackQuestionsEn,
        QuestionsForDoctorAr: FallbackQuestionsAr,
        DisclaimerEn: TriageDisclaimerEn,
        DisclaimerAr: TriageDisclaimerAr,
        EmergencyOverrideApplied: false,
        NeedsFollowUp: false,
        CurrentRound: 0,
        MaxRounds: MaxFollowUpRounds,
        FollowUpQuestions: Array.Empty<FollowUpQuestionDto>(),
        ConfidenceLevel: "medium",
        PossibleConsiderationsEn: FallbackConsiderationsEn,
        PossibleConsiderationsAr: FallbackConsiderationsAr,
        MatchedRiskRuleEn: null,
        MatchedRiskRuleAr: null,
        DrugSideEffectAlerts: Array.Empty<DrugSideEffectAlertDto>());
}
