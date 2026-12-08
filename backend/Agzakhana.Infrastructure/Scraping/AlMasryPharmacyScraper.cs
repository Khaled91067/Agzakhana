using System.Globalization;
using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class AlMasryPharmacyScraper : IPharmacyScraper
{
    private const string BaseUrl = "https://almasrypharmacy.com";
    private const string GraphQlEndpoint = "https://almasrypharmacy.com/graphql";

    private readonly HttpClient _httpClient;
    private readonly ILogger<AlMasryPharmacyScraper> _logger;

    public AlMasryPharmacyScraper(HttpClient httpClient, ILogger<AlMasryPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "almasry";

    public Task<ScrapedStockResult> CheckAvailabilityAsync(
        DrugSearchContext context,
        CancellationToken ct = default)
    {
        var queries = ScraperHttpHelper.BuildArabicFirstSearchQueries(context);
        return ScraperHttpHelper.ExecuteSearchAsync(
            _httpClient,
            _logger,
            ScraperKey,
            context,
            queries,
            query =>
            {
                var escapedSearch = query.Replace("\\", "\\\\").Replace("\"", "\\\"");
                var gqlQuery =
                    $"{{products(search:\"{escapedSearch}\",pageSize:10){{items{{name sku stock_status url_key image{{url}} price_range{{minimum_price{{final_price{{value currency}}}}}}}}}}}}";
                return ScraperHttpHelper.CreateJsonGetRequest(
                    $"{GraphQlEndpoint}?query={Uri.EscapeDataString(gqlQuery)}");
            },
            (_, json) => ParseProducts(json),
            ct,
            preferArabicMatchedName: true,
            logQueryContext: context.CommercialNameAr);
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
            if (!doc.RootElement.TryGetProperty("data", out var dataEl) ||
                dataEl.ValueKind != JsonValueKind.Object ||
                !dataEl.TryGetProperty("products", out var productsEl) ||
                productsEl.ValueKind != JsonValueKind.Object ||
                !productsEl.TryGetProperty("items", out var itemsEl) ||
                itemsEl.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var item in itemsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = ScraperHttpHelper.GetOptionalString(item, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var stockStatus = ScraperHttpHelper.GetOptionalString(item, "stock_status");
                var isInStock = string.Equals(stockStatus, "IN_STOCK", StringComparison.OrdinalIgnoreCase);

                var urlKey = ScraperHttpHelper.GetOptionalString(item, "url_key");
                var productUrl = string.IsNullOrWhiteSpace(urlKey)
                    ? BaseUrl
                    : $"{BaseUrl}/{urlKey.TrimStart('/')}.html";

                var price = ExtractPriceEgp(item);
                var imageUrl = ExtractImageUrl(item);

                var hasArabic = name.Any(c => c >= '\u0600' && c <= '\u06FF');
                var hasLatin = name.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));

                results.Add(new ScrapedProductCandidate(
                    TitleEn: hasLatin && !hasArabic ? name : string.Empty,
                    TitleAr: hasArabic ? name : null,
                    PriceEgp: price,
                    IsAvailable: isInStock && price.HasValue && price.Value > 0,
                    ProductUrl: productUrl,
                    ImageUrl: imageUrl));
            }
        }
        catch (JsonException)
        {
            // Return whatever was parsed
        }

        return results;
    }

    private static decimal? ExtractPriceEgp(JsonElement item)
    {
        if (!item.TryGetProperty("price_range", out var rangeEl) || rangeEl.ValueKind != JsonValueKind.Object ||
            !rangeEl.TryGetProperty("minimum_price", out var minEl) || minEl.ValueKind != JsonValueKind.Object ||
            !minEl.TryGetProperty("final_price", out var finalEl) || finalEl.ValueKind != JsonValueKind.Object ||
            !finalEl.TryGetProperty("value", out var valueEl))
        {
            return null;
        }

        if (valueEl.ValueKind == JsonValueKind.Number && valueEl.TryGetDecimal(out var dec) && dec > 0)
        {
            return Math.Round(dec, 2, MidpointRounding.AwayFromZero);
        }

        if (valueEl.ValueKind == JsonValueKind.String &&
            decimal.TryParse(valueEl.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            return Math.Round(parsed, 2, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private static string? ExtractImageUrl(JsonElement item)
    {
        if (!item.TryGetProperty("image", out var imageEl) || imageEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var url = ScraperHttpHelper.GetOptionalString(imageEl, "url");
        return ProductMatchValidator.NormalizeImageUrl(url, BaseUrl);
    }
}
