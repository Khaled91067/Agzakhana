using System.Globalization;
using System.Net;
using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public class TayPharmacyScraper : IPharmacyScraper
{
    private const string BaseUrl = "https://taypharmacies.com";
    private const string SearchEndpoint = "https://taypharmacies.com/wp-json/wc/store/v1/products";

    private readonly HttpClient _httpClient;
    private readonly ILogger<TayPharmacyScraper> _logger;

    public TayPharmacyScraper(HttpClient httpClient, ILogger<TayPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "tay";

    public Task<ScrapedStockResult> CheckAvailabilityAsync(
        DrugSearchContext context,
        CancellationToken ct = default)
    {
        var queries = ScraperHttpHelper.BuildSearchQueries(context, includeArabic: false, minLength: 2);
        return ScraperHttpHelper.ExecuteSearchAsync(
            _httpClient,
            _logger,
            ScraperKey,
            context,
            queries,
            query => ScraperHttpHelper.CreateJsonGetRequest(
                $"{SearchEndpoint}?search={Uri.EscapeDataString(query)}&per_page=10"),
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
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var rawName = ScraperHttpHelper.GetOptionalString(item, "name");
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    continue;
                }

                var name = WebUtility.HtmlDecode(rawName).Trim();
                var permalink = ScraperHttpHelper.GetOptionalString(item, "permalink");
                var isInStock = item.TryGetProperty("is_in_stock", out var stockEl) &&
                                stockEl.ValueKind == JsonValueKind.True;

                var price = ExtractPriceEgp(item);
                var imageUrl = ExtractFirstImageUrl(item);

                var hasArabic = name.Any(c => c >= '\u0600' && c <= '\u06FF');
                var hasLatin = name.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));

                results.Add(new ScrapedProductCandidate(
                    TitleEn: hasLatin || !hasArabic ? name : string.Empty,
                    TitleAr: hasArabic ? name : null,
                    PriceEgp: price,
                    IsAvailable: isInStock && price.HasValue && price.Value > 0,
                    ProductUrl: string.IsNullOrWhiteSpace(permalink) ? BaseUrl : permalink,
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
        if (!item.TryGetProperty("prices", out var pricesEl) || pricesEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var rawPriceStr = ScraperHttpHelper.GetOptionalString(pricesEl, "price");
        if (string.IsNullOrWhiteSpace(rawPriceStr) ||
            !decimal.TryParse(rawPriceStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var minorUnits) ||
            minorUnits <= 0)
        {
            return null;
        }

        var minorUnitExponent = 2;
        if (pricesEl.TryGetProperty("currency_minor_unit", out var expEl) &&
            expEl.ValueKind == JsonValueKind.Number &&
            expEl.TryGetInt32(out var parsedExp) &&
            parsedExp >= 0 && parsedExp <= 6)
        {
            minorUnitExponent = parsedExp;
        }

        var divisor = (decimal)Math.Pow(10, minorUnitExponent);
        return Math.Round(minorUnits / divisor, 2, MidpointRounding.AwayFromZero);
    }

    private static string? ExtractFirstImageUrl(JsonElement item)
    {
        if (!item.TryGetProperty("images", out var imagesEl) ||
            imagesEl.ValueKind != JsonValueKind.Array ||
            imagesEl.GetArrayLength() == 0)
        {
            return null;
        }

        var first = imagesEl[0];
        if (first.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var src = ScraperHttpHelper.GetOptionalString(first, "src");
        return ProductMatchValidator.NormalizeImageUrl(src, BaseUrl);
    }
}
