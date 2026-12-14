namespace Agzakhana.Application.DTOs.Orders;

public record OptimizeOrderResponseDto(
    decimal TotalDrugsCostEgp,
    int PharmaciesCount,
    decimal EstimatedSavingsEgp,
    List<PharmacyOrderGroupDto> PharmacyOrders,
    List<UnfulfilledDrugDto> UnfulfilledDrugs);
