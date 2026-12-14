using System.Net;
using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Application.Services;
using Agzakhana.Application.Validation;
using Agzakhana.Core.Entities;
using Agzakhana.Infrastructure.AI;
using Agzakhana.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Agzakhana.Tests;

public sealed class AiEfficiencyAndRefactoringTests
{
    private static GeminiApiClient CreateNoKeyGeminiClient()
    {
        var opts = Options.Create(new GeminiOptions
        {
            ApiKey = string.Empty,
            Model = "gemini-2.5-flash-lite",
            PrimaryModel = "gemini-2.5-flash",
            FallbackModel = "gemini-2.5-pro"
        });
        return new GeminiApiClient(new StubHttpClientFactory(), opts, NullLogger<GeminiApiClient>.Instance);
    }

    private static IBoundedMemoryCache CreateCache() => new BoundedMemoryCache(1024);

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    // -------------------------------------------------------------------------
    // 1. Local-first short-circuits & canonical cache normalization
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SymptomTriage_EmergencyRedFlag_ShortCircuitsWithoutCallingGemini()
    {
        var handler = new SymptomSpecialtyTriageHandler(
            CreateNoKeyGeminiClient(),
            new StubSymptomRepository(),
            CreateCache(),
            NullLogger<SymptomSpecialtyTriageHandler>.Instance);

        var request = new SymptomTriageRequestDto(
            Symptoms: "Severe crushing chest pain radiating to my left arm with sweating",
            Age: 58,
            Gender: "male",
            Onset: "sudden",
            Duration: "less_than_24h",
            Severity: "severe");

        // No API key is configured; if Gemini were called, EnsureApiKeyConfigured() would throw.
        var result = await handler.SuggestSpecialtyAsync(request);

        Assert.Equal("emergency", result.UrgencyLevel);
        Assert.True(result.EmergencyOverrideApplied);
        Assert.False(result.NeedsFollowUp);
        Assert.Equal("Emergency Medicine", result.PrimarySpecialtyEn);
    }

    [Fact]
    public void SymptomTriage_UnambiguousChipOnly_ResolvesLocallyWithoutAi()
    {
        var request = new SymptomTriageRequestDto(
            Symptoms: string.Empty,
            Age: 34,
            Gender: null,
            Severity: "mild",
            SelectedSymptomIds: [10]);

        var resolvedSymptoms = new List<Symptom>
        {
            new() { Id = 10, Code = "skin_rash", NameEn = "Skin Rash", NameAr = "طفح جلدي", BodySystem = "Dermatological" }
        };

        var resolved = SymptomSpecialtyTriageHandler.TryResolveLocalSingleSpecialty(
            request,
            resolvedSymptoms,
            Array.Empty<DrugSideEffectAlertDto>(),
            currentRound: 0,
            out var response);

        Assert.True(resolved);
        Assert.NotNull(response);
        Assert.Equal("Dermatology", response!.PrimarySpecialtyEn);
        Assert.Equal("routine", response.UrgencyLevel);
        Assert.False(response.NeedsFollowUp);
    }

    [Fact]
    public void SymptomTriage_MixedSpecialtiesOrFreeText_DoesNotResolveLocally()
    {
        var withText = new SymptomTriageRequestDto(
            Symptoms: "Itchy rash after starting a new antibiotic",
            Age: null,
            Gender: null,
            SelectedSymptomIds: [10]);
        var rash = new List<Symptom>
        {
            new() { Id = 10, Code = "skin_rash", NameEn = "Skin Rash", NameAr = "طفح جلدي", BodySystem = "Dermatological" }
        };

        Assert.False(SymptomSpecialtyTriageHandler.TryResolveLocalSingleSpecialty(
            withText, rash, Array.Empty<DrugSideEffectAlertDto>(), 0, out _));

        var multiSystem = new SymptomTriageRequestDto(
            Symptoms: string.Empty,
            Age: null,
            Gender: null,
            SelectedSymptomIds: [10, 11]);
        var mixedSymptoms = new List<Symptom>
        {
            new() { Id = 10, Code = "skin_rash", NameEn = "Skin Rash", NameAr = "طفح جلدي", BodySystem = "Dermatological" },
            new() { Id = 11, Code = "blurred_vision", NameEn = "Blurred Vision", NameAr = "زغللة في العين", BodySystem = "Ophthalmological" }
        };

        Assert.False(SymptomSpecialtyTriageHandler.TryResolveLocalSingleSpecialty(
            multiSystem, mixedSymptoms, Array.Empty<DrugSideEffectAlertDto>(), 0, out _));
    }

