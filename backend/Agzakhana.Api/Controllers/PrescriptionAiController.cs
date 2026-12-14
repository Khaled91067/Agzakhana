using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Validation;
using Agzakhana.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/ai")]
public class PrescriptionAiController : ControllerBase
{
    internal const long MaxImageBytes = 4 * 1024 * 1024; // 4 MB

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    private readonly IPrescriptionScanner _prescriptionScanner;
    private readonly IDrugInteractionChecker _interactionChecker;
    private readonly ISymptomTriageService _symptomTriageService;

    public PrescriptionAiController(
        IPrescriptionScanner prescriptionScanner,
        IDrugInteractionChecker interactionChecker,
        ISymptomTriageService symptomTriageService)
    {
        _prescriptionScanner = prescriptionScanner;
        _interactionChecker = interactionChecker;
        _symptomTriageService = symptomTriageService;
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
            return BadRequest(new { message = "Image file exceeds the maximum allowed size of 4 MB." });
        }

        if (string.IsNullOrWhiteSpace(file.ContentType) || !AllowedMimeTypes.Contains(file.ContentType))
        {
            return BadRequest(new { message = "Unsupported image type. Allowed formats: JPEG, PNG, WebP." });
        }

        await using var rawStream = file.OpenReadStream();
        using var buffered = new MemoryStream((int)Math.Min(file.Length, MaxImageBytes));
        await rawStream.CopyToAsync(buffered, ct);
        if (!buffered.TryGetBuffer(out var segment) || !ImageSignatureValidator.HasValidSignature(segment.AsSpan(), file.ContentType))
        {
            return BadRequest(new { message = "File contents do not match a valid JPEG, PNG, or WebP image." });
        }

        buffered.Position = 0;
        var result = await _prescriptionScanner.ScanPrescriptionImageAsync(buffered, file.ContentType, ct);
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

        var result = await _interactionChecker.CheckInteractionsAsync(request.DrugIds, ct);
        return Ok(result);
    }

    [HttpPost("suggest-specialty")]
    [ProducesResponseType(typeof(SymptomTriageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<SymptomTriageResponseDto>> SuggestSpecialty(
        [FromBody] SymptomTriageRequestDto? request,
        CancellationToken ct = default)
    {
        var validation = SymptomTriageValidator.Validate(request);
        if (!validation.IsValid)
        {
            return Problem(
                detail: validation.ErrorMessage,
                statusCode: StatusCodes.Status400BadRequest,
                title: "Validation Error");
        }

        var result = await _symptomTriageService.SuggestSpecialtyAsync(validation.NormalizedRequest!, ct);
        return Ok(result);
    }
}
