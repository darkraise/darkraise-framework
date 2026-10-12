using System.Text.Json.Serialization.Metadata;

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

    /// <summary>
    /// Optional source-generated metadata resolver, required for NativeAOT / trimmed apps where
    /// reflection-based serialization is disabled. Supply a
    /// <see cref="System.Text.Json.Serialization.JsonSerializerContext"/> covering every section type
    /// (e.g. <c>JsonTypeInfoResolver.Combine(MyContext.Default, OtherContext.Default)</c>).
    /// When null and reflection is enabled (normal desktop apps), the store falls back to reflection. The
    /// Win32UI bootstrap always supplies a context for the theme section when <c>PersistTheme</c> is on.
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }
}