    [Fact]
    public void SymptomTriage_BuildCacheKey_NormalizesArabicVariantsAndSortsFollowUpAnswers()
    {
        var reqA = new SymptomTriageRequestDto(
            Symptoms: "  ألم  شديد   في المعدة  ",
            Age: null,
            Gender: null,
            FollowUpRound: 1,
            FollowUpAnswers:
            [
                new FollowUpAnswerDto("q2", "Q2", "Yes", null),
                new FollowUpAnswerDto("q1", "Q1", "After meals", null)
            ]);

        var reqB = new SymptomTriageRequestDto(
            Symptoms: "الم شديد في المعده",
            Age: null,
            Gender: null,
            FollowUpRound: 1,
            FollowUpAnswers:
            [
                new FollowUpAnswerDto("q1", "Q1", "After meals", null),
                new FollowUpAnswerDto("q2", "Q2", "Yes", null)
            ]);

        var keyA = SymptomSpecialtyTriageHandler.BuildCacheKey(reqA);
        var keyB = SymptomSpecialtyTriageHandler.BuildCacheKey(reqB);

        Assert.Equal(keyA, keyB);
    }

    [Fact]
    public async Task DrugInteractionChecker_SameActiveIngredientBrands_ShortCircuitsLocally()
    {
        var drugs = new List<Drug>
        {
            new() { Id = 1, CommercialNameEn = "Panadol 500mg", NormalizedIngredientsKey = "PARACETAMOL", Route = "Oral" },
            new() { Id = 2, CommercialNameEn = "Abimol 500mg", NormalizedIngredientsKey = "PARACETAMOL", Route = "Oral" }
        };

        var handler = new DrugInteractionCheckerHandler(
            CreateNoKeyGeminiClient(),
            new StubDrugRepository(drugs),
            CreateCache(),
            NullLogger<DrugInteractionCheckerHandler>.Instance);

        // No API key is configured; local short-circuit must handle duplicate-formula pairs cleanly.
        var result = await handler.CheckInteractionsAsync([1, 2]);

        Assert.Equal("high", result.OverallRisk);
        Assert.NotEmpty(result.Interactions);
        Assert.Contains(result.Interactions, i => i.Severity == "high");
    }

    [Fact]
    public void DrugInteractionChecker_CanonicalFormulaCacheKey_MatchesGenericEquivalentsRegardlessOfOrder()
    {
        var pairA = new List<Drug>
        {
            new() { Id = 1, CommercialNameEn = "Panadol", NormalizedIngredientsKey = "PARACETAMOL", Route = "Oral" },
            new() { Id = 2, CommercialNameEn = "Brufen", NormalizedIngredientsKey = "IBUPROFEN", Route = "Oral" }
        };
        var pairB = new List<Drug>
        {
            new() { Id = 99, CommercialNameEn = "Marcofen", NormalizedIngredientsKey = "IBUPROFEN", Route = "Oral" },
            new() { Id = 100, CommercialNameEn = "Abimol", NormalizedIngredientsKey = "PARACETAMOL", Route = "Oral" }
        };

        Assert.Equal(
            DrugInteractionCheckerHandler.BuildCanonicalFormulaCacheKey(pairA),
            DrugInteractionCheckerHandler.BuildCanonicalFormulaCacheKey(pairB));
    }

