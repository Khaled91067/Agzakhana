using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.DTOs.AI;

public record PrescriptionScanResponseDto(
    IReadOnlyList<ExtractedPrescriptionItemDto> Items,
    string? Notes,
    string Disclaimer);

public record ExtractedPrescriptionItemDto(
    string RawText,
    string ExtractedName,
    string? Dosage,
    string? Frequency,
    string Confidence,
    IReadOnlyList<DrugSearchItemDto> MatchedDrugs);

public record InteractionCheckRequestDto(
    IReadOnlyList<int> DrugIds);

public record InteractionCheckResponseDto(
    string OverallRisk,
    IReadOnlyList<DrugInteractionDto> Interactions,
    string SummaryEn,
    string SummaryAr,
    string Disclaimer);

public record DrugInteractionDto(
    string DrugA,
    string DrugB,
    string Severity,
    string DescriptionEn,
    string DescriptionAr,
    string RecommendationEn,
    string RecommendationAr);
