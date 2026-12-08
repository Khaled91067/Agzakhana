namespace Agzakhana.Application.DTOs.Availability;

public record ScrapedStockResult(
    string ScraperKey,
    bool IsAvailable,
    decimal? LivePriceEgp,
    string? ProductUrl,
    bool IsSuccess,
    string? ErrorMessage = null,
    string? ImageUrl = null,
    string? MatchedProductName = null);