    [Theory]
    [InlineData("Antibiotic / Penicillin", "antibiotics")]
    [InlineData("NSAID Analgesic", "pain-fever")]
    [InlineData("Proton Pump Inhibitor", "gastrointestinal")]
    [InlineData("Oral Antidiabetic", "diabetes")]
    [InlineData("Ophthalmic Drops", "eye-ear")]
    [InlineData("Unknown Proprietary Blend", null)]
    public void CategoryClassifier_TryMapDrugClassToCategorySlug_MapsKnownClassesLocally(
        string drugClass,
        string? expectedSlug)
    {
        Assert.Equal(expectedSlug, GeminiDrugCategoryClassifierService.TryMapDrugClassToCategorySlug(drugClass));
    }

    [Theory]
    [InlineData("I am 39 and have a mild headache for 2 days")]
    [InlineData("عمري 40 سنة وعندي صداع بسيط")]
    [InlineData("Mild headache for 40 minutes after work")]
    public void RedFlagAnalyzer_DoesNotFalsePositiveEmergency_OnAgeOrDuration39Or40WithHeadache(string symptoms)
    {
        var result = SymptomRedFlagAnalyzer.Analyze(symptoms);

        Assert.False(result.IsEmergency);
        Assert.Empty(result.MatchedFlags);
    }

    [Theory]
    [InlineData("Headache with fever 39.5 C since morning")]
    [InlineData("صداع مع حرارة 40 درجة")]
    [InlineData("Headache and temp 40")]
    public void RedFlagAnalyzer_StillFlagsEmergency_OnTemperature39Or40WithHeadache(string symptoms)
    {
        var result = SymptomRedFlagAnalyzer.Analyze(symptoms);

        Assert.True(result.IsEmergency);
        Assert.Contains("compound_meningeal_sign", result.MatchedFlags);
    }

