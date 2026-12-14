namespace Agzakhana.Application.Interfaces;

/// <summary>
/// Size-bounded in-memory cache for high-cardinality keys (AI responses, geolocation distances,
/// image URLs, and negative-lookup flags) to prevent unbounded heap growth.
/// </summary>
public interface IBoundedMemoryCache
{
    bool TryGetValue<T>(string key, out T? value);
    void Set<T>(string key, T value, TimeSpan absoluteExpirationRelativeToNow, long size = 1);
    void Remove(string key);
}
