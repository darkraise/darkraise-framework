namespace Darkraise.Settings;

/// <summary>Describes a save that <see cref="SettingsStore"/> could not complete.</summary>
public sealed class SettingsSaveFailedEventArgs(string? path, Exception exception) : EventArgs
{
    /// <summary>The file the save targeted (<see cref="SettingsStore.ResolvedPath"/>).</summary>
    public string? Path { get; } = path;

    /// <summary>What the save threw, after its retries.</summary>
    public Exception Exception { get; } = exception;
}
