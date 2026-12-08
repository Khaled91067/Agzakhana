using Agzakhana.Application.DTOs.Orders;

namespace Agzakhana.Application.Interfaces;

public interface IOrderOptimizerService
{
    Task<OptimizeOrderResponseDto> OptimizeAsync(
        OptimizeOrderRequestDto request,
        CancellationToken ct = default);

    Task<List<SamplePrescriptionDto>> GetSamplePrescriptionsAsync(CancellationToken ct = default);
}
