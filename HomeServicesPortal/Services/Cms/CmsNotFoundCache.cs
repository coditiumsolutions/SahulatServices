using HomeServicesPortal.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Remembers CMS paths that the CMS confirmed are missing, so unknown URLs are not looked up again
/// for a few minutes. The entry count is capped so a bot cannot grow memory without bound.
/// Uses its own <see cref="IMemoryCache"/> so the cap does not affect the rest of the app.
/// </summary>
public sealed class CmsNotFoundCache : IDisposable
{
    private readonly IMemoryCache _cache;
    private readonly CmsCacheSignal? _signal;
    private readonly TimeSpan _ttl;
    private readonly int _maxEntries;
    private int _count;

    public CmsNotFoundCache(IOptions<CmsOptions> options, CmsCacheSignal cacheSignal)
        : this(options, new MemoryCache(new MemoryCacheOptions()), cacheSignal)
    {
    }

    internal CmsNotFoundCache(IOptions<CmsOptions> options, IMemoryCache cache, CmsCacheSignal? cacheSignal = null)
    {
        var cms = options.Value;
        _ttl = TimeSpan.FromSeconds(cms.ClampNegativeCacheSeconds());
        _maxEntries = cms.ClampNegativeCacheMaxEntries();
        _cache = cache;
        _signal = cacheSignal;
    }

    internal CmsNotFoundCache(int maxEntries, TimeSpan ttl, CmsCacheSignal? cacheSignal = null)
    {
        _maxEntries = maxEntries;
        _ttl = ttl;
        _cache = new MemoryCache(new MemoryCacheOptions());
        _signal = cacheSignal;
    }

    public int Count => Volatile.Read(ref _count);

    public bool Contains(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return _cache.TryGetValue(Normalize(path), out _);
    }

    public void Remember(string? path, long? observedGeneration = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // A purge during the lookup that confirmed the miss must not re-poison the cache.
        var snapshot = _signal?.Capture();
        if (snapshot is CmsCacheSignal.Snapshot taken)
        {
            if (observedGeneration is long generation && generation != taken.Generation)
            {
                return;
            }

            if (taken.ChangeToken.HasChanged)
            {
                return;
            }
        }

        var key = Normalize(path);
        if (_cache.TryGetValue(key, out _))
        {
            return;
        }

        var slot = Interlocked.Increment(ref _count);
        if (slot > _maxEntries)
        {
            Interlocked.Decrement(ref _count);
            return;
        }

        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = _ttl
        };
        if (snapshot is CmsCacheSignal.Snapshot tokenSource)
        {
            options.AddExpirationToken(tokenSource.ChangeToken);
        }

        options.RegisterPostEvictionCallback(static (_, _, _, state) =>
        {
            Interlocked.Decrement(ref ((CmsNotFoundCache)state!)._count);
        }, this);

        _cache.Set(key, (byte)1, options);
    }

    public void Dispose() => (_cache as IDisposable)?.Dispose();

    private static string Normalize(string path) => path.Trim().Trim('/').ToLowerInvariant();
}
