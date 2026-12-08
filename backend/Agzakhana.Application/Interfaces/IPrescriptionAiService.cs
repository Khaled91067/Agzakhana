using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Application.Interfaces;

public interface IPrescriptionAiService
{
    Task<PrescriptionScanResponseDto> ScanPrescriptionImageAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken ct = default);

    Task<InteractionCheckResponseDto> CheckInteractionsAsync(
        IReadOnlyList<int> drugIds,
        CancellationToken ct = default);
}
