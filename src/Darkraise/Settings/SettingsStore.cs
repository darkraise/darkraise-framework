using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Logging;

namespace Darkraise.Settings;

/// <summary>
/// A single JSON file holding many independent, strongly-typed sections, each vended as
/// <see cref="IApplicationSettings{T}"/>. Self-marshals its writes (via <see cref="SettingsOptions.Marshal"/>)
/// and logs+swallows save I/O failures (when constructed with a logger).
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SettingsOptions _options;
    private readonly ISimpleLogger? _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly object _sync = new();
    private readonly Dictionary<string, ISectionView> _views = new(StringComparer.Ordinal);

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

            var view = new SectionView<T>(this, key, Materialize<T>(key));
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

            _resolvedPath = _options.FilePath ?? Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (!File.Exists(_resolvedPath))
            {
                _document = new JsonObject();
                return;
            }

            try
            {
                var text = File.ReadAllText(_resolvedPath, Encoding.UTF8);
                _document = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _logger?.Warning($"Settings file unreadable ({_resolvedPath}); using defaults.", ex);
                _document = new JsonObject();
            }
        }
    }

    private T Materialize<T>(string key)
        where T : class, new()
    {
        if (_document!.TryGetPropertyValue(key, out var node) && node is not null)
        {
            try
            {
                return node.Deserialize<T>(JsonOptions) ?? new T();
            }
            catch (JsonException ex)
            {
                _logger?.Warning($"Settings section '{key}' unreadable; using defaults.", ex);
            }
        }

        return new T();
    }

    private void SaveCore()
    {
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
                _document![view.Key] = view.ToNode(JsonOptions);
            }

            var directory = Path.GetDirectoryName(_resolvedPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_resolvedPath!, _document!.ToJsonString(JsonOptions), Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.Warning($"Settings save failed ({_resolvedPath}); changes not persisted.", ex);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private interface ISectionView
    {
        string Key { get; }
        JsonNode ToNode(JsonSerializerOptions options);
    }

    private sealed class SectionView<T>(SettingsStore store, string key, T instance) : IApplicationSettings<T>, ISectionView
        where T : class, new()
    {
        public string Key => key;
        public T Settings => instance;

        public void Save() => store.Save();

        public Task SaveAsync(CancellationToken cancellationToken = default) => store.SaveAsync(cancellationToken);

        public JsonNode ToNode(JsonSerializerOptions options) =>
            JsonSerializer.SerializeToNode(instance, options) ?? new JsonObject();
    }
}
