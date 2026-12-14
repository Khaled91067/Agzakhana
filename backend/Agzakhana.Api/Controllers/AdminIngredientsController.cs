using Agzakhana.Api.Concurrency;
using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/admin/ingredients")]
public class AdminIngredientsController : ControllerBase
{
    private readonly IIngredientSideEffectMapperService _mapperService;

    public AdminIngredientsController(IIngredientSideEffectMapperService mapperService)
    {
        _mapperService = mapperService;
    }

    [HttpPost("map-side-effects")]
    [ProducesResponseType(typeof(SideEffectMappingResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public Task<IActionResult> MapSideEffects(
        [FromQuery] bool forceRemap = false,
        [FromQuery] int? maxBatches = null,
        CancellationToken ct = default) =>
        AdminJobGate.TryRunAsync(
            "ingredients-map-side-effects",
            "An active-ingredient side-effect mapping job is already in progress.",
            async () =>
            {
                var result = await _mapperService.MapUnmappedIngredientsAsync(forceRemap, maxBatches, ct);
                return Ok(result);
            },
            ct);
}
