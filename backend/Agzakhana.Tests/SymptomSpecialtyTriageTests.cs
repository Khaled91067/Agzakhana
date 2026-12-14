using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Validation;
using Agzakhana.Core.Entities;
using Agzakhana.Infrastructure.AI;

namespace Agzakhana.Tests;

public class SymptomSpecialtyTriageTests
{
    [Theory]
    [InlineData("ألم شديد في الصدر مع ضيق تنفس وتعرق")]
    [InlineData("إغماء مفاجئ وفقدان الوعي")]
    [InlineData("نزيف شديد لا يتوقف")]
    [InlineData("شلل مفاجئ وتنميل مفاجئ في نصف الجسم")]
    public void RedFlagAnalyzer_DetectsArabicEmergencies_AndForcesOverride(string symptoms)
    {
        var redFlag = SymptomRedFlagAnalyzer.Analyze(symptoms);

        Assert.True(redFlag.IsEmergency);
        Assert.NotEmpty(redFlag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(redFlag.WarningEn));
        Assert.False(string.IsNullOrWhiteSpace(redFlag.WarningAr));

        var underClassifiedResponse = BuildSampleResponse(urgencyLevel: "routine", needsFollowUp: true);
        var overridden = SymptomRedFlagAnalyzer.ApplyOverride(underClassifiedResponse, redFlag);

        Assert.Equal("emergency", overridden.UrgencyLevel);
        Assert.True(overridden.EmergencyOverrideApplied);
        Assert.False(overridden.NeedsFollowUp);
        Assert.Empty(overridden.FollowUpQuestions);
        Assert.False(string.IsNullOrWhiteSpace(overridden.RedFlagWarningEn));
        Assert.False(string.IsNullOrWhiteSpace(overridden.RedFlagWarningAr));
    }

    [Theory]
    [InlineData("Severe chest pain with shortness of breath and sweating")]
    [InlineData("Sudden fainting and loss of consciousness")]
    [InlineData("Uncontrolled severe bleeding after injury")]
    [InlineData("Sudden paralysis on one side with slurred speech")]
    public void RedFlagAnalyzer_DetectsEnglishEmergencies_AndForcesOverride(string symptoms)
    {
        var redFlag = SymptomRedFlagAnalyzer.Analyze(symptoms);

        Assert.True(redFlag.IsEmergency);
        Assert.NotEmpty(redFlag.MatchedFlags);

        var underClassifiedResponse = BuildSampleResponse(urgencyLevel: "soon", needsFollowUp: true);
        var overridden = SymptomRedFlagAnalyzer.ApplyOverride(underClassifiedResponse, redFlag);

        Assert.Equal("emergency", overridden.UrgencyLevel);
        Assert.True(overridden.EmergencyOverrideApplied);
        Assert.False(overridden.NeedsFollowUp);
        Assert.Empty(overridden.FollowUpQuestions);
        Assert.Equal(SymptomRedFlagAnalyzer.DefaultEmergencyWarningEn, overridden.RedFlagWarningEn);
        Assert.Equal(SymptomRedFlagAnalyzer.DefaultEmergencyWarningAr, overridden.RedFlagWarningAr);
    }

    [Fact]
    public void RedFlagAnalyzer_DetectsCompoundRule1_ThunderclapHeadache_EnArAndStructured()
    {
        // Structured Onset=sudden + Severity=severe + headache text
        var structuredReq = new SymptomTriageRequestDto(
            Symptoms: "Headache behind my eyes",
            Age: 34,
            Gender: "female",
            Onset: "sudden",
            Duration: "less_than_24h",
            Severity: "severe");

        var structuredFlag = SymptomRedFlagAnalyzer.Analyze(structuredReq);
        Assert.True(structuredFlag.IsEmergency);
        Assert.Contains("compound_thunderclap_headache", structuredFlag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(structuredFlag.MatchedRiskRuleEn));
        Assert.False(string.IsNullOrWhiteSpace(structuredFlag.MatchedRiskRuleAr));

        var finalStructured = SymptomSpecialtyTriageHandler.FinalizeResponse(
            BuildSampleResponse("routine", needsFollowUp: true),
            structuredReq,
            structuredFlag);
        Assert.Equal("emergency", finalStructured.UrgencyLevel);
        Assert.True(finalStructured.EmergencyOverrideApplied);
        Assert.False(finalStructured.NeedsFollowUp);
        Assert.Empty(finalStructured.FollowUpQuestions);
        Assert.Equal(structuredFlag.MatchedRiskRuleEn, finalStructured.MatchedRiskRuleEn);
        Assert.Equal(structuredFlag.MatchedRiskRuleAr, finalStructured.MatchedRiskRuleAr);

        // Arabic free-text equivalent
        var arabicFlag = SymptomRedFlagAnalyzer.Analyze("صداع مفاجئ وشديد جداً في الرأس");
        Assert.True(arabicFlag.IsEmergency);
        Assert.Contains("compound_thunderclap_headache", arabicFlag.MatchedFlags);
    }

