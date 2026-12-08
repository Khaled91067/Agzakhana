using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.Interfaces;
using Agzakhana.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Agzakhana.Controllers;

[ApiController]
[Route("api/admin/categories")]
public class AdminCategoriesController : ControllerBase
{
    private static readonly SemaphoreSlim ClassifyLock = new(1, 1);

    private readonly IDrugCategoryClassifierService _classifierService;
    private readonly IMemoryCache _memoryCache;

    public AdminCategoriesController(
        IDrugCategoryClassifierService classifierService,
        IMemoryCache memoryCache)
    {
        _classifierService = classifierService;
        _memoryCache = memoryCache;
    }

    [HttpPost("classify")]
    [ProducesResponseType(typeof(CategoryClassificationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Classify(
        [FromQuery] bool forceReclassify = false,
        [FromQuery] int? maxBatches = null,
        CancellationToken ct = default)
    {
        if (!await ClassifyLock.WaitAsync(0, ct))
        {
            return Conflict(new
            {
                message = "A category classification job is already in progress."
            });
        }

        try
        {
            var result = await _classifierService.ClassifyUnclassifiedDrugsAsync(forceReclassify, maxBatches, ct);
            _memoryCache.Remove(CategoryRepository.AllWithCountsCacheKey);
            return Ok(result);
        }
        finally
        {
            ClassifyLock.Release();
        }
    }
}
