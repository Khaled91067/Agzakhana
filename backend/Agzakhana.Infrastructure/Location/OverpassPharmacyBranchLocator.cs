using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Location;

public sealed class OverpassPharmacyBranchLocator : IPharmacyBranchLocator
{
    public const string HttpClientName = "OverpassApi";

    private const string OverpassEndpoint = "https://overpass-api.de/api/interpreter";
    private const int PrimaryRadiusMeters = 5000;
    private const int FallbackRadiusMeters = 10000;
    private const double EarthRadiusKm = 6371.0;

    private static readonly TimeSpan TotalLookupBudget = TimeSpan.FromSeconds(7.5);
    private static readonly TimeSpan SuccessCacheTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FailureCacheTtl = TimeSpan.FromMinutes(2);

    private static readonly IReadOnlyDictionary<string, double> EmptyDistances =
        new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] TagPriorityKeys =
    [
        "name",
        "name:en",
        "name:ar",
        "brand",
        "brand:en",
        "brand:ar",
        "operator"
    ];

    private static readonly (string ScraperKey, string[][] Phrases)[] ChainAliases =
    [
        ("seif", [["seif"], ["elseif"], ["el", "seif"], ["سيف"], ["السيف"]]),
        ("alfouad", [["alfouad"], ["elfouad"], ["fouad"], ["al", "fouad"], ["el", "fouad"], ["الفواد"], ["فواد"]]),
        ("tay", [["tay"], ["el", "tay"], ["طاي"], ["تاي"]]),
        ("almasry", [["almasry"], ["elmasry"], ["masry"], ["al", "masry"], ["el", "masry"], ["المصري"], ["مصري"]]),
        ("delmar", [["delmar"], ["attalla"], ["ataalla"], ["دلمار"], ["عطالله"], ["عطا", "الله"]])
    ];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IBoundedMemoryCache _memoryCache;
    private readonly ILogger<OverpassPharmacyBranchLocator> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyDictionary<string, double>>>> _inFlight =
        new(StringComparer.Ordinal);

    public OverpassPharmacyBranchLocator(
        IHttpClientFactory httpClientFactory,
        IBoundedMemoryCache memoryCache,
        ILogger<OverpassPharmacyBranchLocator> logger)
    {
        _httpClientFactory = httpClientFactory;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<string, double>> GetNearestBranchDistancesAsync(
        double latitude,
        double longitude,
        CancellationToken ct = default)
    {
        var cacheKey = BuildCacheKey(latitude, longitude);
        if (_memoryCache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, double>? cached) && cached is not null)
        {
            return cached;
        }

        // Coalesce concurrent cold-cache requests for the same rounded grid cell to prevent Overpass 429 bursts
        var lazy = _inFlight.GetOrAdd(
            cacheKey,
            key => new Lazy<Task<IReadOnlyDictionary<string, double>>>(
                () => FetchAndCacheCoalescedAsync(key, latitude, longitude),
                LazyThreadSafetyMode.ExecutionAndPublication));

        return await lazy.Value.WaitAsync(ct);
    }

    private async Task<IReadOnlyDictionary<string, double>> FetchAndCacheCoalescedAsync(
        string cacheKey,
        double latitude,
        double longitude)
    {
        try
        {
            if (_memoryCache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, double>? cached) && cached is not null)
            {
                return cached;
            }

            using var budgetCts = new CancellationTokenSource(TotalLookupBudget);

            var (primaryOk, primaryDistances) = await QueryOverpassAsync(
                latitude,
                longitude,
                PrimaryRadiusMeters,
                budgetCts.Token);

            if (!primaryOk)
            {
                _memoryCache.Set(cacheKey, EmptyDistances, FailureCacheTtl);
                return EmptyDistances;
            }

            if (primaryDistances.Count > 0)
            {
                _memoryCache.Set(cacheKey, primaryDistances, SuccessCacheTtl);
                return primaryDistances;
            }

            var (fallbackOk, fallbackDistances) = await QueryOverpassAsync(
                latitude,
                longitude,
                FallbackRadiusMeters,
                budgetCts.Token);

            if (!fallbackOk)
            {
                _memoryCache.Set(cacheKey, EmptyDistances, FailureCacheTtl);
                return EmptyDistances;
            }

            _memoryCache.Set(cacheKey, fallbackDistances, SuccessCacheTtl);
            return fallbackDistances;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Overpass pharmacy lookup failed for ({Lat}, {Lng}).", latitude, longitude);
            _memoryCache.Set(cacheKey, EmptyDistances, FailureCacheTtl);
            return EmptyDistances;
        }
        finally
        {
            _inFlight.TryRemove(cacheKey, out _);
        }
    }

    public static string BuildCacheKey(double latitude, double longitude)
    {
        var roundedLat = Math.Round(latitude, 2, MidpointRounding.AwayFromZero);
        var roundedLng = Math.Round(longitude, 2, MidpointRounding.AwayFromZero);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"osm-pharmacy-dist:{roundedLat:F2}:{roundedLng:F2}");
    }

    public static double CalculateDistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);
        var rLat1 = DegreesToRadians(lat1);
        var rLat2 = DegreesToRadians(lat2);

        var sinLat = Math.Sin(dLat / 2.0);
        var sinLon = Math.Sin(dLon / 2.0);
        var a = (sinLat * sinLat) + (Math.Cos(rLat1) * Math.Cos(rLat2) * sinLon * sinLon);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));

        return EarthRadiusKm * c;
    }

    public static string? MatchScraperKey(IReadOnlyDictionary<string, string?> tags)
    {
        foreach (var key in TagPriorityKeys)
        {
            if (tags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                var match = MatchScraperKey(value);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }

    public static string? MatchScraperKey(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return null;
        }

        var normalized = ArabicTextNormalizer.NormalizeAlphanumericLower(rawName);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        foreach (var (scraperKey, phrases) in ChainAliases)
        {
            foreach (var phrase in phrases)
            {
                if (ContainsTokenPhrase(tokens, phrase))
                {
                    return scraperKey;
                }
            }
        }

        return null;
    }

    private async Task<(bool Success, IReadOnlyDictionary<string, double> Distances)> QueryOverpassAsync(
        double latitude,
        double longitude,
        int radiusMeters,
        CancellationToken ct)
    {
        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"[out:json][timeout:6];(node[\"amenity\"=\"pharmacy\"](around:{radiusMeters},{latitude:F6},{longitude:F6});way[\"amenity\"=\"pharmacy\"](around:{radiusMeters},{latitude:F6},{longitude:F6}););out center tags;");

        var client = _httpClientFactory.CreateClient(HttpClientName);
        using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("data", query)]);
        using var response = await client.PostAsync(OverpassEndpoint, content, ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Overpass API returned HTTP {StatusCode} for radius {Radius}m.",
                (int)response.StatusCode,
                radiusMeters);
            return (false, EmptyDistances);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("elements", out var elements) ||
            elements.ValueKind != JsonValueKind.Array)
        {
            return (true, EmptyDistances);
        }

        var minDistances = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var tagBuffer = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in elements.EnumerateArray())
        {
            if (!TryExtractCoordinates(element, out var elemLat, out var elemLng))
            {
                continue;
            }

            if (!element.TryGetProperty("tags", out var tagsElement) ||
                tagsElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            tagBuffer.Clear();
            foreach (var prop in tagsElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    tagBuffer[prop.Name] = prop.Value.GetString();
                }
            }

            var scraperKey = MatchScraperKey(tagBuffer);
            if (scraperKey is null)
            {
                continue;
            }

            var km = CalculateDistanceKm(latitude, longitude, elemLat, elemLng);
            if (!minDistances.TryGetValue(scraperKey, out var existingKm) || km < existingKm)
            {
                minDistances[scraperKey] = km;
            }
        }

        if (minDistances.Count == 0)
        {
            return (true, EmptyDistances);
        }

        var rounded = new Dictionary<string, double>(minDistances.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in minDistances)
        {
            rounded[kvp.Key] = Math.Round(kvp.Value, 1, MidpointRounding.AwayFromZero);
        }

        return (true, rounded);
    }

    private static bool TryExtractCoordinates(JsonElement element, out double lat, out double lng)
    {
        if (element.TryGetProperty("lat", out var latEl) &&
            element.TryGetProperty("lon", out var lonEl) &&
            latEl.ValueKind == JsonValueKind.Number &&
            lonEl.ValueKind == JsonValueKind.Number)
        {
            lat = latEl.GetDouble();
            lng = lonEl.GetDouble();
            return true;
        }

        if (element.TryGetProperty("center", out var centerEl) &&
            centerEl.ValueKind == JsonValueKind.Object &&
            centerEl.TryGetProperty("lat", out var cLatEl) &&
            centerEl.TryGetProperty("lon", out var cLonEl) &&
            cLatEl.ValueKind == JsonValueKind.Number &&
            cLonEl.ValueKind == JsonValueKind.Number)
        {
            lat = cLatEl.GetDouble();
            lng = cLonEl.GetDouble();
            return true;
        }

        lat = 0;
        lng = 0;
        return false;
    }

    private static bool ContainsTokenPhrase(string[] tokens, string[] phrase)
    {
        if (phrase.Length == 0 || tokens.Length < phrase.Length)
        {
            return false;
        }

        for (var i = 0; i <= tokens.Length - phrase.Length; i++)
        {
            var matched = true;
            for (var j = 0; j < phrase.Length; j++)
            {
                if (!string.Equals(tokens[i + j], phrase[j], StringComparison.Ordinal))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
