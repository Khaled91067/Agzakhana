using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController : ControllerBase
{
    private readonly IOrderOptimizerService _orderOptimizerService;

    public OrdersController(IOrderOptimizerService orderOptimizerService)
    {
        _orderOptimizerService = orderOptimizerService;
    }

    [HttpPost("optimize")]
    [ProducesResponseType(typeof(OptimizeOrderResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OptimizeOrderResponseDto>> Optimize(
        [FromBody] OptimizeOrderRequestDto? request,
        CancellationToken ct = default)
    {
        if (request is null || request.DrugIds is null || request.DrugIds.Count == 0)
        {
            return BadRequest(new { error = "At least one drug ID is required to optimize a prescription." });
        }

        try
        {
            var result = await _orderOptimizerService.OptimizeAsync(request, ct);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("sample-prescriptions")]
    [ProducesResponseType(typeof(List<SamplePrescriptionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<SamplePrescriptionDto>>> GetSamplePrescriptions(
        CancellationToken ct = default)
    {
        var samples = await _orderOptimizerService.GetSamplePrescriptionsAsync(ct);
        return Ok(samples);
    }
}
