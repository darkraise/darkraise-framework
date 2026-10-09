namespace Darkraise.Win32UI.AutomationApp;

public readonly struct Resolution(string key, bool isFullScreen)
{
    public string Key { get; } = key;
    public bool IsFullScreen { get; } = isFullScreen;

    public override string ToString()
    {
        var fullScreen = IsFullScreen ? "Full screen" : "Normal window";
        return $"{Key} - {fullScreen}";
    }
}
