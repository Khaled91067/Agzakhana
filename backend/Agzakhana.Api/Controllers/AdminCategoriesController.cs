using Agzakhana.Api.Concurrency;
using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/admin/categories")]
public class AdminCategoriesController : ControllerBase
{
    private readonly IDrugCategoryClassifierService _classifierService;
    private readonly ICategoryRepository _categoryRepository;

    public AdminCategoriesController(
        IDrugCategoryClassifierService classifierService,
        ICategoryRepository categoryRepository)
    {
        _classifierService = classifierService;
        _categoryRepository = categoryRepository;
    }

    [HttpPost("classify")]
    [ProducesResponseType(typeof(CategoryClassificationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Classify(
        [FromQuery] bool forceReclassify = false,
        [FromQuery] int? maxBatches = null,
        CancellationToken ct = default) =>
        AdminJobGate.TryRunAsync(
            "categories-classify",
            "A category classification job is already in progress.",
            async () =>
            {
                var result = await _classifierService.ClassifyUnclassifiedDrugsAsync(forceReclassify, maxBatches, ct);
                _categoryRepository.InvalidateCache();
                return Ok(result);
            },
            ct);
}