    // -------------------------------------------------------------------------
    // 2. Non-poisoning cache behavior & Gemini retry/fallback hygiene
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("{not valid json")]
    public void SymptomTriageResponseParser_TryParse_ReturnsFalseOnMalformedOrEmptyJson(string rawJson)
    {
        var ok = SymptomTriageResponseParser.TryParse(rawJson, out var fallback);

        Assert.False(ok);
        Assert.NotNull(fallback);
        Assert.Equal("Internal Medicine / Family Medicine", fallback.PrimarySpecialtyEn);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{broken json")]
    public void DrugInteractionChecker_TryParseInteractionResponse_ReturnsFalseOnMalformedOrEmptyJson(string rawJson)
    {
        var handler = new DrugInteractionCheckerHandler(
            CreateNoKeyGeminiClient(),
            new StubDrugRepository(Array.Empty<Drug>()),
            CreateCache(),
            NullLogger<DrugInteractionCheckerHandler>.Instance);

        var ok = handler.TryParseInteractionResponse(rawJson, out var fallback);

        Assert.False(ok);
        Assert.NotNull(fallback);
        Assert.Equal("none", fallback.OverallRisk);
    }

    [Fact]
    public void GeminiApiClient_ShouldFallbackToNextModel_NeverBurnsQuotaOnAuthOrBadImageErrors()
    {
        Assert.False(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Unauthorized", HttpStatusCode.Unauthorized, "Unauthorized")));
        Assert.False(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Forbidden", HttpStatusCode.Forbidden, "Forbidden")));
        Assert.False(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Invalid key", HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"API key not valid. API_KEY_INVALID\"}}")));
        Assert.False(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Bad image", HttpStatusCode.BadRequest, "Unable to process input image")));

        Assert.True(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Quota", HttpStatusCode.TooManyRequests, "RESOURCE_EXHAUSTED")));
        Assert.True(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Unavailable", HttpStatusCode.ServiceUnavailable, "Overloaded")));
        Assert.True(GeminiApiClient.ShouldFallbackToNextModel(
            new GeminiApiException("Not found", HttpStatusCode.NotFound, "Model not found")));
    }

    [Fact]
    public void GeminiApiClient_GetOrderedTextModels_ExcludesProFallbackModel()
    {
        var client = CreateNoKeyGeminiClient();
        var models = client.GetOrderedTextModels();

        Assert.Equal(["gemini-2.5-flash-lite", "gemini-2.5-flash"], models);
        Assert.DoesNotContain("gemini-2.5-pro", models);
    }

    // -------------------------------------------------------------------------
    // 3. Magic-byte image signature validation
    // -------------------------------------------------------------------------

    [Fact]
    public void ImageSignatureValidator_AcceptsValidJpegPngWebp_AndRejectsSpoofedBytes()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
        byte[] webp = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];
        byte[] spoofedText = "<html>not an image</html>"u8.ToArray();
        byte[] tooShort = [0xFF, 0xD8, 0xFF];

        Assert.True(ImageSignatureValidator.HasValidSignature(jpeg, "image/jpeg"));
        Assert.True(ImageSignatureValidator.HasValidSignature(png, "image/png"));
        Assert.True(ImageSignatureValidator.HasValidSignature(webp, "image/webp"));

        Assert.False(ImageSignatureValidator.HasValidSignature(spoofedText, "image/jpeg"));
        Assert.False(ImageSignatureValidator.HasValidSignature(png, "image/jpeg"));
        Assert.False(ImageSignatureValidator.HasValidSignature(tooShort, "image/jpeg"));
        Assert.False(ImageSignatureValidator.HasValidSignature(jpeg, "image/gif"));
    }

    // -------------------------------------------------------------------------
    // 4. PharmacySubsetSolver pure combinatorial tests
    // -------------------------------------------------------------------------

    [Fact]
    public void PharmacySubsetSolver_FindsCheapestSubsetAndBreaksTiesByPharmacyCountThenProximity()
    {
        var phNear = MakeOffer(1, "Near", 50m, isOnlineOnly: false, distanceKm: 1.2);
        var phFar = MakeOffer(2, "Far", 50m, isOnlineOnly: false, distanceKm: 8.5);
        var phOnline = MakeOffer(3, "Online", 50m, isOnlineOnly: true, distanceKm: null);

        var drugs = new List<FulfillableDrug>
        {
            new(10, "Drug A", "دواء أ", false, 10, "Drug A", "دواء أ",
                new Dictionary<int, PharmacyAvailabilityItemDto>
                {
                    [1] = phNear,
                    [2] = phFar,
                    [3] = phOnline
                }),
            new(20, "Drug B", "دواء ب", false, 20, "Drug B", "دواء ب",
                new Dictionary<int, PharmacyAvailabilityItemDto>
                {
                    [1] = phNear with { LivePriceEgp = 40m },
                    [2] = phFar with { LivePriceEgp = 40m },
                    [3] = phOnline with { LivePriceEgp = 40m }
                })
        };

        var (best, worst) = PharmacySubsetSolver.FindBestPlan(drugs, [phNear, phFar, phOnline]);

        Assert.NotNull(best);
        Assert.Equal(90m, best!.TotalDrugsCost);
        Assert.Equal(90m, worst);
        Assert.Equal(1, best.PharmaciesUsed);
        Assert.True(best.AssignmentsByPharmacyId.ContainsKey(1)); // Nearest physical pharmacy wins tie
    }

    [Fact]
    public void PharmacySubsetSolver_ThrowsWhenExceedingMaxExactPharmacies()
    {
        var pharmacies = Enumerable.Range(1, PharmacySubsetSolver.MaxExactOptimizationPharmacies + 1)
            .Select(id => MakeOffer(id, $"P{id}", 10m, false, 1.0))
            .ToList();

        var drug = new FulfillableDrug(
            1, "Drug", "دواء", false, 1, "Drug", "دواء",
            pharmacies.ToDictionary(p => p.PharmacyId));

        Assert.Throws<InvalidOperationException>(() =>
            PharmacySubsetSolver.FindBestPlan([drug], pharmacies));
    }

    private static PharmacyAvailabilityItemDto MakeOffer(
        int pharmacyId,
        string name,
        decimal price,
        bool isOnlineOnly,
        double? distanceKm) =>
        new(
            PharmacyId: pharmacyId,
            PharmacyName: name,
            ScraperKey: name.ToLowerInvariant(),
            IsOnlineOnly: isOnlineOnly,
            IsAvailable: true,
            LivePriceEgp: price,
            ProductUrl: $"https://example.com/{pharmacyId}",
            LastCheckedAt: DateTime.UtcNow,
            FromCache: false,
            StatusNote: "In stock",
            NearestDistanceKm: distanceKm);

    private sealed class StubSymptomRepository : ISymptomRepository
    {
        public Task<List<Symptom>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
            Task.FromResult(new List<Symptom>());
        public Task<List<SymptomSearchItemDto>> GetByCodesAsync(IReadOnlyList<string> codes, CancellationToken ct = default) =>
            Task.FromResult(new List<SymptomSearchItemDto>());
        public Task<List<SymptomSearchItemDto>> SearchFallbackAsync(string query, int limit = 10, CancellationToken ct = default) =>
            Task.FromResult(new List<SymptomSearchItemDto>());
        public Task<List<SymptomSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<SymptomSearchDocument>());
        public Task<(IReadOnlyList<DrugSideEffectDto> Common, IReadOnlyList<DrugSideEffectDto> Serious)> GetSideEffectsByDrugIdAsync(
            int drugId, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<DrugSideEffectDto>, IReadOnlyList<DrugSideEffectDto>)>((Array.Empty<DrugSideEffectDto>(), Array.Empty<DrugSideEffectDto>()));
        public Task<IReadOnlyList<DrugSideEffectAlertDto>> FindDrugSideEffectAlertsAsync(
            IReadOnlyCollection<int> drugIds, IReadOnlyCollection<int> symptomIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DrugSideEffectAlertDto>>(Array.Empty<DrugSideEffectAlertDto>());
    }

    private sealed class StubDrugRepository : IDrugRepository
    {
        private readonly IReadOnlyList<Drug> _drugs;
        public StubDrugRepository(IReadOnlyList<Drug> drugs) => _drugs = drugs;

        public Task<(List<Drug> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult((new List<Drug>(), 0));
        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> SearchGroupedBrandsAsync(string query, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult((new List<GroupedDrugCardDto>(), 0));
        public Task<List<GroupedDrugCardDto>> GetGroupedBrandsByDrugIdsAsync(IReadOnlyList<int> orderedDrugIds, CancellationToken ct = default) =>
            Task.FromResult(new List<GroupedDrugCardDto>());
        public Task<List<DrugVariantDto>> GetSiblingVariantsAsync(int brandId, CancellationToken ct = default) =>
            Task.FromResult(new List<DrugVariantDto>());
        public Task<Drug?> GetByIdWithIngredientsAsync(int id, CancellationToken ct = default) =>
            Task.FromResult(_drugs.FirstOrDefault(d => d.Id == id));
        public Task<DrugAvailabilityTargetDto?> GetAvailabilityTargetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<DrugAvailabilityTargetDto?>(null);
        public Task<List<Drug>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
            Task.FromResult(_drugs.Where(d => ids.Contains(d.Id)).ToList());
        public Task<(List<GroupedDrugCardDto> Items, int TotalCount)> GetGroupedAlternativesAsync(
            int excludeDrugId, string normalizedIngredientsKey, string? concentration, string? route,
            decimal? targetPriceEgp, bool cheaperOnly, int page, int pageSize, CancellationToken ct = default) =>
            Task.FromResult((new List<GroupedDrugCardDto>(), 0));
        public Task<List<DrugSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default) =>
            Task.FromResult(new List<DrugSearchDocument>());
        public Task<string?> GetImageUrlByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);
        public Task UpdateDrugImageUrlIfEmptyAsync(int drugId, string imageUrl, CancellationToken ct = default) =>
            Task.CompletedTask;
    }
}
