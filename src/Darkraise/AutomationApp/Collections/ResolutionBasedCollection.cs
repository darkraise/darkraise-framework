namespace Darkraise.AutomationApp.Collections;

public abstract class ResolutionBasedCollection<T> : IResolutionBasedCollection<T>
{
    private readonly Dictionary<string, T> _dict = [];

    public T this[string resolutionKey, string key, bool isFullScreen = true]
    {
        get
        {
            var resolutionBasedKey = GetKey(resolutionKey, key, isFullScreen);
            if (_dict.TryGetValue(resolutionBasedKey, out var value))
            {
                return value;
            }

            if (_dict.TryGetValue(key, out value))
            {
                return value;
            }

            throw new KeyNotFoundException(
                $"Key '{key}' not found for resolution {resolutionKey}, and no default value for it."
            );
        }
    }

    public Dictionary<string, T> AllItems => _dict;

    public T this[string key] => _dict[key];

    public void Add(string resolutionKey, string key, T value, bool isFullScreen = true)
    {
        _dict[GetKey(resolutionKey, key, isFullScreen)] = value;
    }

    public void Add(string key, T value)
    {
        _dict[key] = value;
    }

    private static string GetKey(string resolutionKey, string key, bool isFullScreen) =>
        string.IsNullOrWhiteSpace(resolutionKey)
            ? key
            : isFullScreen
                ? $"{resolutionKey}_F_{key}"
                : $"{resolutionKey}_{key}";

    public bool ContainsKey(string key) => _dict.ContainsKey(key);

    public bool ContainsKey(string resolution, string key, bool isFullScreen = true)
    {
        var resolutionBasedKey = GetKey(resolution, key, isFullScreen);
        if (_dict.ContainsKey(resolutionBasedKey))
        {
            return true;
        }

        return _dict.ContainsKey(key);
    }
}
