namespace Darkraise.Settings;

/// <summary>
/// Configuration for <see cref="SettingsStore"/>.
/// </summary>
public sealed class SettingsOptions
{
    /// <summary>
    /// Settings file path. Null resolves to <c>AppContext.BaseDirectory/settings.json</c> at load time.
    /// </summary>
    public string? FilePath { get; set; }

    /// <summary>
    /// Optional thread marshaler for the serialize+write step. When set, <see cref="SettingsStore.Save"/>
    /// routes through it so saves are safe from any thread. Win32UI wires this to <c>MessageLoop.Invoke</c>
    /// (which runs inline when already on the UI thread). Null runs inline on the caller's thread.
    /// </summary>
    public Action<Action>? Marshal { get; set; }
}