    [Fact]
    public void RedFlagAnalyzer_DetectsCompoundRule2_MeningealSign_EnArAndStructured()
    {
        var structuredReq = new SymptomTriageRequestDto(
            Symptoms: "Persistent headache since morning",
            Age: 25,
            Gender: "male",
            AssociatedSymptoms: ["neck_stiffness"]);

        var flag = SymptomRedFlagAnalyzer.Analyze(structuredReq);
        Assert.True(flag.IsEmergency);
        Assert.Contains("compound_meningeal_sign", flag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleEn));
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleAr));

        var arabicFlag = SymptomRedFlagAnalyzer.Analyze("صداع مع تيبس في الرقبة وسخونية عالية");
        Assert.True(arabicFlag.IsEmergency);
        Assert.Contains("compound_meningeal_sign", arabicFlag.MatchedFlags);
    }

    [Fact]
    public void RedFlagAnalyzer_DetectsCompoundRule3_AcuteAbdomenHemorrhage_EnArAndStructured()
    {
        var structuredReq = new SymptomTriageRequestDto(
            Symptoms: "Strong lower abdominal pain",
            Age: 28,
            Gender: "female",
            AssociatedSymptoms: ["dizziness"]);

        var flag = SymptomRedFlagAnalyzer.Analyze(structuredReq);
        Assert.True(flag.IsEmergency);
        Assert.Contains("compound_acute_abdomen_hemorrhage", flag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleEn));
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleAr));

        var arabicPregnancyFlag = SymptomRedFlagAnalyzer.Analyze(
            new SymptomTriageRequestDto(
                Symptoms: "ألم في البطن وأنا حامل",
                Age: 29,
                Gender: "female",
                AssociatedSymptoms: ["bleeding"]));
        Assert.True(arabicPregnancyFlag.IsEmergency);
        Assert.Contains("compound_acute_abdomen_hemorrhage", arabicPregnancyFlag.MatchedFlags);
    }

    [Fact]
    public void RedFlagAnalyzer_DetectsCompoundRule4_PulmonaryEmbolismSign_EnArAndStructured()
    {
        var structuredReq = new SymptomTriageRequestDto(
            Symptoms: "Pain in my right calf since morning",
            Age: 45,
            Gender: "male",
            AssociatedSymptoms: ["leg_swelling", "shortness_of_breath"]);

        var flag = SymptomRedFlagAnalyzer.Analyze(structuredReq);
        Assert.True(flag.IsEmergency);
        Assert.Contains("compound_pulmonary_embolism", flag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleEn));
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleAr));

        var arabicFlag = SymptomRedFlagAnalyzer.Analyze("تورم في الساق مع ألم في الصدر");
        Assert.True(arabicFlag.IsEmergency);
        Assert.Contains("compound_pulmonary_embolism", arabicFlag.MatchedFlags);
    }

    [Fact]
    public void RedFlagAnalyzer_DetectsCompoundRule5_AcuteStrokeCluster_EnArAndStructured()
    {
        var structuredReq = new SymptomTriageRequestDto(
            Symptoms: "Feeling dizziness since 1 hour ago",
            Age: 62,
            Gender: "male",
            Onset: "sudden",
            AssociatedSymptoms: ["blurred_vision"]);

        var flag = SymptomRedFlagAnalyzer.Analyze(structuredReq);
        Assert.True(flag.IsEmergency);
        Assert.Contains("compound_acute_stroke_cluster", flag.MatchedFlags);
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleEn));
        Assert.False(string.IsNullOrWhiteSpace(flag.MatchedRiskRuleAr));

        var arabicFlag = SymptomRedFlagAnalyzer.Analyze("دوخة مع تنميل مفاجئ في نصف الجسم");
        Assert.True(arabicFlag.IsEmergency);
        Assert.Contains("compound_acute_stroke_cluster", arabicFlag.MatchedFlags);
    }

    [Theory]
    [InlineData("Gradual headache since yesterday", "gradual", "moderate", new string[0], "routine")]
    [InlineData("Recurring migraine with blurred vision", "gradual", "moderate", new[] { "blurred_vision" }, "soon")]
    [InlineData("Lower back pain radiating to the leg with numbness", "gradual", "moderate", new[] { "numbness" }, "routine")]
    [InlineData("ألم أسفل الظهر يمتد إلى الساق مع تنميل", "gradual", "moderate", new[] { "numbness" }, "routine")]
    [InlineData("صداع نصفي متكرر مع زغللة في العين", "gradual", "moderate", new[] { "blurred_vision" }, "soon")]
    public void RedFlagAnalyzer_DoesNotOverrideSingleOrNonEmergencySymptoms(
        string symptoms,
        string onset,
        string severity,
        string[] associated,
        string llmUrgency)
    {
        var req = new SymptomTriageRequestDto(
            Symptoms: symptoms,
            Age: 32,
            Gender: null,
            Onset: onset,
            Duration: "few_days",
            Severity: severity,
            AssociatedSymptoms: associated);

        var redFlag = SymptomRedFlagAnalyzer.Analyze(req);

        Assert.False(redFlag.IsEmergency);
        Assert.Empty(redFlag.MatchedFlags);
        Assert.Null(redFlag.MatchedRiskRuleEn);
        Assert.Null(redFlag.MatchedRiskRuleAr);

        var llmResponse = BuildSampleResponse(urgencyLevel: llmUrgency, needsFollowUp: false);
        var finalResponse = SymptomSpecialtyTriageHandler.FinalizeResponse(llmResponse, req, redFlag);

        Assert.Equal(llmUrgency, finalResponse.UrgencyLevel);
        Assert.False(finalResponse.EmergencyOverrideApplied);
        Assert.Null(finalResponse.RedFlagWarningEn);
        Assert.Null(finalResponse.RedFlagWarningAr);
        Assert.Null(finalResponse.MatchedRiskRuleEn);
        Assert.Null(finalResponse.MatchedRiskRuleAr);
    }

    [Fact]
    public void FinalizeResponse_EnforcesFollowUpHardCapAtRound2AndForceFinalResult()
    {
        var nonEmergencyReqRound2 = new SymptomTriageRequestDto(
            Symptoms: "Mild stomach discomfort after meals",
            Age: 35,
            Gender: "male",
            Onset: "gradual",
            Severity: "mild",
            FollowUpRound: 2,
            ForceFinalResult: false);

        var geminiAskingMore = BuildSampleResponse(urgencyLevel: "routine", needsFollowUp: true);
        var redFlagNone = SymptomRedFlagAnalyzer.Analyze(nonEmergencyReqRound2);

        var round2Result = SymptomSpecialtyTriageHandler.FinalizeResponse(geminiAskingMore, nonEmergencyReqRound2, redFlagNone);
        Assert.False(round2Result.NeedsFollowUp);
        Assert.Empty(round2Result.FollowUpQuestions);
        Assert.Equal(2, round2Result.CurrentRound);
        Assert.Equal(2, round2Result.MaxRounds);

        // ForceFinalResult == true at Round 0 must also clamp NeedsFollowUp to false
        var forceFinalReq = nonEmergencyReqRound2 with { FollowUpRound = 0, ForceFinalResult = true };
        var forcedResult = SymptomSpecialtyTriageHandler.FinalizeResponse(geminiAskingMore, forceFinalReq, redFlagNone);
        Assert.False(forcedResult.NeedsFollowUp);
        Assert.Empty(forcedResult.FollowUpQuestions);
        Assert.Equal(0, forcedResult.CurrentRound);

        // Round 0 without ForceFinalResult allows follow-up and guarantees "Not sure" / "مش متأكد"
        var round0Req = nonEmergencyReqRound2 with { FollowUpRound = 0, ForceFinalResult = false };
        var round0Result = SymptomSpecialtyTriageHandler.FinalizeResponse(geminiAskingMore, round0Req, redFlagNone);
        Assert.True(round0Result.NeedsFollowUp);
        Assert.NotEmpty(round0Result.FollowUpQuestions);
        Assert.All(round0Result.FollowUpQuestions, q =>
        {
            Assert.Contains("Not sure", q.OptionsEn);
            Assert.Contains("مش متأكد", q.OptionsAr);
        });
    }

    [Fact]
    public void ParseTriageResponse_MapsValidGeminiJsonIncludingAdaptiveFields()
    {
        const string json = """
        {
          "urgencyLevel": "soon",
          "primarySpecialtyEn": "Neurology",
          "primarySpecialtyAr": "مخ وأعصاب",
          "secondarySpecialtyEn": "Ophthalmology",
          "secondarySpecialtyAr": "رمد",
          "reasoningEn": "Recurring headaches accompanied by visual disturbance are commonly evaluated by a neurologist.",
          "reasoningAr": "الصداع المتكرر المصحوب بزغللة في العين يُقيّم عادةً بواسطة طبيب مخ وأعصاب.",
          "redFlagWarningEn": null,
          "redFlagWarningAr": null,
          "questionsForDoctorEn": [
            "How long do the headache episodes usually last?",
            "Does light or sound worsen the symptoms?",
            "Are the visual changes before or during the headache?"
          ],
          "questionsForDoctorAr": [
            "كم تستمر نوبة الصداع عادة؟",
            "هل تزداد الأعراض مع الضوء أو الصوت؟",
            "هل تظهر الزغللة قبل الصداع أم أثناءه؟"
          ],
          "needsFollowUp": true,
          "followUpQuestions": [
            {
              "id": "q1",
              "questionEn": "Do the headaches occur mostly on one side of your head?",
              "questionAr": "هل يحدث الصداع غالباً في جانب واحد من الرأس؟",
              "optionsEn": ["Yes, one side", "Both sides"],
              "optionsAr": ["نعم، جانب واحد", "الجانبين معاً"]
            }
          ],
          "confidenceLevel": "high",
          "possibleConsiderationsEn": [
            "Discussing migraine-type headache triggers and visual aura patterns",
            "Reviewing eye strain or refractive changes if visual symptoms persist"
          ],
          "possibleConsiderationsAr": [
            "مناقشة محفزات الصداع النصفي ونمط الزغللة البصرية",
            "مراجعة إجهاد العين أو فحص النظر إذا استمرت الأعراض البصرية"
          ]
        }
        """;

        var parsed = SymptomSpecialtyTriageHandler.ParseTriageResponse(json);

        Assert.Equal("soon", parsed.UrgencyLevel);
        Assert.Equal("Neurology", parsed.PrimarySpecialtyEn);
        Assert.Equal("مخ وأعصاب", parsed.PrimarySpecialtyAr);
        Assert.Equal("Ophthalmology", parsed.SecondarySpecialtyEn);
        Assert.Equal("رمد", parsed.SecondarySpecialtyAr);
        Assert.True(parsed.NeedsFollowUp);
        Assert.Single(parsed.FollowUpQuestions);
        Assert.Contains("Not sure", parsed.FollowUpQuestions[0].OptionsEn);
        Assert.Contains("مش متأكد", parsed.FollowUpQuestions[0].OptionsAr);
        Assert.Equal("high", parsed.ConfidenceLevel);
        Assert.Equal(2, parsed.PossibleConsiderationsEn.Count);
        Assert.Equal(2, parsed.PossibleConsiderationsAr.Count);
        Assert.Equal(3, parsed.QuestionsForDoctorEn.Count);
        Assert.Equal(3, parsed.QuestionsForDoctorAr.Count);
        Assert.False(string.IsNullOrWhiteSpace(parsed.DisclaimerEn));
        Assert.False(string.IsNullOrWhiteSpace(parsed.DisclaimerAr));
        Assert.False(parsed.EmergencyOverrideApplied);
    }

    [Fact]
    public void ParseTriageResponse_NormalizesUnknownValuesAndFillsEmergencyWarnings()
    {
        const string unknownJson = """
        {
          "urgencyLevel": "urgent_ish",
          "primarySpecialtyEn": "ENT",
          "primarySpecialtyAr": "أنف وأذن وحنجرة",
          "reasoningEn": "ENT evaluation.",
          "reasoningAr": "تقييم أنف وأذن.",
          "questionsForDoctorEn": [],
          "questionsForDoctorAr": [],
          "needsFollowUp": false,
          "followUpQuestions": [],
          "confidenceLevel": "unknown_conf",
          "possibleConsiderationsEn": [],
          "possibleConsiderationsAr": []
        }
        """;

        var parsed = SymptomSpecialtyTriageHandler.ParseTriageResponse(unknownJson);
        Assert.Equal("soon", parsed.UrgencyLevel);
        Assert.Equal("medium", parsed.ConfidenceLevel);
        Assert.Equal("ENT", parsed.PrimarySpecialtyEn);
        Assert.Equal(3, parsed.QuestionsForDoctorEn.Count);
        Assert.Equal(3, parsed.QuestionsForDoctorAr.Count);
        Assert.NotEmpty(parsed.PossibleConsiderationsEn);
        Assert.NotEmpty(parsed.PossibleConsiderationsAr);

        const string emergencyJson = """
        {
          "urgencyLevel": "emergency",
          "primarySpecialtyEn": "Emergency Medicine",
          "primarySpecialtyAr": "طب الطوارئ",
          "reasoningEn": "Immediate ER evaluation.",
          "reasoningAr": "تقييم طوارئ فوري.",
          "questionsForDoctorEn": ["When did it start?"],
          "questionsForDoctorAr": ["متى بدأ؟"],
          "needsFollowUp": false,
          "followUpQuestions": [],
          "confidenceLevel": "high",
          "possibleConsiderationsEn": ["Urgent ER evaluation"],
          "possibleConsiderationsAr": ["تقييم طوارئ عاجل"]
        }
        """;

        var emergencyParsed = SymptomSpecialtyTriageHandler.ParseTriageResponse(emergencyJson);
        Assert.Equal("emergency", emergencyParsed.UrgencyLevel);
        Assert.Equal(SymptomRedFlagAnalyzer.DefaultEmergencyWarningEn, emergencyParsed.RedFlagWarningEn);
        Assert.Equal(SymptomRedFlagAnalyzer.DefaultEmergencyWarningAr, emergencyParsed.RedFlagWarningAr);
    }

    [Fact]
    public void Validator_RejectsInvalidRequests_AndNormalizesStructuredFields()
    {
        Assert.False(SymptomTriageValidator.Validate(null).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("   ", null, null)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("pain", null, null)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto(new string('a', 501), null, null)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", -1, null)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 121, null)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "other")).IsValid);

        // Structured field validation failures
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", Onset: "abrupt")).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", Duration: "years")).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", Severity: "critical")).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", FollowUpRound: -1)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", FollowUpRound: 3)).IsValid);

        var tooManyAssociated = Enumerable.Range(1, 13).Select(i => $"sym_{i}").ToList();
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", AssociatedSymptoms: tooManyAssociated)).IsValid);

        var tooManyAnswers = Enumerable.Range(1, 11)
            .Select(i => new FollowUpAnswerDto($"q{i}", "Question?", "Yes"))
            .ToList();
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", FollowUpAnswers: tooManyAnswers)).IsValid);

        var longSelectedAnswer = new List<FollowUpAnswerDto>
        {
            new("q1", "Question?", new string('x', 201))
        };
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", FollowUpAnswers: longSelectedAnswer)).IsValid);

        var longNote = new List<FollowUpAnswerDto>
        {
            new("q1", "Question?", "Yes", new string('n', 251))
        };
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache for two days", 30, "male", FollowUpAnswers: longNote)).IsValid);

        // Valid normalization of all structured fields
        var validStructured = SymptomTriageValidator.Validate(new SymptomTriageRequestDto(
            Symptoms: "  Persistent cough since Monday  ",
            Age: 40,
            Gender: "  FEMALE ",
            Onset: "  GRADUAL ",
            Duration: " FEW_DAYS ",
            Severity: " Moderate ",
            AssociatedSymptoms: [" Fever ", "fever", "  ", "DIZZINESS"],
            FollowUpRound: 1,
            FollowUpAnswers: [new FollowUpAnswerDto(" q1 ", " Dry or wet? ", " Dry ", "  worse at night  ")],
            ForceFinalResult: true));

        Assert.True(validStructured.IsValid);
        var normalized = validStructured.NormalizedRequest!;
        Assert.Equal("Persistent cough since Monday", normalized.Symptoms);
        Assert.Equal("female", normalized.Gender);
        Assert.Equal("gradual", normalized.Onset);
        Assert.Equal("few_days", normalized.Duration);
        Assert.Equal("moderate", normalized.Severity);
        Assert.Equal(["fever", "dizziness"], normalized.AssociatedSymptoms);
        Assert.Equal(1, normalized.FollowUpRound);
        Assert.True(normalized.ForceFinalResult);
        Assert.Single(normalized.FollowUpAnswers!);
        Assert.Equal("Dry", normalized.FollowUpAnswers![0].SelectedAnswer);
        Assert.Equal("worse at night", normalized.FollowUpAnswers![0].AdditionalNote);
    }

    [Fact]
    public void Validator_AcceptsSelectedSymptomIdsWithoutFreeText_AndValidatesCurrentDrugIds()
    {
        // SelectedSymptomIds allows empty free-text Symptoms
        var chipsOnly = SymptomTriageValidator.Validate(new SymptomTriageRequestDto(
            Symptoms: "   ",
            Age: 35,
            Gender: "male",
            SelectedSymptomIds: [12, 12, 5],
            CurrentDrugIds: [101, 202, 101]));

        Assert.True(chipsOnly.IsValid);
        Assert.Equal(string.Empty, chipsOnly.NormalizedRequest!.Symptoms);
        Assert.Equal([12, 5], chipsOnly.NormalizedRequest.SelectedSymptomIds);
        Assert.Equal([101, 202], chipsOnly.NormalizedRequest.CurrentDrugIds);

        // Rejects non-positive IDs and > 15 items
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("", null, null, SelectedSymptomIds: [0])).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache", null, null, CurrentDrugIds: [-3])).IsValid);

        var sixteenIds = Enumerable.Range(1, 16).ToList();
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("", null, null, SelectedSymptomIds: sixteenIds)).IsValid);
        Assert.False(SymptomTriageValidator.Validate(new SymptomTriageRequestDto("Headache", null, null, CurrentDrugIds: sixteenIds)).IsValid);
    }

    [Fact]
    public void RedFlagAnalyzer_TriggersFromResolvedSymptomEntities_WithoutFalsePositivesOnBlurredVision()
    {
        // 1. Critical flag on resolved Symptom forces emergency
        var chestSymptom = new Symptom
        {
            Id = 6,
            Code = "chest_pain",
            NameEn = "Chest Pain or Pressure",
            NameAr = "ألم أو ضغط في الصدر",
            BodySystem = "Cardiovascular",
            IsCriticalRedFlag = true
        };
        var reqChest = new SymptomTriageRequestDto(Symptoms: "", Age: 50, Gender: "male", SelectedSymptomIds: [6]);
        var chestFlag = SymptomRedFlagAnalyzer.Analyze(reqChest, [chestSymptom]);
        Assert.True(chestFlag.IsEmergency);
        Assert.Contains("symptom_red_flag:chest_pain", chestFlag.MatchedFlags);

        // 2. Compound rule via resolved Symptom entities (headache + neck_stiffness)
        var headacheSymptom = new Symptom
        {
            Id = 20,
            Code = "headache",
            NameEn = "Headache",
            NameAr = "صداع",
            BodySystem = "Neurological",
            IsCriticalRedFlag = false
        };
        var neckStiffnessSymptom = new Symptom
        {
            Id = 25,
            Code = "neck_stiffness",
            NameEn = "Neck Stiffness",
            NameAr = "تيبس أو تصلب الرقبة",
            BodySystem = "Neurological",
            IsCriticalRedFlag = true
        };
        var reqMeningeal = new SymptomTriageRequestDto("", 24, null, SelectedSymptomIds: [20, 25]);
        var meningealFlag = SymptomRedFlagAnalyzer.Analyze(reqMeningeal, [headacheSymptom, neckStiffnessSymptom]);
        Assert.True(meningealFlag.IsEmergency);
        Assert.Contains("compound_meningeal_sign", meningealFlag.MatchedFlags);

        // 3. Gradual headache + blurred_vision chip must NOT false-trigger emergency
        var blurredVisionSymptom = new Symptom
        {
            Id = 8,
            Code = "blurred_vision",
            NameEn = "Blurred Vision",
            NameAr = "زغللة أو غباشة في الرؤية",
            BodySystem = "Ophthalmic",
            IsCriticalRedFlag = false
        };
        var reqMigraine = new SymptomTriageRequestDto(
            Symptoms: "Recurring migraine",
            Age: 30,
            Gender: "female",
            Onset: "gradual",
            Severity: "moderate",
            SelectedSymptomIds: [20, 8]);
        var migraineFlag = SymptomRedFlagAnalyzer.Analyze(reqMigraine, [headacheSymptom, blurredVisionSymptom]);
        Assert.False(migraineFlag.IsEmergency);
        Assert.Empty(migraineFlag.MatchedFlags);
    }

    [Fact]
    public void FinalizeResponse_AttachesDrugSideEffectAlerts_AndUpgradesRoutineToSoonForSeriousAlert()
    {
        var req = new SymptomTriageRequestDto(
            Symptoms: "Dry persistent cough",
            Age: 55,
            Gender: "male",
            SelectedSymptomIds: [12],
            CurrentDrugIds: [500],
            FollowUpRound: 0,
            ForceFinalResult: true);

        var routineLlm = BuildSampleResponse(urgencyLevel: "routine", needsFollowUp: false);
        var noRedFlag = SymptomRedFlagAnalyzer.Analyze(req);

        var seriousAlert = new DrugSideEffectAlertDto(
            DrugId: 500,
            DrugNameEn: "ZESTRIL 10MG",
            DrugNameAr: "زيستريل 10 مجم",
            ActiveIngredientName: "LISINOPRIL",
            SymptomId: 12,
            SymptomCode: "dry_cough",
            SymptomNameEn: "Dry Cough",
            SymptomNameAr: "كحة ناشفة",
            Severity: "Serious");

        var finalized = SymptomSpecialtyTriageHandler.FinalizeResponse(
            routineLlm,
            req,
            noRedFlag,
            [seriousAlert]);

        Assert.Equal("soon", finalized.UrgencyLevel);
        Assert.Single(finalized.DrugSideEffectAlerts);
        Assert.Equal("LISINOPRIL", finalized.DrugSideEffectAlerts[0].ActiveIngredientName);
        Assert.False(finalized.EmergencyOverrideApplied);
    }

    private static SymptomTriageResponseDto BuildSampleResponse(string urgencyLevel, bool needsFollowUp) => new(
        UrgencyLevel: urgencyLevel,
        PrimarySpecialtyEn: "Internal Medicine",
        PrimarySpecialtyAr: "باطنة",
        SecondarySpecialtyEn: null,
        SecondarySpecialtyAr: null,
        ReasoningEn: "General clinical evaluation.",
        ReasoningAr: "تقييم سريري عام.",
        RedFlagWarningEn: null,
        RedFlagWarningAr: null,
        QuestionsForDoctorEn: ["Q1", "Q2"],
        QuestionsForDoctorAr: ["س1", "س2"],
        DisclaimerEn: SymptomSpecialtyTriageHandler.TriageDisclaimerEn,
        DisclaimerAr: SymptomSpecialtyTriageHandler.TriageDisclaimerAr,
        EmergencyOverrideApplied: false,
        NeedsFollowUp: needsFollowUp,
        CurrentRound: 0,
        MaxRounds: 2,
        FollowUpQuestions: needsFollowUp
            ? [new FollowUpQuestionDto("q1", "Does it worsen after eating?", "هل يزداد بعد الأكل؟", ["Yes", "No"], ["نعم", "لا"])]
            : Array.Empty<FollowUpQuestionDto>(),
        ConfidenceLevel: "medium",
        PossibleConsiderationsEn: ["Discussing symptom triggers with your physician"],
        PossibleConsiderationsAr: ["مناقشة محفزات الأعراض مع الطبيب"],
        MatchedRiskRuleEn: null,
        MatchedRiskRuleAr: null);
}
