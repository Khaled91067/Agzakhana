using System.Buffers;
using Agzakhana.Application.Interfaces;

namespace Agzakhana.Infrastructure.Images;

public sealed class DrugImageProxyService : IDrugImageProxyService
{
    internal const long MaxProxiedImageBytes = 5 * 1024 * 1024; // 5 MB safety cap
    private const int StreamBufferSize = 8192;
    private static readonly TimeSpan ImageUrlCacheTtl = TimeSpan.FromMinutes(30);

    private readonly IDrugRepository _drugRepository;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IBoundedMemoryCache? _boundedCache;

    public DrugImageProxyService(
        IDrugRepository drugRepository,
        IHttpClientFactory httpClientFactory,
        IBoundedMemoryCache? boundedCache = null)
    {
        _drugRepository = drugRepository;
        _httpClientFactory = httpClientFactory;
        _boundedCache = boundedCache;
    }

    public static string GetImageUrlCacheKey(int drugId) => $"img-url:{drugId}";

    public async Task<ProxiedDrugImage?> GetDrugImageAsync(int drugId, CancellationToken ct = default)
    {
        var imageUrl = await ResolveImageUrlAsync(drugId, ct);
        if (string.IsNullOrWhiteSpace(imageUrl) ||
            !Uri.TryCreate(imageUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        try
        {
            var client = _httpClientFactory.CreateClient(DependencyInjection.DrugImageProxyHttpClientName);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is > MaxProxiedImageBytes)
            {
                return null;
            }

            await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
            var bytes = await ReadBoundedBytesAsync(contentStream, contentLength, MaxProxiedImageBytes, ct);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var contentType = !string.IsNullOrWhiteSpace(mediaType) &&
                              mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? mediaType
                : "image/jpeg";

            return new ProxiedDrugImage(bytes, contentType);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    internal static async Task<byte[]?> ReadBoundedBytesAsync(
        Stream stream,
        long? expectedLength,
        long maxBytes,
        CancellationToken ct)
    {
        var initialCapacity = expectedLength is > 0 && expectedLength.Value <= maxBytes
            ? (int)expectedLength.Value
            : StreamBufferSize;

        using var ms = new MemoryStream(initialCapacity);
        var buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
        try
        {
            long totalRead = 0;
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer.AsMemory(0, StreamBufferSize), ct)) > 0)
            {
                totalRead += bytesRead;
                if (totalRead > maxBytes)
                {
                    return null;
                }

                ms.Write(buffer, 0, bytesRead);
            }

            return ms.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task<string?> ResolveImageUrlAsync(int drugId, CancellationToken ct)
    {
        var cacheKey = GetImageUrlCacheKey(drugId);
        if (_boundedCache is not null && _boundedCache.TryGetValue(cacheKey, out string? cachedUrl))
        {
            return cachedUrl;
        }

        var imageUrl = await _drugRepository.GetImageUrlByIdAsync(drugId, ct);
        if (_boundedCache is not null && !string.IsNullOrWhiteSpace(imageUrl))
        {
            _boundedCache.Set(cacheKey, imageUrl, ImageUrlCacheTtl);
        }

        return imageUrl;
    }
}
