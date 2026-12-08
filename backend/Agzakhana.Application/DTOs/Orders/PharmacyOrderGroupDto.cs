namespace Agzakhana.Application.DTOs.Orders;

public record PharmacyOrderGroupDto(
    int PharmacyId,
    string PharmacyName,
    decimal DeliveryFeeEgp,
    decimal DrugsSubtotalEgp,
    decimal TotalWithDeliveryEgp,
    List<PlannedDrugItemDto> Items);
