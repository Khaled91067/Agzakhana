namespace Agzakhana.Application.DTOs.Orders;

public record UnfulfilledDrugDto(
    int DrugId,
    string CommercialNameEn,
    string CommercialNameAr,
    string Reason);
