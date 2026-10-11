namespace Darkraise.Win32UI.AutomationApp.Collections;

/// <summary>Values looked up by key and, optionally, by resolution and full-screen state.</summary>
public interface IResolutionMap<T>
{
    T this[string key] { get; }
    T this[string resolutionKey, string key, bool isFullScreen] { get; }

    void Add(string resolutionKey, string key, T value, bool isFullScreen);
    void Add(string key, T value);

    bool ContainsKey(string key);
    bool ContainsKey(string resolution, string key, bool isFullScreen);
}
