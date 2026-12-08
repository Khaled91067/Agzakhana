using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class ChefaaScraper : IPharmacyScraper
{
    private const string SearchEndpoint = "https://meilisearch.chefaa.com/indexes/products_eg/search";
    private const string PublicSearchKey = "d63cccef2eeacd2734bef1c445980b5720de94f5f161bf9d8322a377a0b03536";
    private const string ProductBaseUrl = "https://chefaa.com/eg-en/nowProduct/";

    private readonly HttpClient _httpClient;
    private readonly ILogger<ChefaaScraper> _logger;

    public ChefaaScraper(HttpClient httpClient, ILogger<ChefaaScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "chefaa";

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
            query =>
            {
                var payload = JsonSerializer.Serialize(new { q = query, limit = 10 });
                var request = new HttpRequestMessage(HttpMethod.Post, SearchEndpoint)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", PublicSearchKey);
                request.Headers.Accept.ParseAdd("application/json");
                return request;
            },
            (_, json) => ParseHits(json),
            ct);
    }

    private static List<ScrapedProductCandidate> ParseHits(string json)
    {
        var results = new List<ScrapedProductCandidate>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return results;
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
        {
            return results;
        }

        foreach (var hit in hits.EnumerateArray())
        {
            var titleEn = ScraperHttpHelper.GetOptionalString(hit, "title_en") ?? string.Empty;
            var titleAr = ScraperHttpHelper.GetOptionalString(hit, "title_ar");

            if (string.IsNullOrWhiteSpace(titleEn) && string.IsNullOrWhiteSpace(titleAr))
            {
                continue;
            }

            var price = ScraperHttpHelper.GetPositiveDecimal(hit, "final_price")
                ?? ScraperHttpHelper.GetPositiveDecimal(hit, "price");

            var inStock = hit.TryGetProperty("in_stock", out var inStockEl) &&
                inStockEl.ValueKind == JsonValueKind.True;
            var outOfStock = hit.TryGetProperty("out_of_stock", out var outEl) &&
                outEl.ValueKind == JsonValueKind.True;
            var isAvailable = inStock && !outOfStock;

            var slug = ScraperHttpHelper.GetOptionalString(hit, "slug");
            var productUrl = !string.IsNullOrWhiteSpace(slug)
                ? $"{ProductBaseUrl}{slug}"
                : ScraperHttpHelper.GetOptionalString(hit, "full_url") ?? ScraperHttpHelper.GetOptionalString(hit, "url");

            var imageUrl = ExtractHitImage(hit);

            results.Add(new ScrapedProductCandidate(titleEn, titleAr, price, isAvailable, productUrl, imageUrl));
        }

        return results;
    }

    private static string? ExtractHitImage(JsonElement hit)
    {
        var primary = ProductMatchValidator.NormalizeImageUrl(ScraperHttpHelper.GetOptionalString(hit, "image"), "https://chefaa.com");
        if (primary is not null)
        {
            return primary;
        }

        var thumbnail = ProductMatchValidator.NormalizeImageUrl(ScraperHttpHelper.GetOptionalString(hit, "thumbnail"), "https://chefaa.com");
        if (thumbnail is not null)
        {
            return thumbnail;
        }

        if (hit.TryGetProperty("images", out var imagesEl) && imagesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imagesEl.EnumerateArray())
            {
                if (img.ValueKind == JsonValueKind.String)
                {
                    var normalized = ProductMatchValidator.NormalizeImageUrl(img.GetString(), "https://chefaa.com");
                    if (normalized is not null)
                    {
                        return normalized;
                    }
                }
            }
        }

        return null;
    }
}
