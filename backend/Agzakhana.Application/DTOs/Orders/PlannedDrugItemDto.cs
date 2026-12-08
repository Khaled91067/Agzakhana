namespace Agzakhana.Application.DTOs.Orders;

public record PlannedDrugItemDto(
    int RequestedDrugId,
    string RequestedDrugNameEn,
    string RequestedDrugNameAr,
    bool IsSubstituted,
    int FulfilledDrugId,
    string FulfilledDrugNameEn,
    string FulfilledDrugNameAr,
    decimal UnitPriceEgp,
    string? ProductUrl);
