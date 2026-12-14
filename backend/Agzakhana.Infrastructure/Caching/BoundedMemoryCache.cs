using Agzakhana.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace Agzakhana.Infrastructure.Caching;

public sealed class BoundedMemoryCache : IBoundedMemoryCache, IDisposable
{
    public const long DefaultSizeLimit = 4096;

    private readonly MemoryCache _cache;

    public BoundedMemoryCache(long sizeLimit = DefaultSizeLimit)
    {
        if (sizeLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeLimit), "Cache size limit must be positive.");
        }

        _cache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = sizeLimit,
            CompactionPercentage = 0.25
        });
    }

    public int Count => _cache.Count;

    public bool TryGetValue<T>(string key, out T? value)
    {
        return _cache.TryGetValue(key, out value);
    }

    public void Set<T>(string key, T value, TimeSpan absoluteExpirationRelativeToNow, long size = 1)
    {
        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = absoluteExpirationRelativeToNow,
            Size = Math.Max(1, size)
        };

        _cache.Set(key, value, options);
    }

    public void Remove(string key)
    {
        _cache.Remove(key);
    }

    public void Dispose()
    {
        _cache.Dispose();
    }
}
