namespace Agzakhana.Application.DTOs.Orders;

public record OptimizeOrderRequestDto(
    List<int> DrugIds,
    bool AllowAlternatives = true,
    bool ForceRefresh = false,
    double? Lat = null,
    double? Lng = null,
    bool PickupOnly = false);
