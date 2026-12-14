using Agzakhana.Infrastructure.Caching;
using Agzakhana.Infrastructure.Images;

namespace Agzakhana.Tests;

public class PerformanceHardeningTests
{
    [Fact]
    public async Task ReadBoundedBytesAsync_ReturnsBytes_WhenStreamWithinLimitWithoutContentLength()
    {
        var payload = new byte[12_345];
        Random.Shared.NextBytes(payload);
        using var stream = new MemoryStream(payload);

        var result = await DrugImageProxyService.ReadBoundedBytesAsync(
            stream,
            expectedLength: null,
            maxBytes: 20_000,
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(payload, result);
    }

    [Fact]
    public async Task ReadBoundedBytesAsync_AbortsAndReturnsNull_WhenChunkedStreamExceedsLimit()
    {
        // Simulate a 100 KB stream with no Content-Length and a 16 KB cap
        var payload = new byte[100_000];
        using var stream = new MemoryStream(payload);

        var result = await DrugImageProxyService.ReadBoundedBytesAsync(
            stream,
            expectedLength: null,
            maxBytes: 16_384,
            CancellationToken.None);

        Assert.Null(result);
        // Should have aborted early without reading the entire 100 KB stream
        Assert.True(stream.Position < payload.Length);
    }

    [Fact]
    public void BoundedMemoryCache_EnforcesSizeLimitAndEvictsOverflow()
    {
        using var cache = new BoundedMemoryCache(sizeLimit: 10);

        for (var i = 0; i < 25; i++)
        {
            cache.Set($"key:{i}", i, TimeSpan.FromMinutes(5));
        }

        Assert.True(cache.Count <= 10);
    }
}
