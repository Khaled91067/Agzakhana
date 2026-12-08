using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Controllers;

[ApiController]
[Route("api/admin/brands")]
public class AdminBrandsController : ControllerBase
{
    private static readonly SemaphoreSlim BackfillLock = new(1, 1);

    private readonly IDrugBrandBackfillService _backfillService;

    public AdminBrandsController(IDrugBrandBackfillService backfillService)
    {
        _backfillService = backfillService;
    }

    [HttpPost("backfill")]
    [ProducesResponseType(typeof(BrandBackfillResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Backfill(CancellationToken ct = default)
    {
        if (!await BackfillLock.WaitAsync(0, ct))
        {
            return Conflict(new
            {
                message = "A brand backfill job is already in progress."
            });
        }

        try
        {
            var result = await _backfillService.BackfillAsync(ct);
            return Ok(result);
        }
        finally
        {
            BackfillLock.Release();
        }
    }
}
