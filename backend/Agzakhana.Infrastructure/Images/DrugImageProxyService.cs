using Agzakhana.Application.Interfaces;

namespace Agzakhana.Infrastructure.Images;

public sealed class DrugImageProxyService : IDrugImageProxyService
{
    private const long MaxProxiedImageBytes = 5 * 1024 * 1024; // 5 MB safety cap

    private readonly IDrugRepository _drugRepository;
    private readonly IHttpClientFactory _httpClientFactory;

    public DrugImageProxyService(
        IDrugRepository drugRepository,
        IHttpClientFactory httpClientFactory)
    {
        _drugRepository = drugRepository;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<ProxiedDrugImage?> GetDrugImageAsync(int drugId, CancellationToken ct = default)
    {
        var imageUrl = await _drugRepository.GetImageUrlByIdAsync(drugId, ct);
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

            if (response.Content.Headers.ContentLength is > MaxProxiedImageBytes)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0 || bytes.Length > MaxProxiedImageBytes)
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
}
