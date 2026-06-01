using System.Collections.Concurrent;

namespace Darkraise.RateLimitation;

public class DefaultTrackingMemoryCache : ITrackingCache
{
    private readonly ConcurrentDictionary<string, object> _cache = new();

    public Task<bool> Exists(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Task.FromResult(_cache.ContainsKey(key));
    }

    public Task<T> Get<T>(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (_cache.TryGetValue(key, out var value))
        {
            return Task.FromResult((T)value);
        }
        throw new KeyNotFoundException($"Key '{key}' not found in cache.");
    }

    public async Task<T> GetOrCreate<T>(string key, Func<Task<T>> valueFactory)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (_cache.TryGetValue(key, out var existing))
            return (T)existing;

        var newValue =
            await valueFactory() ?? throw new ArgumentNullException(nameof(valueFactory), "Value factory returned null.");
        return (T)_cache.GetOrAdd(key, newValue!);
    }

    public Task<bool> Remove(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Task.FromResult(_cache.TryRemove(key, out _));
    }

    public Task<T> Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (value == null)
        {
            throw new ArgumentNullException(nameof(value), "Value cannot be null.");
        }
        _cache[key] = value;

        return Task.FromResult(value);
    }
}
