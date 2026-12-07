using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Logging;
using Darkraise.Serialization;

namespace Darkraise.Settings;

/// <summary>
/// A single JSON file holding many independent, strongly-typed sections, each vended as
/// <see cref="IApplicationSettings{T}"/>. Self-marshals its writes (via <see cref="SettingsOptions.Marshal"/>).
/// A failed save is logged (when constructed with a logger) and reported through <see cref="SaveFailed"/>; it is
/// never thrown. A save replaces the file through a temporary file and a rename, writes in place only where the system
/// refuses that, and can leave a <c>settings.json.&lt;hex&gt;.tmp</c> beside the file when the process is killed during a
/// save.
/// </summary>
/// <remarks>
/// Serialization goes through a <see cref="JsonTypeInfo{T}"/> obtained from the configured
/// <see cref="SettingsOptions.TypeInfoResolver"/>, so the store is NativeAOT/trim safe when a
/// source-generated context is supplied. The reflection fallback is gated on
/// <see cref="JsonSerializer.IsReflectionEnabledByDefault"/> and never runs in a reflection-disabled
/// (AOT) build.
/// </remarks>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The SemaphoreSlim(1, 1) never touches AvailableWaitHandle, so it owns no unmanaged handle."
)]
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Template = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly SettingsOptions _options;
    private readonly ISimpleLogger? _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly object _sync = new();
    private readonly Dictionary<string, ISectionView> _views = new(StringComparer.Ordinal);

    private JsonSerializerOptions? _json;
    private JsonObject? _document;
    private string? _resolvedPath;

    public SettingsStore(SettingsOptions? options = null, ISimpleLogger? logger = null)
    {
        _options = options ?? new SettingsOptions();
        _logger = logger;
    }

    /// <summary>Get-or-create a typed view onto a named section. Key defaults to the camelCased type name.</summary>
    public IApplicationSettings<T> Section<T>(string? name = null)
        where T : class, new()
    {
        EnsureLoaded();
        var key = name ?? JsonNamingPolicy.CamelCase.ConvertName(typeof(T).Name);
        lock (_sync)
        {
            if (_views.TryGetValue(key, out var existing))
            {
                return (IApplicationSettings<T>)existing;
            }

            var typeInfo = (JsonTypeInfo<T>)_json!.GetTypeInfo(typeof(T));
            var view = new SectionView<T>(this, key, Materialize(key, typeInfo), typeInfo);
            _views[key] = view;
            return view;
        }
    }

    /// <summary>True if the named section was present in the file as loaded.</summary>
    public bool Contains(string name)
    {
        EnsureLoaded();
        return _document!.ContainsKey(name);
    }

    /// <summary>
    /// The file this store reads and writes. Reading it loads the store first when nothing has yet,
    /// so the path is resolved by the time it returns.
    /// <para>
    /// <see cref="Save"/> never throws for a failed write — it logs and raises <see cref="SaveFailed"/>, so an
    /// application's exit flush cannot crash — and this names the file a caller reads back or reports.
    /// </para>
    /// </summary>
    public string? ResolvedPath
    {
        get
        {
            EnsureLoaded();
            return _resolvedPath;
        }
    }

    /// <summary>
    /// Raised when a save fails, after its retries, on the thread that ran the save: inside
    /// <see cref="SettingsOptions.Marshal"/> when one is set. The store's write lock is already released, so a handler
    /// may call <see cref="Save"/> again. Each handler runs on its own: one that throws is logged and the next still
    /// runs, so <see cref="Save"/> never throws for a failed write.
    /// <para>
    /// A handler that saves again on a store that keeps failing re-enters itself, so it bounds its own retries. Without
    /// a logger a failed save and a throwing handler leave no trace, so a host that must know subscribes.
    /// </para>
    /// </summary>
    public event EventHandler<SettingsSaveFailedEventArgs>? SaveFailed;

    /// <summary>Serialize every materialized section and write the whole file (routed through the marshaler).</summary>
    public void Save() => Dispatch(SaveCore);

    public Task SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Save();
        return Task.CompletedTask;
    }

    private void Dispatch(Action action)
    {
        if (_options.Marshal is { } marshal)
        {
            marshal(action);
        }
        else
        {
            action();
        }
    }

    private const string FileName = "settings.json";

    /// <summary>Test seam: replaces the <c>ApplicationData</c> lookup, read at the first load. Empty means none.</summary>
    internal string? UserDataRootForTest { get; set; }

    /// <summary>Test seam: replaces <see cref="AppContext.BaseDirectory"/>, read at the first load.</summary>
    internal string? BaseDirectoryForTest { get; set; }

    private void EnsureLoaded()
    {
        if (_document is not null)
        {
            return;
        }

        lock (_sync)
        {
            if (_document is not null)
            {
                return;
            }

            _json ??= BuildJsonOptions(_options.TypeInfoResolver);
            (_resolvedPath, var carryOver) = ResolvePaths();
            var source =
                File.Exists(_resolvedPath) ? _resolvedPath
                : carryOver is not null && File.Exists(carryOver) ? carryOver
                : null;
            if (source is null)
            {
                _document = new JsonObject();
                return;
            }

            try
            {
                var text = File.ReadAllText(source, Encoding.UTF8);
                _document = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
                if (!string.Equals(source, _resolvedPath, StringComparison.Ordinal))
                {
                    _logger?.Information($"Settings carried over from {source}; saves go to {_resolvedPath}.");
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _logger?.Warning($"Settings file unreadable ({source}); using defaults.", ex);
                _document = new JsonObject();
            }
        }
    }

    // The file to read and write, and on the per-user route the old file beside the executable that a first load
    // reads while the per-user file does not exist yet.
    private (string Path, string? CarryOver) ResolvePaths()
    {
        if (_options.FilePath is { } explicitPath)
        {
            return (explicitPath, null);
        }

        var besideExecutable = Path.Combine(BaseDirectoryForTest ?? AppContext.BaseDirectory, FileName);
        if (_options.UserFolderName is not { } folder)
        {
            return (besideExecutable, null);
        }

        var root = UserDataRootForTest ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (root.Length == 0)
        {
            _logger?.Warning($"No per-user data folder on this system; settings stay at {besideExecutable}.");
            return (besideExecutable, null);
        }

        return (Path.Combine(root, folder, FileName), besideExecutable);
    }

    private T Materialize<T>(string key, JsonTypeInfo<T> typeInfo)
        where T : class, new()
    {
        if (_document!.TryGetPropertyValue(key, out var node) && node is not null)
        {
            try
            {
                return node.Deserialize(typeInfo) ?? new T();
            }
            catch (JsonException ex)
            {
                _logger?.Warning($"Settings section '{key}' unreadable; using defaults.", ex);
            }
        }

        return new T();
    }

    private const int MoveAttempts = 3;

    private bool _wroteInPlace;

    /// <summary>Test seam: called with the attempt number after a refused move of the settings file, before the wait.</summary>
    internal Action<int>? SaveRefusedForTest { get; set; }

    /// <summary>Test seam: replaces the move of the temporary file over the settings file.</summary>
    internal Action<string, string>? MoveForTest { get; set; }

    /// <summary>Test seam: replaces the creation of the settings file's temporary file.</summary>
    internal Func<string, FileStream>? CreateTemporaryForTest { get; set; }

    /// <summary>Test seam: replaces the write and the flush of the settings file's temporary file.</summary>
    internal Action<FileStream, byte[]>? WriteTemporaryForTest { get; set; }

    // A reader holding settings.json without delete sharing (a second instance, an editor, a suite polling the file)
    // refuses the move on Windows for moments; the waits stay short (75 ms in all) because the Win32UI marshal runs saves
    // on the UI thread. Both exception types are retried because which one Windows raises for a held file is not known
    // on the build host.
    private void Replace(string path, byte[] bytes)
    {
        var target = new FileInfo(path).LinkTarget is null
            ? path
            : File.ResolveLinkTarget(path, returnFinalTarget: true)!.FullName;
        var exists = File.Exists(target);
        if (!OperatingSystem.IsWindows() && exists)
        {
            new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
        }

        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        FileStream stream;
        try
        {
            stream = CreateTemporary(temporary, target, exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteInPlace(target, bytes, ex);
            return;
        }

        try
        {
            using (stream)
            {
                if (WriteTemporaryForTest is { } write)
                {
                    write(stream, bytes);
                }
                else
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
            }
        }
        catch
        {
            DeleteQuietly(temporary);
            throw;
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (MoveForTest is { } move)
                {
                    move(temporary, target);
                }
                else
                {
                    File.Move(temporary, target, overwrite: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < MoveAttempts)
                {
                    SaveRefusedForTest?.Invoke(attempt);
                    Thread.Sleep(25 * attempt);
                    continue;
                }

                DeleteQuietly(temporary);
                WriteInPlace(target, bytes, ex);
                return;
            }
        }
    }

    private FileStream CreateTemporary(string temporary, string target, bool targetExists)
    {
        if (CreateTemporaryForTest is { } create)
        {
            return create(temporary);
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (OperatingSystem.IsWindows() || !targetExists)
        {
            return new FileStream(temporary, options);
        }

        var mode = File.GetUnixFileMode(target);
        options.UnixCreateMode = mode;
        var stream = new FileStream(temporary, options);
        try
        {
            // UnixCreateMode is masked by the umask; the handle gets the target's exact bits before the first byte.
            File.SetUnixFileMode(stream.SafeFileHandle, mode);
            return stream;
        }
        catch
        {
            stream.Dispose();
            DeleteQuietly(temporary);
            throw;
        }
    }

    private void WriteInPlace(string target, byte[] bytes, Exception refusal)
    {
        if (!_wroteInPlace)
        {
            _wroteInPlace = true;
            _logger?.Warning(
                $"Settings file '{target}' could not be replaced through a temporary file and was written in place: {refusal.Message}",
                refusal
            );
        }

        File.WriteAllBytes(target, bytes);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void SaveCore()
    {
        Exception? failure = null;
        _ioLock.Wait();
        try
        {
            EnsureLoaded();
            ISectionView[] snapshot;
            lock (_sync)
            {
                snapshot = _views.Values.ToArray();
            }
            foreach (var view in snapshot)
            {
                _document![view.Key] = view.ToNode();
            }

            var directory = Path.GetDirectoryName(_resolvedPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            Replace(_resolvedPath!, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(_document!.ToJsonString(_json))]);
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or NotSupportedException
                        or InvalidOperationException
                        or JsonException
            )
        {
            // Persistence is best-effort: never crash the app (especially on the exit-flush path).
            // NotSupported/InvalidOperation cover a missing AOT metadata context for a section type.
            _logger?.Warning($"Settings save failed ({_resolvedPath}); changes not persisted.", ex);
            failure = ex;
        }
        finally
        {
            _ioLock.Release();
        }

        // After the release, so a handler that saves again does not wait on _ioLock forever.
        if (failure is not null)
        {
            RaiseSaveFailed(failure);
        }
    }

    private void RaiseSaveFailed(Exception exception)
    {
        if (SaveFailed is not { } handlers)
        {
            return;
        }

        var args = new SettingsSaveFailedEventArgs(_resolvedPath, exception);
        foreach (EventHandler<SettingsSaveFailedEventArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, args);
            }
            catch (Exception ex)
            {
                // A handler must neither crash the exit flush nor keep the next handler from running.
                _logger?.Warning("A SettingsStore.SaveFailed handler threw.", ex);
            }
        }
    }

    private static JsonSerializerOptions BuildJsonOptions(IJsonTypeInfoResolver? provided) =>
        JsonResolution.Create(Template, provided, enumsAsStrings: true);

    private interface ISectionView
    {
        string Key { get; }
        JsonNode ToNode();
    }

    private sealed class SectionView<T>(SettingsStore store, string key, T instance, JsonTypeInfo<T> typeInfo)
        : IApplicationSettings<T>,
            ISectionView
        where T : class, new()
    {
        public string Key => key;
        public T Settings => instance;

        public void Save() => store.Save();

        public Task SaveAsync(CancellationToken cancellationToken = default) => store.SaveAsync(cancellationToken);

        public JsonNode ToNode() => JsonSerializer.SerializeToNode(instance, typeInfo) ?? new JsonObject();
    }
}
