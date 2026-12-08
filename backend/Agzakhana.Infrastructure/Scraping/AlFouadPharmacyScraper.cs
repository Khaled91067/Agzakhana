using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class AlFouadPharmacyScraper : IPharmacyScraper
{
    private const string BaseUrl = "https://alfouadpharmacies.com";

    private readonly HttpClient _httpClient;
    private readonly ILogger<AlFouadPharmacyScraper> _logger;

    public AlFouadPharmacyScraper(HttpClient httpClient, ILogger<AlFouadPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "alfouad";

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
                $"{BaseUrl}/en/search/suggest.json?q={Uri.EscapeDataString(query)}&resources[type]=product&resources[limit]=10"),
            (_, json) => ParseProducts(json),
            ct);
    }

    private static List<ScrapedProductCandidate> ParseProducts(string json)
    {
        var results = new List<ScrapedProductCandidate>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return results;
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("resources", out var resources) ||
            !resources.TryGetProperty("results", out var res) ||
            !res.TryGetProperty("products", out var products) ||
            products.ValueKind != JsonValueKind.Array)
        {
            return results;
        }

        foreach (var item in products.EnumerateArray())
        {
            var title = ScraperHttpHelper.GetOptionalString(item, "title") ?? string.Empty;

            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var available = item.TryGetProperty("available", out var availEl) &&
                availEl.ValueKind == JsonValueKind.True;

            var price = ScraperHttpHelper.GetPositiveDecimal(item, "price");

            string? productUrl = null;
            if (item.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
            {
                var rawUrl = urlEl.GetString();
                if (!string.IsNullOrWhiteSpace(rawUrl))
                {
                    var cleanPath = rawUrl.Split('?')[0];
                    productUrl = Uri.TryCreate(cleanPath, UriKind.Absolute, out var abs)
                        ? abs.ToString()
                        : $"{BaseUrl}{(cleanPath.StartsWith('/') ? cleanPath : "/" + cleanPath)}";
                }
            }

            string? imageUrl = null;
            if (item.TryGetProperty("image", out var imageEl) && imageEl.ValueKind == JsonValueKind.String)
            {
                imageUrl = ProductMatchValidator.NormalizeImageUrl(imageEl.GetString(), BaseUrl);
            }
            if (imageUrl is null &&
                item.TryGetProperty("featured_image", out var featEl) &&
                featEl.ValueKind == JsonValueKind.Object &&
                featEl.TryGetProperty("url", out var featUrlEl) &&
                featUrlEl.ValueKind == JsonValueKind.String)
            {
                imageUrl = ProductMatchValidator.NormalizeImageUrl(featUrlEl.GetString(), BaseUrl);
            }

            results.Add(new ScrapedProductCandidate(title, null, price, available, productUrl, imageUrl));
        }

        return results;
    }
}
