using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class SeifPharmacyScraper : IPharmacyScraper
{
    private const string BaseUrl = "https://seif-online.com";

    private readonly HttpClient _httpClient;
    private readonly ILogger<SeifPharmacyScraper> _logger;

    public SeifPharmacyScraper(HttpClient httpClient, ILogger<SeifPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "seif";

    public Task<ScrapedStockResult> CheckAvailabilityAsync(
        DrugSearchContext context,
        CancellationToken ct = default)
    {
        var searchAttempts = ScraperHttpHelper.BuildLocalizedSearchAttempts(context);
        return ScraperHttpHelper.ExecuteSearchAsync(
            _httpClient,
            _logger,
            ScraperKey,
            context,
            searchAttempts,
            attempt => new HttpRequestMessage(
                HttpMethod.Get,
                $"{BaseUrl}/{attempt.Locale}/products?search={Uri.EscapeDataString(attempt.Query)}"),
            (attempt, html) => ParseJsonLdProducts(html, isArabic: attempt.Locale == "ar"),
            ct);
    }

    private static List<ScrapedProductCandidate> ParseJsonLdProducts(string html, bool isArabic)
    {
        var candidates = new List<ScrapedProductCandidate>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return candidates;
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var scriptNodes = doc.DocumentNode.SelectNodes("//script[@type='application/ld+json']");
        if (scriptNodes is null)
        {
            return candidates;
        }

        foreach (var scriptNode in scriptNodes)
        {
            var json = scriptNode.InnerText?.Trim();
            if (string.IsNullOrWhiteSpace(json) || !json.Contains("ItemList", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                using var jsonDoc = JsonDocument.Parse(json);
                ExtractItemListProducts(jsonDoc.RootElement, isArabic, candidates);
            }
            catch (JsonException)
            {
                // Ignore malformed JSON-LD blocks
            }
        }

        return candidates;
    }

    private static void ExtractItemListProducts(
        JsonElement element,
        bool isArabic,
        List<ScrapedProductCandidate> candidates)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                ExtractItemListProducts(item, isArabic, candidates);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("@graph", out var graph) && graph.ValueKind == JsonValueKind.Array)
        {
            ExtractItemListProducts(graph, isArabic, candidates);
        }

        if (element.TryGetProperty("@type", out var typeEl) &&
            typeEl.ValueKind == JsonValueKind.String &&
            string.Equals(typeEl.GetString(), "ItemList", StringComparison.OrdinalIgnoreCase) &&
            element.TryGetProperty("itemListElement", out var listElements) &&
            listElements.ValueKind == JsonValueKind.Array)
        {
            foreach (var listItem in listElements.EnumerateArray())
            {
                if (!listItem.TryGetProperty("item", out var productEl) ||
                    productEl.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = ScraperHttpHelper.GetOptionalString(productEl, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var productUrl = ScraperHttpHelper.GetOptionalString(productEl, "url")
                    ?? ScraperHttpHelper.GetOptionalString(listItem, "url");
                decimal? price = null;
                var isAvailable = false;

                if (productEl.TryGetProperty("offers", out var offersEl) &&
                    offersEl.ValueKind == JsonValueKind.Object)
                {
                    price = ScraperHttpHelper.GetPositiveDecimal(offersEl, "price");
                    var availability = ScraperHttpHelper.GetOptionalString(offersEl, "availability") ?? string.Empty;
                    isAvailable = availability.Contains("InStock", StringComparison.OrdinalIgnoreCase)
                        && !availability.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase);

                    productUrl ??= ScraperHttpHelper.GetOptionalString(offersEl, "url");
                }

                var imageUrl = ExtractJsonLdImage(productEl);

                candidates.Add(new ScrapedProductCandidate(
                    TitleEn: isArabic ? string.Empty : name,
                    TitleAr: isArabic ? name : null,
                    PriceEgp: price,
                    IsAvailable: isAvailable,
                    ProductUrl: productUrl,
                    ImageUrl: imageUrl));
            }
        }
    }

    private static string? ExtractJsonLdImage(JsonElement productEl)
    {
        if (!productEl.TryGetProperty("image", out var imageEl))
        {
            return null;
        }

        if (imageEl.ValueKind == JsonValueKind.String)
        {
            return ProductMatchValidator.NormalizeImageUrl(imageEl.GetString(), BaseUrl);
        }

        if (imageEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in imageEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var normalized = ProductMatchValidator.NormalizeImageUrl(item.GetString(), BaseUrl);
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
