namespace Darkraise.Win32UI.AutomationApp.Collections;

public interface IResolutionBasedCollection<T>
{
    T this[string key] { get; }
    T this[string resolutionKey, string key, bool isFullScreen] { get; }

    void Add(string resolutionKey, string key, T value, bool isFullScreen);
    void Add(string key, T value);

    bool ContainsKey(string key);
    bool ContainsKey(string resolution, string key, bool isFullScreen);
}
