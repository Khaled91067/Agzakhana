namespace Agzakhana.Application.DTOs.Availability;

public record PharmacyAvailabilityItemDto(
    int PharmacyId,
    string PharmacyName,
    decimal DeliveryFeeEgp,
    bool IsAvailable,
    decimal? LivePriceEgp,
    string? ProductUrl,
    DateTime LastCheckedAt,
    bool FromCache,
    string StatusNote,
    string? ErrorDetails = null,
    string? MatchedProductName = null);
