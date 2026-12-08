using System.Globalization;
using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class VezeetaPharmacyScraper : IPharmacyScraper
{
    private const string SearchEndpoint = "https://v-gateway.vezeetaservices.com/inventory/api/V2/ProductShapes";
    private const string ProductBaseUrlEn = "https://www.vezeeta.com/en-eg/pharmacy/";
    private const string ProductBaseUrlAr = "https://www.vezeeta.com/ar-eg/pharmacy/";

    private readonly HttpClient _httpClient;
    private readonly ILogger<VezeetaPharmacyScraper> _logger;

    public VezeetaPharmacyScraper(HttpClient httpClient, ILogger<VezeetaPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "vezeeta";

    public Task<ScrapedStockResult> CheckAvailabilityAsync(
        DrugSearchContext context,
        CancellationToken ct = default)
    {
        var queries = ScraperHttpHelper.BuildSearchQueries(context);
        return ScraperHttpHelper.ExecuteSearchAsync(
            _httpClient,
            _logger,
            ScraperKey,
            context,
            queries,
            query => ScraperHttpHelper.CreateJsonGetRequest(
                $"{SearchEndpoint}?query={Uri.EscapeDataString(query)}&from=1&size=10"),
            (_, json) => ParseProducts(json),
            ct);
    }

    public static List<ScrapedProductCandidate> ParseProducts(string json)
    {
        var results = new List<ScrapedProductCandidate>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("productShapes", out var shapes) ||
                shapes.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var item in shapes.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var titleEn = ScraperHttpHelper.GetOptionalString(item, "productNameEn") ?? string.Empty;
                var titleAr = ScraperHttpHelper.GetOptionalString(item, "productNameAr");

                if (string.IsNullOrWhiteSpace(titleEn) && string.IsNullOrWhiteSpace(titleAr))
                {
                    continue;
                }

                var price = ScraperHttpHelper.GetPositiveDecimal(item, "priceAfterDiscount")
                            ?? ScraperHttpHelper.GetPositiveDecimal(item, "newPrice");

                var stockQty = GetInt(item, "stockQuantity");
                var maxAvailQty = GetInt(item, "maxAvailableQuantity");
                var availableInPharmaciesCount = 0;

                if (item.TryGetProperty("productAvaialabilities", out var availObj) &&
                    availObj.ValueKind == JsonValueKind.Object)
                {
                    availableInPharmaciesCount = GetInt(availObj, "avialableInPharmaciesCount");
                }

                var isAvailable = stockQty > 0 || maxAvailQty > 0 || availableInPharmaciesCount > 0;

                var slugEn = ScraperHttpHelper.GetOptionalString(item, "productUrlEn");
                var slugAr = ScraperHttpHelper.GetOptionalString(item, "productUrlAr");
                var productUrl = BuildProductUrl(slugEn, slugAr);

                var imageUrl = ProductMatchValidator.NormalizeImageUrl(
                    ScraperHttpHelper.GetOptionalString(item, "mainImageUrl"),
                    "https://www.vezeeta.com");

                results.Add(new ScrapedProductCandidate(titleEn, titleAr, price, isAvailable, productUrl, imageUrl));
            }
        }
        catch (JsonException)
        {
            // Gracefully return empty list on malformed JSON
        }

        return results;
    }

    public static string BuildProductUrl(string? productUrlEn, string? productUrlAr)
    {
        var trimmedEn = productUrlEn?.Trim().Trim('/');
        var trimmedAr = productUrlAr?.Trim().Trim('/');

        if (!string.IsNullOrWhiteSpace(trimmedEn) && !ContainsArabic(trimmedEn))
        {
            return $"{ProductBaseUrlEn}{Uri.EscapeDataString(trimmedEn)}";
        }

        if (!string.IsNullOrWhiteSpace(trimmedAr))
        {
            return $"{ProductBaseUrlAr}{Uri.EscapeDataString(trimmedAr)}";
        }

        if (!string.IsNullOrWhiteSpace(trimmedEn))
        {
            return $"{ProductBaseUrlAr}{Uri.EscapeDataString(trimmedEn)}";
        }

        return "https://www.vezeeta.com/en-eg/pharmacy";
    }

    private static bool ContainsArabic(string text) =>
        text.Any(c => c >= '\u0600' && c <= '\u06FF');

    private static int GetInt(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
        {
            return 0;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return 0;
    }
}
