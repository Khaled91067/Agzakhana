using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Controllers;

[ApiController]
[Route("api/ai")]
public class PrescriptionAiController : ControllerBase
{
    private const long MaxImageBytes = 10 * 1024 * 1024; // 10 MB

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    private readonly IPrescriptionAiService _prescriptionAiService;

    public PrescriptionAiController(IPrescriptionAiService prescriptionAiService)
    {
        _prescriptionAiService = prescriptionAiService;
    }

    [HttpPost("scan-prescription")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxImageBytes)]
    [ProducesResponseType(typeof(PrescriptionScanResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<PrescriptionScanResponseDto>> ScanPrescription(
        IFormFile? file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { message = "Please upload a non-empty prescription image file." });
        }

        if (file.Length > MaxImageBytes)
        {
            return BadRequest(new { message = "Image file exceeds the maximum allowed size of 10 MB." });
        }

        if (string.IsNullOrWhiteSpace(file.ContentType) || !AllowedMimeTypes.Contains(file.ContentType))
        {
            return BadRequest(new { message = "Unsupported image type. Allowed formats: JPEG, PNG, WebP." });
        }

        await using var stream = file.OpenReadStream();
        var result = await _prescriptionAiService.ScanPrescriptionImageAsync(stream, file.ContentType, ct);
        return Ok(result);
    }

    [HttpPost("check-interactions")]
    [ProducesResponseType(typeof(InteractionCheckResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<InteractionCheckResponseDto>> CheckInteractions(
        [FromBody] InteractionCheckRequestDto? request,
        CancellationToken ct = default)
    {
        if (request?.DrugIds is null || request.DrugIds.Count < 2 || request.DrugIds.Count > 15)
        {
            return BadRequest(new { message = "DrugIds must contain between 2 and 15 medication IDs." });
        }

        if (request.DrugIds.Any(id => id <= 0))
        {
            return BadRequest(new { message = "All medication IDs must be positive integers." });
        }

        var result = await _prescriptionAiService.CheckInteractionsAsync(request.DrugIds, ct);
        return Ok(result);
    }
}
