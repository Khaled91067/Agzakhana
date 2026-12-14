namespace Agzakhana.Application.DTOs.Availability;

public record PharmacyAvailabilityItemDto(
    int PharmacyId,
    string PharmacyName,
    string ScraperKey,
    bool IsOnlineOnly,
    bool IsAvailable,
    decimal? LivePriceEgp,
    string? ProductUrl,
    DateTime LastCheckedAt,
    bool FromCache,
    string StatusNote,
    string? ErrorDetails = null,
    string? MatchedProductName = null,
    double? NearestDistanceKm = null);
