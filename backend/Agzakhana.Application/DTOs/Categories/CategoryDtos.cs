using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.DTOs.Categories;

public record CategoryDto(
    int Id,
    string Slug,
    string NameEn,
    string NameAr,
    string Icon,
    int DisplayOrder,
    int DrugCount);

public record CategoryDrugsResponseDto(
    CategoryDto Category,
    PagedResultDto<GroupedDrugCardDto> Drugs);

public record CategoryClassificationResultDto(
    int DistinctIngredientsProcessed,
    int DrugsUpdated,
    int BatchesRun,
    int RemainingUnclassified);
