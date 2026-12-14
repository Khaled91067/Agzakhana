using System.Net;
using System.Text;
using Agzakhana.Infrastructure.Caching;
using Agzakhana.Infrastructure.Location;
using Microsoft.Extensions.Logging.Abstractions;

namespace Agzakhana.Tests;

public class OverpassPharmacyBranchLocatorTests
{
    [Fact]
    public void CalculateDistanceKm_ReturnsZero_ForIdenticalCoordinates()
    {
        var km = OverpassPharmacyBranchLocator.CalculateDistanceKm(30.0444, 31.2357, 30.0444, 31.2357);

        Assert.Equal(0.0, km, precision: 6);
    }

    [Fact]
    public void CalculateDistanceKm_ComputesExpectedCairoDistance()
    {
        // Tahrir Square (30.0444, 31.2357) to Cairo International Airport (30.1219, 31.4056) ~ 18.5 km
        var km = OverpassPharmacyBranchLocator.CalculateDistanceKm(30.0444, 31.2357, 30.1219, 31.4056);

        Assert.InRange(km, 18.0, 19.2);
    }

    [Theory]
    [InlineData("Seif Pharmacies", "seif")]
    [InlineData("El-Seif Pharmacy", "seif")]
    [InlineData("صيدلية سيف", "seif")]
    [InlineData("صيدليات السيف", "seif")]
    [InlineData("Al Fouad Pharmacies", "alfouad")]
    [InlineData("صيدليات الفؤاد", "alfouad")]
    [InlineData("Tay Pharmacy", "tay")]
    [InlineData("صيدلية طاي", "tay")]
    [InlineData("Al Masry Pharmacy", "almasry")]
    [InlineData("صيدلية المصري", "almasry")]
    [InlineData("Delmar & Attalla Pharmacy", "delmar")]
    [InlineData("صيدلية دلمار وعطا الله", "delmar")]
    [InlineData("El Ezaby Pharmacy", null)]
    [InlineData("Stay Healthy Pharmacy", null)]
    [InlineData("Chefaa", null)]
    [InlineData("Vezeeta Pharmacy", null)]
    [InlineData("", null)]
    public void MatchScraperKey_MatchesEgyptianChainsInEnglishAndArabic_WithoutFalsePositives(
        string rawName,
        string? expectedKey)
    {
        var actual = OverpassPharmacyBranchLocator.MatchScraperKey(rawName);

        Assert.Equal(expectedKey, actual);
    }

    [Fact]
    public async Task GetNearestBranchDistancesAsync_ParsesNodesAndWays_KeepsMinimumDistance_AndCachesByRoundedCoordinates()
    {
        var jsonPayload = """
        {
          "elements": [
            {
              "type": "node",
              "lat": 30.0500,
              "lon": 31.2400,
              "tags": { "amenity": "pharmacy", "name:ar": "صيدلية سيف", "name:en": "Seif Pharmacy" }
            },
            {
              "type": "node",
              "lat": 30.0800,
              "lon": 31.3200,
              "tags": { "amenity": "pharmacy", "brand": "Seif" }
            },
            {
              "type": "way",
              "center": { "lat": 30.0620, "lon": 31.2500 },
              "tags": { "amenity": "pharmacy", "name": "Delmar & Attalla" }
            },
            {
              "type": "node",
              "lat": 30.0450,
              "lon": 31.2360,
              "tags": { "amenity": "pharmacy", "name": "El Ezaby" }
            }
          ]
        }
        """;

        var callCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref callCount);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var cache = new BoundedMemoryCache();
        var sut = new OverpassPharmacyBranchLocator(
            new StubHttpClientFactory(httpClient),
            cache,
            NullLogger<OverpassPharmacyBranchLocator>.Instance);

        var first = await sut.GetNearestBranchDistancesAsync(30.0444, 31.2357);
        var second = await sut.GetNearestBranchDistancesAsync(30.0449, 31.2352);

        Assert.Equal(1, callCount);
        Assert.Equal(2, first.Count);
        Assert.True(first.TryGetValue("seif", out var seifKm));
        Assert.True(first.TryGetValue("delmar", out var delmarKm));
        Assert.True(seifKm < 1.2);
        Assert.True(delmarKm > seifKm);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task GetNearestBranchDistancesAsync_FallsBackTo10Km_When5KmReturnsNoChainMatches()
    {
        var calls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            calls.Add(body);

            var payload = calls.Count == 1
                ? """{ "elements": [] }"""
                : """{ "elements": [ { "type": "node", "lat": 30.1000, "lon": 31.2500, "tags": { "name": "Al Fouad Pharmacies" } } ] }""";

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var cache = new BoundedMemoryCache();
        var sut = new OverpassPharmacyBranchLocator(
            new StubHttpClientFactory(httpClient),
            cache,
            NullLogger<OverpassPharmacyBranchLocator>.Instance);

        var result = await sut.GetNearestBranchDistancesAsync(30.0444, 31.2357);

        Assert.Equal(2, calls.Count);
        Assert.Contains("around%3A5000", calls[0]);
        Assert.Contains("around%3A10000", calls[1]);
        Assert.True(result.ContainsKey("alfouad"));
    }

    [Fact]
    public async Task GetNearestBranchDistancesAsync_ReturnsEmptyDictionary_OnUpstreamFailure()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        using var httpClient = new HttpClient(handler);
        using var cache = new BoundedMemoryCache();
        var sut = new OverpassPharmacyBranchLocator(
            new StubHttpClientFactory(httpClient),
            cache,
            NullLogger<OverpassPharmacyBranchLocator>.Instance);

        var result = await sut.GetNearestBranchDistancesAsync(30.0444, 31.2357);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetNearestBranchDistancesAsync_CoalescesConcurrentColdCacheRequests()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        var handler = new AsyncStubHttpMessageHandler(async (_, ct) =>
        {
            Interlocked.Increment(ref callCount);
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);

            const string payload = """{ "elements": [ { "type": "node", "lat": 30.0500, "lon": 31.2400, "tags": { "name": "Seif Pharmacies" } } ] }""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var cache = new BoundedMemoryCache();
        var sut = new OverpassPharmacyBranchLocator(
            new StubHttpClientFactory(httpClient),
            cache,
            NullLogger<OverpassPharmacyBranchLocator>.Instance);

        var t1 = sut.GetNearestBranchDistancesAsync(30.0444, 31.2357);
        await entered.Task;
        var t2 = sut.GetNearestBranchDistancesAsync(30.0448, 31.2351);

        release.SetResult();
        var results = await Task.WhenAll(t1, t2);

        Assert.Equal(1, callCount);
        Assert.True(results[0].ContainsKey("seif"));
        Assert.True(results[1].ContainsKey("seif"));
    }

    private sealed class AsyncStubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public AsyncStubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _responder(request, cancellationToken);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public StubHttpClientFactory(HttpClient client) => _client = client;

        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }
}
