namespace Agzakhana.Application.DTOs.Availability;

public record DrugAvailabilityResponseDto(
    int DrugId,
    string CommercialNameEn,
    string CommercialNameAr,
    string SearchQueryUsed,
    decimal? ReferencePriceEgp,
    List<PharmacyAvailabilityItemDto> Pharmacies,
    string? ImageUrl = null);
