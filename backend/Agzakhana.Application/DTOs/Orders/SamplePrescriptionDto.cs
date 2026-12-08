using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.DTOs.Orders;

public record SamplePrescriptionDto(
    string Id,
    string Title,
    string TitleAr,
    string Description,
    string DescriptionAr,
    List<DrugSearchItemDto> Drugs);
