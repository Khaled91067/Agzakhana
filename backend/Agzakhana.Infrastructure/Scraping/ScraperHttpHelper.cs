using System.Globalization;
using System.Net;
using System.Text.Json;
using Agzakhana.Application.DTOs.Availability;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Scraping;

internal static class ScraperHttpHelper
{
    public static ScrapedStockResult NotFound(string scraperKey) => new(
        scraperKey,
        IsAvailable: false,
        LivePriceEgp: null,
        ProductUrl: null,
        IsSuccess: true);

    public static ScrapedStockResult Failure(string scraperKey, string errorMessage) => new(
        scraperKey,
        IsAvailable: false,
        LivePriceEgp: null,
        ProductUrl: null,
        IsSuccess: false,
        ErrorMessage: errorMessage);

    public static ScrapedStockResult FromMatch(
        string scraperKey,
        ScrapedProductCandidate match,
        bool preferArabicName = false) => new(
            scraperKey,
            IsAvailable: match.IsAvailable,
            LivePriceEgp: match.PriceEgp,
            ProductUrl: match.ProductUrl,
            IsSuccess: true,
            ImageUrl: match.ImageUrl,
            MatchedProductName: preferArabicName
                ? (!string.IsNullOrWhiteSpace(match.TitleAr) ? match.TitleAr : match.TitleEn)
                : (!string.IsNullOrWhiteSpace(match.TitleEn) ? match.TitleEn : match.TitleAr));

    public static List<string> BuildSearchQueries(
        DrugSearchContext context,
        bool includeArabic = true,
        int minLength = 1)
    {
        var queries = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? value)
        {
            var trimmed = value?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && trimmed.Length >= minLength && seen.Add(trimmed))
            {
                queries.Add(trimmed);
            }
        }

        Add(context.CleanedQueryEn);
        Add(context.BrandTokenEn);
        if (includeArabic)
        {
            Add(context.CommercialNameAr);
        }

        return queries;
    }

    public static List<string> BuildArabicFirstSearchQueries(DrugSearchContext context, int minLength = 2)
    {
        var queries = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? value)
        {
            var trimmed = value?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && trimmed.Length >= minLength && seen.Add(trimmed))
            {
                queries.Add(trimmed);
            }
        }

        if (!string.IsNullOrWhiteSpace(context.CommercialNameAr))
        {
            var arFirstTwo = string.Join(' ',
                context.CommercialNameAr.Split([' ', '-', '/', '+'], StringSplitOptions.RemoveEmptyEntries).Take(2));
            Add(arFirstTwo);
            Add(context.CommercialNameAr);
        }

        Add(context.CleanedQueryEn);
        Add(context.BrandTokenEn);
        return queries;
    }

    public static List<(string Locale, string Query)> BuildLocalizedSearchAttempts(DrugSearchContext context)
    {
        var attempts = new List<(string Locale, string Query)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string locale, string? value)
        {
            var trimmed = value?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add($"{locale}:{trimmed}"))
            {
                attempts.Add((locale, trimmed));
            }
        }

        TryAdd("en", context.CleanedQueryEn);
        TryAdd("en", context.BrandTokenEn);
        TryAdd("ar", context.CommercialNameAr);
        return attempts;
    }

    public static HttpRequestMessage CreateJsonGetRequest(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    public static HttpRequestMessage CreateHtmlGetRequest(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8");
        return request;
    }

    public static async Task<ScrapedStockResult> ExecuteSearchAsync<TAttempt>(
        HttpClient httpClient,
        ILogger logger,
        string scraperKey,
        DrugSearchContext context,
        IReadOnlyList<TAttempt> attempts,
        Func<TAttempt, HttpRequestMessage> requestFactory,
        Func<TAttempt, string, List<ScrapedProductCandidate>> parseCandidates,
        CancellationToken ct,
        bool preferArabicMatchedName = false,
        string? logQueryContext = null)
    {
        if (attempts.Count == 0)
        {
            return NotFound(scraperKey);
        }

        var queryLabel = logQueryContext ?? context.CleanedQueryEn;

        try
        {
            foreach (var attempt in attempts)
            {
                using var request = requestFactory(attempt);
                using var response = await httpClient.SendAsync(request, ct);

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    var msg = $"Blocked by site protection (HTTP {(int)response.StatusCode}).";
                    logger.LogWarning("[{ScraperKey}] {Message} Attempt: '{Attempt}'", scraperKey, msg, attempt);
                    return Failure(scraperKey, msg);
                }

                if (!response.IsSuccessStatusCode)
                {
                    var msg = $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
                    logger.LogWarning("[{ScraperKey}] {Message} Attempt: '{Attempt}'", scraperKey, msg, attempt);
                    return Failure(scraperKey, msg);
                }

                var body = await response.Content.ReadAsStringAsync(ct);
                var candidates = parseCandidates(attempt, body);
                var bestMatch = ProductMatchValidator.SelectBestMatch(candidates, context);

                if (bestMatch is not null)
                {
                    return FromMatch(scraperKey, bestMatch, preferArabicMatchedName);
                }
            }

            return NotFound(scraperKey);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            const string msg = "Request timed out.";
            logger.LogWarning("[{ScraperKey}] {Message} Query: '{Query}'.", scraperKey, msg, queryLabel);
            return Failure(scraperKey, msg);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "[{ScraperKey}] Network error for '{Query}'.", scraperKey, queryLabel);
            return Failure(scraperKey, $"Network error: {ex.Message}");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[{ScraperKey}] Scraping error for '{Query}'.", scraperKey, queryLabel);
            return Failure(scraperKey, $"Scraping error: {ex.Message}");
        }
    }

    public static string? GetOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public static decimal? GetPositiveDecimal(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var num) && num > 0)
        {
            return num;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            decimal.TryParse(prop.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            return parsed;
        }

        return null;
    }

    public static (string TitleEn, string? TitleAr) SplitBilingualTitle(string name, bool preferArabicOnly = false)
    {
        var hasArabic = name.Any(c => c >= '\u0600' && c <= '\u06FF');
        var hasLatin = name.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));
        var titleEn = preferArabicOnly
            ? (hasLatin && !hasArabic ? name : string.Empty)
            : (hasLatin || !hasArabic ? name : string.Empty);
        var titleAr = hasArabic ? name : null;
        return (titleEn, titleAr);
    }
}
