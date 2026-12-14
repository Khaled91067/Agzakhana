using Agzakhana.Application.DTOs.Availability;

namespace Agzakhana.Application.Interfaces;

public interface IAvailabilityService
{
    Task<DrugAvailabilityResponseDto?> GetDrugAvailabilityAsync(
        int drugId,
        bool forceRefresh = false,
        double? lat = null,
        double? lng = null,
        bool pickupOnly = false,
        CancellationToken ct = default);
}
