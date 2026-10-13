using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
/// <para>
/// A settings file that fails to parse is copied to <c>{path}.corrupt-{UTC yyyyMMdd-HHmmss}</c> before defaults are used,
/// so the next save cannot destroy the only copy. A failed copy is ignored silently.
/// </para>
/// </remarks>
/// <typeparam name="TSettings">The settings type.</typeparam>
[Obsolete(ApplicationSettingsRegistration.ObsoleteMessage)]
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The SemaphoreSlim(1, 1) never touches AvailableWaitHandle, so it owns no unmanaged handle."
)]
public class ApplicationSettings<TSettings> : IApplicationSettings<TSettings>
    where TSettings : new()
{
    private readonly string _filePath;
    private readonly string? _oldFilePath;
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
    /// <param name="filePath">
    /// The path to the settings file. Defaults to <c>{AppName}.config</c> beside the executable
    /// (<see cref="AppContext.BaseDirectory"/>); while that file does not exist, a <c>{AppName}.config</c> in the current
    /// working directory is read as the starting settings and never changed. A relative path resolves against the
    /// working directory.
    /// </param>
    public ApplicationSettings(string? filePath = null)
        : this(filePath, AppContext.BaseDirectory, Directory.GetCurrentDirectory()) { }

    internal ApplicationSettings(string? filePath, string baseDirectory, string workingDirectory)
    {
        if (filePath is not null)
        {
            _filePath = filePath;
        }
        else
        {
            var fileName = $"{AppDomain.CurrentDomain.FriendlyName}.config";
            _filePath = Path.Combine(baseDirectory, fileName);
            _oldFilePath = Path.Combine(workingDirectory, fileName);
        }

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
            WriteAtomically(content, Encoding.UTF8);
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
            await WriteAtomicallyAsync(content, Encoding.UTF8, cancellationToken);
        }
        finally
        {
            _asyncLock.Release();
        }
    }

    // Until the file beside the executable exists, the file the old default wrote in the working directory is the
    // starting point. It is only read: the first write goes to _filePath, so the carry-over happens once.
    private TSettings Load()
    {
        if (File.Exists(_filePath))
        {
            return Read(_filePath, keepCorruptCopy: true);
        }

        var settings =
            _oldFilePath is not null && File.Exists(_oldFilePath) ? Read(_oldFilePath, keepCorruptCopy: false) : new TSettings();
        SaveInternal(settings);
        return settings;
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
    private static TSettings Read(string path, bool keepCorruptCopy)
    {
        try
        {
            var content = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<TSettings>(content, JsonOptions) ?? new TSettings();
        }
        catch (JsonException)
        {
            if (keepCorruptCopy)
            {
                KeepCorruptCopy(path);
            }

            // If deserialization fails, return default settings
            return new TSettings();
        }
    }

    // The next save replaces this file, so the copy is all that keeps the user's settings. The copy fails only when the
    // folder is not writable or the disk is full, and then that save fails too and the original survives, or when a
    // copy from the same second already exists.
    private static void KeepCorruptCopy(string path)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        try
        {
            File.Copy(path, $"{path}.corrupt-{stamp}", overwrite: false);
        }
        catch (IOException)
        {
            // Best effort, as above.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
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
        WriteAtomically(content, Encoding.UTF8);
    }

    // The temp name is unique per write so a concurrent writer cannot delete the file this
    // one is still writing.
    private string CreateTempPath() => $"{_filePath}.{Guid.NewGuid():N}.tmp";

    private void WriteAtomically(string content, Encoding encoding)
    {
        var tempPath = CreateTempPath();
        try
        {
            File.WriteAllText(tempPath, content, encoding);

            // Serialize fully before touching the target: a crash mid-write leaves the
            // previous settings intact instead of a truncated file.
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
    }

    private async Task WriteAtomicallyAsync(string content, Encoding encoding, CancellationToken cancellationToken = default)
    {
        var tempPath = CreateTempPath();
        try
        {
            await File.WriteAllTextAsync(tempPath, content, encoding, cancellationToken);

            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            throw;
        }
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp file must not mask the original failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }
}
