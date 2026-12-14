namespace Agzakhana.Application.DTOs.Symptoms;

public record SymptomSearchItemDto(
    int Id,
    string Code,
    string NameEn,
    string NameAr,
    string BodySystem,
    bool IsCriticalRedFlag);

public record SymptomSearchDocument(
    int Id,
    string Code,
    string NameEn,
    string NameAr,
    string? SynonymsEn,
    string? SynonymsAr,
    string BodySystem,
    bool IsCriticalRedFlag);

public record DrugSideEffectDto(
    int SymptomId,
    string Code,
    string NameEn,
    string NameAr,
    string Severity,
    string BodySystem);

public record SideEffectMappingResultDto(
    int IngredientsProcessed,
    int LinksCreated,
    int DroppedUnknownCodes,
    int BatchesRun,
    int RemainingUnmapped);
