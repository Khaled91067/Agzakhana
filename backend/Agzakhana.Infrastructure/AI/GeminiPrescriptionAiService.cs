using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.Interfaces;

namespace Agzakhana.Infrastructure.AI;

public sealed class GeminiPrescriptionAiService : IPrescriptionAiService
{
    private readonly PrescriptionVisionScanner _visionScanner;
    private readonly DrugInteractionCheckerHandler _interactionChecker;

    internal GeminiPrescriptionAiService(
        PrescriptionVisionScanner visionScanner,
        DrugInteractionCheckerHandler interactionChecker)
    {
        _visionScanner = visionScanner;
        _interactionChecker = interactionChecker;
    }

    public Task<PrescriptionScanResponseDto> ScanPrescriptionImageAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken ct = default)
        => _visionScanner.ScanAsync(imageStream, mimeType, ct);

    public Task<InteractionCheckResponseDto> CheckInteractionsAsync(
        IReadOnlyList<int> drugIds,
        CancellationToken ct = default)
        => _interactionChecker.CheckAsync(drugIds, ct);
}
