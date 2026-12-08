namespace Agzakhana.Application.DTOs.Orders;

public record OptimizeOrderResponseDto(
    decimal TotalDrugsCostEgp,
    decimal TotalDeliveryFeesEgp,
    decimal GrandTotalEgp,
    int PharmaciesCount,
    decimal EstimatedSavingsEgp,
    List<PharmacyOrderGroupDto> PharmacyOrders,
    List<UnfulfilledDrugDto> UnfulfilledDrugs);
