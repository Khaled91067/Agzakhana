using Agzakhana.Application.DTOs.Availability;

namespace Agzakhana.Application.Interfaces;

public interface IAvailabilityService
{
    Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
        int drugId,
        bool forceRefresh = false,
        CancellationToken ct = default);
}
