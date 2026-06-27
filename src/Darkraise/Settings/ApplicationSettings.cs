using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;

namespace Darkraise.Settings;

/// <summary>
/// JSON file-based application settings persistence.
/// </summary>
/// <remarks>
/// This implementation serializes an arbitrary <typeparamref name="TSettings"/> with reflection-based
/// <see cref="JsonSerializer"/> and is therefore <b>not</b> NativeAOT/trim safe. For AOT or trimmed apps,
/// use <see cref="SettingsStore"/> instead (via <c>AddSettings</c>/<c>AddSettingsSection&lt;T&gt;</c>): it
/// vends the same <see cref="IApplicationSettings{T}"/> contract through a source-generated
/// <c>JsonTypeInfoResolver</c>. Because <see cref="SettingsStore"/> implements that interface AOT-safely, the
/// interface deliberately carries no trim/AOT attributes; the reflection here is suppressed locally instead.
/// </remarks>
/// <typeparam name="TSettings">The settings type.</typeparam>
public class ApplicationSettings<TSettings> : IApplicationSettings<TSettings>
    where TSettings : new()
{
    private readonly string _filePath;
    private readonly TSettings _settings;
    private readonly SemaphoreSlim _asyncLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Gets the settings instance.
    /// </summary>
    public TSettings Settings => _settings;

    /// <summary>
    /// Creates a new ApplicationSettings instance.
    /// </summary>
    /// <param name="filePath">The path to the settings file. Defaults to {AppName}.config</param>
    public ApplicationSettings(string? filePath = null)
    {
        _filePath = filePath ?? $"{AppDomain.CurrentDomain.FriendlyName}.config";
        _settings = Load();
    }

    /// <summary>
    /// Saves the current settings to the file.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "Reflection-based System.Text.Json over an arbitrary TSettings. The shared IApplicationSettings interface "
            + "stays attribute-free so the AOT-safe SettingsStore.SectionView<T> path is not forced to carry a false annotation; "
            + "AOT consumers must use SettingsStore (source-generated JsonTypeInfoResolver)."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "Reflection-based System.Text.Json requires runtime code generation. The shared IApplicationSettings interface "
            + "stays attribute-free for the AOT-safe SettingsStore.SectionView<T> path; AOT consumers must use SettingsStore."
    )]
    public void Save()
    {
        _asyncLock.Wait();
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = JsonSerializer.Serialize(_settings, JsonOptions);
            File.WriteAllText(_filePath, content, Encoding.UTF8);
        }
        finally
        {
            _asyncLock.Release();
        }
    }

    /// <summary>
    /// Saves the current settings asynchronously.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "Reflection-based System.Text.Json over an arbitrary TSettings. The shared IApplicationSettings interface "
            + "stays attribute-free so the AOT-safe SettingsStore.SectionView<T> path is not forced to carry a false annotation; "
            + "AOT consumers must use SettingsStore (source-generated JsonTypeInfoResolver)."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "Reflection-based System.Text.Json requires runtime code generation. The shared IApplicationSettings interface "
            + "stays attribute-free for the AOT-safe SettingsStore.SectionView<T> path; AOT consumers must use SettingsStore."
    )]
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _asyncLock.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = JsonSerializer.Serialize(_settings, JsonOptions);
            await File.WriteAllTextAsync(_filePath, content, Encoding.UTF8, cancellationToken);
        }
        finally
        {
            _asyncLock.Release();
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "Reflection-based System.Text.Json over an arbitrary TSettings. The shared IApplicationSettings interface "
            + "stays attribute-free so the AOT-safe SettingsStore.SectionView<T> path is not forced to carry a false annotation; "
            + "AOT consumers must use SettingsStore (source-generated JsonTypeInfoResolver)."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "Reflection-based System.Text.Json requires runtime code generation. The shared IApplicationSettings interface "
            + "stays attribute-free for the AOT-safe SettingsStore.SectionView<T> path; AOT consumers must use SettingsStore."
    )]
    private TSettings Load()
    {
        if (!File.Exists(_filePath))
        {
            var settings = new TSettings();
            SaveInternal(settings);
            return settings;
        }

        try
        {
            var content = File.ReadAllText(_filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<TSettings>(content, JsonOptions) ?? new TSettings();
        }
        catch (JsonException)
        {
            // If deserialization fails, return default settings
            return new TSettings();
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "Reflection-based System.Text.Json over an arbitrary TSettings. The shared IApplicationSettings interface "
            + "stays attribute-free so the AOT-safe SettingsStore.SectionView<T> path is not forced to carry a false annotation; "
            + "AOT consumers must use SettingsStore (source-generated JsonTypeInfoResolver)."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:RequiresDynamicCode",
        Justification = "Reflection-based System.Text.Json requires runtime code generation. The shared IApplicationSettings interface "
            + "stays attribute-free for the AOT-safe SettingsStore.SectionView<T> path; AOT consumers must use SettingsStore."
    )]
    private void SaveInternal(TSettings settings)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var content = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_filePath, content, Encoding.UTF8);
    }
}
