using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/symptoms")]
public class SymptomsController : ControllerBase
{
    private readonly ISymptomService _symptomService;

    public SymptomsController(ISymptomService symptomService)
    {
        _symptomService = symptomService;
    }

    [HttpGet("search")]
    [ProducesResponseType(typeof(IReadOnlyList<SymptomSearchItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SymptomSearchItemDto>>> Search(
        [FromQuery] string? q,
        [FromQuery] int limit = 10,
        CancellationToken ct = default)
    {
        var results = await _symptomService.SearchAsync(q ?? string.Empty, limit, ct);
        return Ok(results);
    }

    [HttpGet("quick-picks")]
    [ProducesResponseType(typeof(IReadOnlyList<SymptomSearchItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SymptomSearchItemDto>>> GetQuickPicks(CancellationToken ct = default)
    {
        var items = await _symptomService.GetQuickPicksAsync(ct);
        return Ok(items);
    }
}
