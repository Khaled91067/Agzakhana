namespace Agzakhana.Application.DTOs.Orders;

public record PharmacyOrderGroupDto(
    int PharmacyId,
    string PharmacyName,
    string ScraperKey,
    bool IsOnlineOnly,
    double? NearestDistanceKm,
    decimal DrugsSubtotalEgp,
    List<PlannedDrugItemDto> Items);
