using Agzakhana.Application.DTOs.Common;

namespace Agzakhana.Application.DTOs.Drugs;

public record DrugAlternativesResponseDto(
    DrugDetailsDto TargetDrug,
    string MatchType,
    string? Note,
    PagedResultDto<GroupedDrugCardDto> Alternatives);
