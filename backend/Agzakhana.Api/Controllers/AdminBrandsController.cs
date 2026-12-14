using Agzakhana.Api.Concurrency;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/admin/brands")]
public class AdminBrandsController : ControllerBase
{
    private readonly IDrugBrandBackfillService _backfillService;

    public AdminBrandsController(IDrugBrandBackfillService backfillService)
    {
        _backfillService = backfillService;
    }

    [HttpPost("backfill")]
    [ProducesResponseType(typeof(BrandBackfillResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Backfill(CancellationToken ct = default) =>
        AdminJobGate.TryRunAsync(
            "brands-backfill",
            "A brand backfill job is already in progress.",
            async () =>
            {
                var result = await _backfillService.BackfillAsync(ct);
                return Ok(result);
            },
            ct);
}
