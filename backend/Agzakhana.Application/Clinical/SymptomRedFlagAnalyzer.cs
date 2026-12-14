using System.Text;
using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Helpers;
using Agzakhana.Core.Entities;

namespace Agzakhana.Application.Clinical;

public sealed record SymptomRedFlagResult(
    bool IsEmergency,
    IReadOnlyList<string> MatchedFlags,
    string? WarningEn,
    string? WarningAr,
    string? MatchedRiskRuleEn = null,
    string? MatchedRiskRuleAr = null);

public static partial class SymptomRedFlagAnalyzer
{
    public const string DefaultEmergencyWarningEn =
        "Your symptoms may indicate a medical emergency. Please go to the nearest hospital Emergency Room immediately or call Egypt Ambulance on 123.";

    public const string DefaultEmergencyWarningAr =
        "قد تشير الأعراض المذكورة إلى حالة طارئة تستدعي تدخلاً فورياً. يرجى التوجه إلى أقرب قسم طوارئ فوراً أو الاتصال بالإسعاف المصري على رقم 123.";

    // Single critical red-flag regexes
    [GeneratedRegex(
        @"(?:\bchest\s+(?:pain|pressure|tightness|heaviness|discomfort)\b|crushing.{0,20}\bchest\b|\bheart\s+attack\b|\bangina\b|" +
        @"الم\s+(?:شديد\s+|حاد\s+|قوي\s+)?(?:في\s+|ب)?الصدر|وجع\s+(?:شديد\s+|حاد\s+)?(?:في\s+|ب)?الصدر|ضغط\s+(?:شديد\s+)?(?:علي\s+|في\s+)?الصدر|ثقل\s+(?:في\s+|علي\s+)?الصدر|ازمه\s+قلبيه|جلطه\s+(?:في\s+)?القلب)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChestEmergencyRegex();

    [GeneratedRegex(
        @"(?:\bshortness\s+of\s+breath\b|\bsevere\s+(?:breathing|breathlessness|dyspnea)\b|\bcan(?:'|’)?t\s+breathe\b|\bcannot\s+breathe\b|\b(?:difficulty|trouble)\s+breathing\b|\bgasping\s+for\s+air\b|\bchoking\b|" +
        @"ضيق\s+(?:شديد\s+|حاد\s+)?(?:في\s+)?التنفس|ضيق\s+تنفس\s+شديد|صعوبه\s+(?:شديده\s+)?(?:في\s+)?التنفس|مش\s+قادر\s+اخد\s+نفسي|مش\s+قادر\s+اتنفس|اختناق|نهجان\s+شديد)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BreathingEmergencyRegex();

    [GeneratedRegex(
        @"(?:\bstroke\b|\bsudden\s+(?:paralysis|weakness|numbness)\b|\bone[-\s]?sided\s+(?:weakness|numbness|paralysis)\b|\bfacial\s+droop\b|\bslurred\s+speech\b|\bunable\s+to\s+speak\b|\bsudden\s+vision\s+loss\b|" +
        @"شلل\s+مفاجئ|تنميل\s+مفاجئ\s+(?:في\s+)?(?:نصف|نص)\s+الجسم|تنميل\s+(?:في\s+)?(?:نصف|نص)\s+الجسم|ضعف\s+مفاجئ\s+(?:في\s+)?(?:نصف|نص|احد\s+جانبي)|ثقل\s+(?:مفاجئ\s+)?(?:في\s+)?اللسان|تلعثم\s+مفاجئ|اعوجاج\s+(?:في\s+)?(?:الفم|الوجه)|جلطه\s+(?:في\s+)?المخ|سكته\s+دماغيه)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StrokeEmergencyRegex();

    [GeneratedRegex(
        @"(?:\bfainting\b|\bfainted\b|\bpassed\s+out\b|\bloss\s+of\s+consciousness\b|\bunconscious\b|\bseizure\b|\bconvulsions\b|" +
        @"اغماء|فقدان\s+الوعي|فقد\s+الوعي|اغمي\s+عليه|تشنجات(?:\s+(?:شديده|مفاجئه))?|نوبه\s+صرع)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConsciousnessOrSeizureRegex();

    [GeneratedRegex(
        @"(?:\b(?:severe|heavy|uncontrolled|massive)\s+bleeding\b|\bwon(?:'|’)?t\s+stop\s+bleeding\b|\bcoughing\s+(?:up\s+)?blood\b|\bvomiting\s+blood\b|\bbloody\s+vomit\b|" +
        @"نزيف\s+(?:شديد|حاد|غزير|لا\s+يتوقف)|قيء\s+دموي|ترجيع\s+دم|كحه\s+(?:بدم|مع\s+دم))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BleedingEmergencyRegex();

    [GeneratedRegex(
        @"(?:\banaphylaxis\b|\bsevere\s+allergic\b|\bswelling\s+of\s+(?:the\s+)?(?:throat|tongue|lips|face)\b|\b(?:throat|tongue)\s+swelling\b|" +
        @"حساسيه\s+مفرطه|تورم\s+(?:في\s+)?(?:الحلق|اللسان|الشفتين|الوجه)|تورم\s+مفاجئ\s+(?:في\s+)?الوجه)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnaphylaxisEmergencyRegex();

    [GeneratedRegex(
        @"(?:\bsuicid(?:al|e)\b|\bkill\s+myself\b|\bend\s+my\s+life\b|\bself[-\s]?harm\b|" +
        @"انتحار|افكار\s+انتحاريه|ايذاء\s+النفس|اقتل\s+نفسي)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SelfHarmEmergencyRegex();

    // Compound-rule building blocks
    [GeneratedRegex(
        @"(?:\bheadache\b|\bmigraine\b|صداع|الم\s+(?:في\s+|ب)?الراس|وجع\s+(?:في\s+|ب)?الراس)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadacheRegex();

    [GeneratedRegex(
        @"(?:\bsudden(?:ly)?\b|\bthunderclap\b|\bworst\s+headache\b|مفاجئ|فجاه|بشكل\s+مفاجئ)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SuddenOnsetTextRegex();

    [GeneratedRegex(
        @"(?:\b(?:severe|worst|excruciating|unbearable|intense)\b|شديد|حاد|رهيب|لا\s+يحتمل|فظيع)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SevereIntensityTextRegex();

    [GeneratedRegex(
        @"(?:\bneck\s+stiffness\b|\bstiff\s+neck\b|تيبس\s+(?:في\s+)?الرقبه|تصلب\s+(?:في\s+)?الرقبه)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NeckStiffnessRegex();

    // Require temperature context around 39-41 so patient ages ("I am 39") or durations ("40 minutes") never false-positive.
    [GeneratedRegex(
        @"(?:\bhigh\s+fever\b|" +
        @"(?:\b(?:fever|temp(?:erature)?)\b|حراره|سخونيه|حمي)\s*(?:is\s+|of\s+|above\s+|over\s+|>=?\s*|وصلت\s+|فوق\s+)?(?:39|40|41)(?:\.\d)?\b|" +
        @"\b(?:39|40|41)(?:\.\d)?\s*(?:°\s*c\b|c\b|celsius\b|درجه)|" +
        @"سخونيه\s+عاليه|حراره\s+عاليه|حمي\s+شديده)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HighFeverTextRegex();

    [GeneratedRegex(
        @"(?:\bconfusion\b|\bconfused\b|\bdisoriented\b|تشوش\s+(?:ذهني|في\s+الوعي|عقلي)|هذيان|عدم\s+التركيز\s+الشديد)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConfusionTextRegex();

    [GeneratedRegex(
        @"(?:\b(?:abdominal|stomach|belly|pelvic)\s+pain\b|\bsevere\s+cramps\b|الم\s+(?:شديد\s+|حاد\s+)?(?:في\s+|ب|اسفل\s+)?البطن|وجع\s+(?:في\s+|ب)?البطن|مغص\s+شديد)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AbdominalPainRegex();

    [GeneratedRegex(
        @"(?:\bdizziness\b|\bdizzy\b|\blightheaded\b|\bvertigo\b|دوخه|دوار)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DizzinessTextRegex();

    [GeneratedRegex(
        @"(?:\bpregnan(?:t|cy)\b|حامل|حمل)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PregnancyTextRegex();

    [GeneratedRegex(
        @"(?:\bbleeding\b|نزيف|نزف)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnyBleedingTextRegex();

    [GeneratedRegex(
        @"(?:\b(?:leg\s+swelling|swollen\s+leg|calf\s+pain|calf\s+swelling|swollen\s+calf)\b|تورم\s+(?:في\s+)?(?:الساق|الرجل)|ورم\s+(?:في\s+)?(?:الساق|الرجل)|الم\s+(?:في\s+)?السمانه)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LegSwellingOrPainRegex();

    [GeneratedRegex(
        @"(?:\b(?:one[-\s]?sided|on\s+one\s+side)\b|في\s+(?:نصف|نص|احد\s+جانبي)\s+الجسم|في\s+جانب\s+واحد)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OneSidedTextRegex();

    [GeneratedRegex(
        @"(?:\bsudden\s+(?:blurred\s+vision|vision\s+loss)\b|زغلله\s+مفاجئه|فقدان\s+مفاجئ\s+(?:للبصر|للرؤيه)|فقدان\s+البصر\s+المفاجئ)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SuddenVisionChangeRegex();

    private sealed record TriageSignals(
        string NormalizedText,
        HashSet<string> AssociatedCodes,
        string? Onset,
        string? Severity,
        bool HasStructuredCriticalRedFlag,
        bool HasHeadache,
        bool HasSudden,
        bool HasSevere,
        bool HasDizziness,
        bool HasFainting,
        bool HasChestSign,
        bool HasBreathingSign,
        bool HasStrokeText);

    public static SymptomRedFlagResult Analyze(string? symptoms) =>
        Analyze(new SymptomTriageRequestDto(symptoms ?? string.Empty, null, null), null);

    public static SymptomRedFlagResult Analyze(
        SymptomTriageRequestDto? request,
        IReadOnlyList<Symptom>? resolvedSymptoms = null)
    {
        if (request is null)
        {
            return new SymptomRedFlagResult(false, Array.Empty<string>(), null, null);
        }

        var signals = ExtractSignals(request, resolvedSymptoms);
        var matchedFlags = new List<string>();
        var (matchedRuleEn, matchedRuleAr) = EvaluateCompoundRules(signals, matchedFlags);
        EvaluateSingleRedFlags(signals, resolvedSymptoms, matchedFlags);

        if (matchedFlags.Count == 0)
        {
            return new SymptomRedFlagResult(false, Array.Empty<string>(), null, null);
        }

        return new SymptomRedFlagResult(
            IsEmergency: true,
            MatchedFlags: matchedFlags.Distinct(StringComparer.Ordinal).ToList(),
            WarningEn: DefaultEmergencyWarningEn,
            WarningAr: DefaultEmergencyWarningAr,
            MatchedRiskRuleEn: matchedRuleEn,
            MatchedRiskRuleAr: matchedRuleAr);
    }

    private static TriageSignals ExtractSignals(
        SymptomTriageRequestDto request,
        IReadOnlyList<Symptom>? resolvedSymptoms)
    {
        var normalized = NormalizeForMatching(BuildCombinedSearchText(request, resolvedSymptoms));
        var associated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (request.AssociatedSymptoms is not null)
        {
            foreach (var item in request.AssociatedSymptoms)
            {
                if (!string.IsNullOrWhiteSpace(item))
                {
                    associated.Add(item.Trim().ToLowerInvariant());
                }
            }
        }

        var hasStructuredCriticalRedFlag = false;
        if (resolvedSymptoms is not null)
        {
            foreach (var symptom in resolvedSymptoms)
            {
                if (!string.IsNullOrWhiteSpace(symptom.Code))
                {
                    associated.Add(symptom.Code.Trim().ToLowerInvariant());
                }
                if (symptom.IsCriticalRedFlag)
                {
                    hasStructuredCriticalRedFlag = true;
                }
            }
        }

        var onset = request.Onset?.Trim().ToLowerInvariant();
        var severity = request.Severity?.Trim().ToLowerInvariant();

        return new TriageSignals(
            NormalizedText: normalized,
            AssociatedCodes: associated,
            Onset: onset,
            Severity: severity,
            HasStructuredCriticalRedFlag: hasStructuredCriticalRedFlag,
            HasHeadache: HeadacheRegex().IsMatch(normalized),
            HasSudden: onset == "sudden" || SuddenOnsetTextRegex().IsMatch(normalized),
            HasSevere: severity == "severe" || SevereIntensityTextRegex().IsMatch(normalized),
            HasDizziness: associated.Contains("dizziness") || DizzinessTextRegex().IsMatch(normalized),
            HasFainting: ConsciousnessOrSeizureRegex().IsMatch(normalized),
            HasChestSign: associated.Contains("chest_pain") || ChestEmergencyRegex().IsMatch(normalized),
            HasBreathingSign: associated.Contains("shortness_of_breath") || BreathingEmergencyRegex().IsMatch(normalized),
            HasStrokeText: StrokeEmergencyRegex().IsMatch(normalized));
    }

    private static (string? RuleEn, string? RuleAr) EvaluateCompoundRules(
        TriageSignals signals,
        List<string> matchedFlags)
    {
        string? matchedRuleEn = null;
        string? matchedRuleAr = null;

        void RegisterRule(string flag, string ruleEn, string ruleAr)
        {
            matchedFlags.Add(flag);
            matchedRuleEn ??= ruleEn;
            matchedRuleAr ??= ruleAr;
        }

        // Compound Rule 1: Thunderclap Headache
        if (signals.HasHeadache && signals.HasSudden && signals.HasSevere)
        {
            RegisterRule(
                "compound_thunderclap_headache",
                "Thunderclap Headache (Sudden & Severe)",
                "صداع مفاجئ وشديد جداً (علامة خطورة عصبية)");
        }

        // Compound Rule 2: Neurological Meningeal Sign
        var hasNeckStiffness = signals.AssociatedCodes.Contains("neck_stiffness") || NeckStiffnessRegex().IsMatch(signals.NormalizedText);
        var hasHighFever = HighFeverTextRegex().IsMatch(signals.NormalizedText) ||
                           (signals.AssociatedCodes.Contains("fever") && signals.Severity == "severe");
        var hasConfusion = ConfusionTextRegex().IsMatch(signals.NormalizedText);
        if (signals.HasHeadache && (hasNeckStiffness || hasHighFever || hasConfusion))
        {
            RegisterRule(
                "compound_meningeal_sign",
                "Headache with Meningeal Warning Signs",
                "صداع مصحوب بعلامات التهاب سحائي");
        }

        // Compound Rule 3: Acute Abdomen / Hemorrhage Sign
        var hasAbdominalPain = AbdominalPainRegex().IsMatch(signals.NormalizedText);
        var hasBloodyVomit = BleedingEmergencyRegex().IsMatch(signals.NormalizedText);
        var hasPregnancyBleeding = PregnancyTextRegex().IsMatch(signals.NormalizedText) &&
            (signals.AssociatedCodes.Contains("bleeding") || AnyBleedingTextRegex().IsMatch(signals.NormalizedText));
        if (hasAbdominalPain && (signals.HasDizziness || signals.HasFainting || hasBloodyVomit || hasPregnancyBleeding))
        {
            RegisterRule(
                "compound_acute_abdomen_hemorrhage",
                "Acute Abdominal Pain with Bleeding or Fainting Signs",
                "ألم بطن حاد مصحوب بدوخة أو نزيف");
        }

        // Compound Rule 4: Pulmonary Embolism Sign
        var hasLegSwelling = signals.AssociatedCodes.Contains("leg_swelling") || LegSwellingOrPainRegex().IsMatch(signals.NormalizedText);
        if (hasLegSwelling && (signals.HasBreathingSign || signals.HasChestSign))
        {
            RegisterRule(
                "compound_pulmonary_embolism",
                "Leg Swelling or Pain with Chest/Breathing Symptoms",
                "تورم أو ألم بالساق مع ضيق تنفس أو ألم بالصدر");
        }

        // Compound Rule 5: Acute Stroke Cluster
        var hasOneSidedNumbnessChip = signals.AssociatedCodes.Contains("numbness") &&
            (signals.Onset == "sudden" || OneSidedTextRegex().IsMatch(signals.NormalizedText));
        var hasSuddenBlurredVisionChip = signals.AssociatedCodes.Contains("blurred_vision") && signals.Onset == "sudden";
        var hasAcuteVisionOrNeuro = signals.HasStrokeText ||
            hasOneSidedNumbnessChip ||
            hasSuddenBlurredVisionChip ||
            SuddenVisionChangeRegex().IsMatch(signals.NormalizedText);
        if ((signals.HasHeadache || signals.HasDizziness) && hasAcuteVisionOrNeuro)
        {
            RegisterRule(
                "compound_acute_stroke_cluster",
                "Acute Stroke Warning Cluster",
                "مجموعة أعراض تحذيرية لسكتة دماغية");
        }

        return (matchedRuleEn, matchedRuleAr);
    }

    private static void EvaluateSingleRedFlags(
        TriageSignals signals,
        IReadOnlyList<Symptom>? resolvedSymptoms,
        List<string> matchedFlags)
    {
        if (signals.HasChestSign) matchedFlags.Add("chest_emergency");
        if (signals.HasBreathingSign) matchedFlags.Add("breathing_distress");
        if (signals.HasStrokeText) matchedFlags.Add("stroke_signs");
        if (signals.HasFainting) matchedFlags.Add("loss_of_consciousness_or_seizure");
        if (BleedingEmergencyRegex().IsMatch(signals.NormalizedText) ||
            (signals.AssociatedCodes.Contains("bleeding") && signals.Severity == "severe"))
        {
            matchedFlags.Add("severe_bleeding");
        }
        if (AnaphylaxisEmergencyRegex().IsMatch(signals.NormalizedText)) matchedFlags.Add("severe_allergic_reaction");
        if (SelfHarmEmergencyRegex().IsMatch(signals.NormalizedText)) matchedFlags.Add("self_harm_crisis");

        if (signals.HasStructuredCriticalRedFlag && resolvedSymptoms is not null)
        {
            foreach (var symptom in resolvedSymptoms.Where(s => s.IsCriticalRedFlag))
            {
                matchedFlags.Add($"symptom_red_flag:{symptom.Code}");
            }
        }
    }

    public static SymptomTriageResponseDto ApplyOverride(
        SymptomTriageResponseDto response,
        SymptomRedFlagResult redFlag)
    {
        if (redFlag.IsEmergency)
        {
            var warningEn = !string.IsNullOrWhiteSpace(response.RedFlagWarningEn)
                ? response.RedFlagWarningEn
                : (redFlag.WarningEn ?? DefaultEmergencyWarningEn);

            var warningAr = !string.IsNullOrWhiteSpace(response.RedFlagWarningAr)
                ? response.RedFlagWarningAr
                : (redFlag.WarningAr ?? DefaultEmergencyWarningAr);

            return response with
            {
                UrgencyLevel = "emergency",
                RedFlagWarningEn = warningEn,
                RedFlagWarningAr = warningAr,
                EmergencyOverrideApplied = true,
                NeedsFollowUp = false,
                FollowUpQuestions = Array.Empty<FollowUpQuestionDto>(),
                MatchedRiskRuleEn = redFlag.MatchedRiskRuleEn ?? response.MatchedRiskRuleEn,
                MatchedRiskRuleAr = redFlag.MatchedRiskRuleAr ?? response.MatchedRiskRuleAr
            };
        }

        if (string.Equals(response.UrgencyLevel, "emergency", StringComparison.OrdinalIgnoreCase))
        {
            var warningEn = !string.IsNullOrWhiteSpace(response.RedFlagWarningEn)
                ? response.RedFlagWarningEn
                : DefaultEmergencyWarningEn;

            var warningAr = !string.IsNullOrWhiteSpace(response.RedFlagWarningAr)
                ? response.RedFlagWarningAr
                : DefaultEmergencyWarningAr;

            return response with
            {
                UrgencyLevel = "emergency",
                RedFlagWarningEn = warningEn,
                RedFlagWarningAr = warningAr,
                EmergencyOverrideApplied = false,
                NeedsFollowUp = false,
                FollowUpQuestions = Array.Empty<FollowUpQuestionDto>(),
                MatchedRiskRuleEn = null,
                MatchedRiskRuleAr = null
            };
        }

        return response with
        {
            EmergencyOverrideApplied = false,
            MatchedRiskRuleEn = null,
            MatchedRiskRuleAr = null
        };
    }

    private static string BuildCombinedSearchText(
        SymptomTriageRequestDto request,
        IReadOnlyList<Symptom>? resolvedSymptoms)
    {
        var sb = new StringBuilder(request.Symptoms ?? string.Empty);
        if (resolvedSymptoms is not null)
        {
            foreach (var symptom in resolvedSymptoms)
            {
                if (!string.IsNullOrWhiteSpace(symptom.NameEn))
                {
                    sb.Append(' ').Append(symptom.NameEn);
                }
                if (!string.IsNullOrWhiteSpace(symptom.NameAr))
                {
                    sb.Append(' ').Append(symptom.NameAr);
                }
            }
        }
        if (request.FollowUpAnswers is not null)
        {
            foreach (var answer in request.FollowUpAnswers)
            {
                if (!string.IsNullOrWhiteSpace(answer.AdditionalNote))
                {
                    sb.Append(' ').Append(answer.AdditionalNote);
                }
            }
        }
        return sb.ToString();
    }

    public static string NormalizeForMatching(string? input) =>
        ArabicTextNormalizer.Normalize(input);
}
