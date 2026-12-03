using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Settings;

/// <summary>
/// Configuration for <see cref="SettingsStore"/>.
/// </summary>
public sealed class SettingsOptions
{
    private static readonly char[] s_separators = ['/', '\\'];

    private string? _userFolderName;

    /// <summary>
    /// Settings file path, which wins over <see cref="UserFolderName"/>. Null resolves at load time to
    /// <c>ApplicationData/&lt;UserFolderName&gt;/settings.json</c> when <see cref="UserFolderName"/> is set, otherwise to
    /// <c>AppContext.BaseDirectory/settings.json</c>.
    /// </summary>
    public string? FilePath { get; set; }

    /// <summary>
    /// Opts the store in to a per-user settings file and names its folder:
    /// <c>ApplicationData/&lt;UserFolderName&gt;/settings.json</c>. Null (the default) keeps the file beside the
    /// executable, and <see cref="FilePath"/>, when set, wins over this. While the per-user file does not exist, the
    /// store loads <c>AppContext.BaseDirectory/settings.json</c> as its starting point and never changes that file.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The name is empty or whitespace, is <c>.</c> or <c>..</c>, or holds a path separator or a character a file name
    /// cannot hold.
    /// </exception>
    public string? UserFolderName
    {
        get => _userFolderName;
        set
        {
            if (
                value is not null
                && (
                    string.IsNullOrWhiteSpace(value)
                    || value is "." or ".."
                    || value.IndexOfAny(s_separators) >= 0
                    || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                )
            )
            {
                throw new ArgumentException($"A settings folder name is a single path segment: '{value}'.", nameof(value));
            }

            _userFolderName = value;
        }
    }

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
    /// With reflection the store writes enums as names; without it the context decides, so give it
    /// <c>[JsonSourceGenerationOptions(UseStringEnumConverter = true)]</c> to read and write the same file.
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }
}
