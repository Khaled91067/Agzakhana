using Agzakhana.Application.DTOs.Categories;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/categories")]
public class CategoriesController : ControllerBase
{
    private readonly ICategoryRepository _categoryRepository;
    private readonly IDrugImageHydrationService _imageHydrationService;

    public CategoriesController(
        ICategoryRepository categoryRepository,
        IDrugImageHydrationService imageHydrationService)
    {
        _categoryRepository = categoryRepository;
        _imageHydrationService = imageHydrationService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<CategoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CategoryDto>>> GetAll(CancellationToken ct = default)
    {
        var categories = await _categoryRepository.GetAllWithCountsAsync(ct);
        return Ok(categories);
    }

    [HttpGet("{slug}/drugs")]
    [ProducesResponseType(typeof(CategoryDrugsResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CategoryDrugsResponseDto>> GetDrugsByCategory(
        string slug,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken ct = default)
    {
        var result = await _categoryRepository.GetDrugsBySlugAsync(slug, page, pageSize, ct);
        if (result is null)
        {
            return NotFound();
        }

        // Hydrate images only for the visible page's primary variant(s) (best-effort)
        if (result.Drugs.Items.Count > 0)
        {
            var cards = result.Drugs.Items.ToList();
            try
            {
                await _imageHydrationService.HydrateGroupedCardsAsync(cards, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Image hydration is best-effort and must never fail category browsing
            }
            result = result with
            {
                Drugs = result.Drugs with { Items = cards }
            };
        }

        return Ok(result);
    }
}
