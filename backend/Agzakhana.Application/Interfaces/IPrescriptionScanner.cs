using Agzakhana.Application.DTOs.AI;

namespace Agzakhana.Application.Interfaces;

public interface IPrescriptionScanner
{
    Task<PrescriptionScanResponseDto> ScanPrescriptionImageAsync(
        Stream imageStream,
        string mimeType,
        CancellationToken ct = default);
}
