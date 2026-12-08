using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.DTOs.Common;
using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Controllers;

[ApiController]
[Route("api/drugs")]
public class DrugsController : ControllerBase
{
    private readonly IDrugService _drugService;
    private readonly IAvailabilityService _availabilityService;
    private readonly IDrugImageProxyService _drugImageProxyService;

    public DrugsController(
        IDrugService drugService,
        IAvailabilityService availabilityService,
        IDrugImageProxyService drugImageProxyService)
    {
        _drugService = drugService;
        _availabilityService = availabilityService;
        _drugImageProxyService = drugImageProxyService;
    }

    [HttpGet("popular")]
    [ProducesResponseType(typeof(IReadOnlyList<GroupedDrugCardDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<GroupedDrugCardDto>>> GetPopular(CancellationToken ct = default)
    {
        var brands = await _drugService.GetPopularBrandsAsync(ct);
        return Ok(brands);
    }

    [HttpGet("search")]
    [ProducesResponseType(typeof(PagedResultDto<GroupedDrugCardDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResultDto<GroupedDrugCardDto>>> Search(
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        var results = await _drugService.SearchGroupedAsync(q ?? string.Empty, page, pageSize, ct);
        return Ok(results);
    }

    [HttpGet("{id:int:min(1)}")]
    [ProducesResponseType(typeof(DrugDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DrugDetailsDto>> GetById(int id, CancellationToken ct = default)
    {
        var drug = await _drugService.GetByIdAsync(id, ct);
        if (drug is null)
        {
            return NotFound();
        }

        return Ok(drug);
    }

    [HttpGet("{id:int:min(1)}/image")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetImage(int id, CancellationToken ct = default)
    {
        var image = await _drugImageProxyService.GetDrugImageAsync(id, ct);
        if (image is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet("{id:int:min(1)}/alternatives")]
    [ProducesResponseType(typeof(DrugAlternativesResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DrugAlternativesResponseDto>> GetAlternatives(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        [FromQuery] bool cheaperOnly = false,
        [FromQuery] bool exactConcentration = false,
        CancellationToken ct = default)
    {
        var result = await _drugService.GetAlternativesAsync(
            id,
            page,
            pageSize,
            cheaperOnly,
            exactConcentration,
            ct);
        if (result is null)
        {
            return NotFound();
        }

        return Ok(result);
    }

    [HttpGet("{id:int:min(1)}/availability")]
    [ProducesResponseType(typeof(DrugAvailabilityResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DrugAvailabilityResponseDto>> GetAvailability(
        int id,
        [FromQuery] bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var result = await _availabilityService.GetDrugAvailabilityAsync(id, forceRefresh, ct);
        if (result is null)
        {
            return NotFound();
        }

        return Ok(result);
    }
}
