namespace Agzakhana.Application.DTOs.Availability;

public sealed record DrugAvailabilityTargetDto(
    int Id,
    string CommercialNameEn,
    string CommercialNameAr,
    string? Concentration,
    decimal? ReferencePriceEgp,
    string? ImageUrl);
