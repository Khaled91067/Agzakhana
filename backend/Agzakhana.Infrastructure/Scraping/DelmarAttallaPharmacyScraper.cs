using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Agzakhana.Application.DTOs.Availability;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

public partial class DelmarAttallaPharmacyScraper : IPharmacyScraper
{
    private const string BaseUrl = "https://www.delmar-attalla.com";
    private const string SearchBaseUrl = "https://www.delmar-attalla.com/en-US/list";

    [GeneratedRegex(@"self\.__next_f\.push\(\[1,""((?:[^""\\]|\\.)*)""\]\)", RegexOptions.CultureInvariant)]
    private static partial Regex NextFlightPushRegex();

    private readonly HttpClient _httpClient;
    private readonly ILogger<DelmarAttallaPharmacyScraper> _logger;

    public DelmarAttallaPharmacyScraper(HttpClient httpClient, ILogger<DelmarAttallaPharmacyScraper> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public string ScraperKey => "delmar";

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
            query => ScraperHttpHelper.CreateHtmlGetRequest(
                $"{SearchBaseUrl}?search={Uri.EscapeDataString(query)}"),
            (_, html) => ParseProducts(html),
            ct);
    }

    public static List<ScrapedProductCandidate> ParseProducts(string html)
    {
        var results = new List<ScrapedProductCandidate>();
        if (string.IsNullOrWhiteSpace(html))
        {
            return results;
        }

        // Concatenate all unescaped Next.js RSC flight chunks in order so payloads split across chunks parse cleanly
        var combined = new StringBuilder();
        foreach (Match match in NextFlightPushRegex().Matches(html))
        {
            var rawLiteral = match.Groups[1].Value;
            try
            {
                var unescaped = JsonSerializer.Deserialize<string>($"\"{rawLiteral}\"");
                if (!string.IsNullOrEmpty(unescaped))
                {
                    combined.Append(unescaped);
                }
            }
            catch (JsonException)
            {
                // Skip malformed chunk
            }
        }

        var rscPayload = combined.ToString();
        if (string.IsNullOrWhiteSpace(rscPayload))
        {
            return results;
        }

        var productsJson = ExtractProductsObjectJson(rscPayload);
        if (string.IsNullOrWhiteSpace(productsJson))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(productsJson);
            if (!doc.RootElement.TryGetProperty("items", out var itemsEl) ||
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

                var price = ExtractPriceEgp(item);
                var isInStock = ExtractIsInStock(item);
                var slug = ScraperHttpHelper.GetOptionalString(item, "slug")?.TrimStart('/');
                var productUrl = string.IsNullOrWhiteSpace(slug)
                    ? BaseUrl
                    : $"{BaseUrl}/en-US/product/{slug}";

                var imageUrl = ExtractImageUrl(item);

                var hasArabic = name.Any(c => c >= '\u0600' && c <= '\u06FF');
                var hasLatin = name.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));

                results.Add(new ScrapedProductCandidate(
                    TitleEn: hasLatin || !hasArabic ? name : string.Empty,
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

    private static string? ExtractProductsObjectJson(string rscPayload)
    {
        const string marker = "\"products\":{";
        var searchFrom = 0;

        while (searchFrom < rscPayload.Length)
        {
            var idx = rscPayload.IndexOf(marker, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                return null;
            }

            var objStart = idx + marker.Length - 1; // points to '{'
            var extracted = ExtractBalancedJsonObject(rscPayload, objStart);
            if (!string.IsNullOrEmpty(extracted) &&
                extracted.Contains("\"items\":[", StringComparison.Ordinal))
            {
                return extracted;
            }

            searchFrom = idx + marker.Length;
        }

        return null;
    }

    private static string? ExtractBalancedJsonObject(string source, int startIndex)
    {
        if (startIndex < 0 || startIndex >= source.Length || source[startIndex] != '{')
        {
            return null;
        }

        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var i = startIndex; i < source.Length; i++)
        {
            var c = source[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[startIndex..(i + 1)];
                }
            }
        }

        return null;
    }

    private static decimal? ExtractPriceEgp(JsonElement item)
    {
        if (!item.TryGetProperty("price", out var priceEl) || priceEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var actual = ExtractMoneyAmount(priceEl, "actual");
        if (actual.HasValue)
        {
            return actual.Value;
        }

        return ExtractMoneyAmount(priceEl, "list");
    }

    private static decimal? ExtractMoneyAmount(JsonElement priceEl, string propName)
    {
        if (!priceEl.TryGetProperty(propName, out var moneyEl) || moneyEl.ValueKind != JsonValueKind.Object ||
            !moneyEl.TryGetProperty("amount", out var amountEl))
        {
            return null;
        }

        if (amountEl.ValueKind == JsonValueKind.Number && amountEl.TryGetDecimal(out var dec) && dec > 0)
        {
            return Math.Round(dec, 2, MidpointRounding.AwayFromZero);
        }

        if (amountEl.ValueKind == JsonValueKind.String &&
            decimal.TryParse(amountEl.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            return Math.Round(parsed, 2, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private static bool ExtractIsInStock(JsonElement item)
    {
        if (!item.TryGetProperty("availabilityData", out var availEl) || availEl.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var isInStock = availEl.TryGetProperty("isInStock", out var inStockEl) &&
                        inStockEl.ValueKind == JsonValueKind.True;
        var isAvailable = availEl.TryGetProperty("isAvailable", out var availableEl) &&
                          availableEl.ValueKind == JsonValueKind.True;

        return isInStock && isAvailable;
    }

    private static string? ExtractImageUrl(JsonElement item)
    {
        var imgSrc = ScraperHttpHelper.GetOptionalString(item, "imgSrc");
        if (!string.IsNullOrWhiteSpace(imgSrc))
        {
            return ProductMatchValidator.NormalizeImageUrl(imgSrc, BaseUrl);
        }

        if (item.TryGetProperty("images", out var imagesEl) &&
            imagesEl.ValueKind == JsonValueKind.Array &&
            imagesEl.GetArrayLength() > 0 &&
            imagesEl[0].ValueKind == JsonValueKind.Object)
        {
            var url = ScraperHttpHelper.GetOptionalString(imagesEl[0], "url");
            return ProductMatchValidator.NormalizeImageUrl(url, BaseUrl);
        }

        return null;
    }
}
