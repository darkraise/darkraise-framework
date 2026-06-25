# Win32UI Settings Persistence Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add opt-in persistence for the Win32UI theme (and a reusable, single-file multi-section settings core for future app config) so that theme changes survive application restarts.

**Architecture:** A UI-agnostic `SettingsStore` in core `Darkraise.Settings` owns one JSON file holding many strongly-typed *sections*, each vended as the existing `IApplicationSettings<T>`. A Win32UI glue layer adds a `ThemeState` DTO plus `ThemeManager.CaptureState`/`Apply`, and wires automatic load-before-first-window + debounced save-on-change behind a single `config.PersistTheme` flag. The store self-marshals its writes onto the UI thread and self-logs I/O failures.

**Tech Stack:** .NET 10, C# (file-scoped namespaces, primary constructors, nullable), `System.Text.Json` (incl. `System.Text.Json.Nodes`), the framework's own `ServiceContainer` DI and `ISimpleLogger`, xUnit.

**Spec:** `docs/superpowers/specs/2026-06-25-win32ui-settings-persistence-design.md` (read it; this plan implements it section-by-section).

## Global Constraints

- **Target frameworks:** core `Darkraise` and `Darkraise.Win32UI` both target `net10.0`. CA1416 is active (project is not `-windows`); methods calling OS-gated APIs carry `[SupportedOSPlatform("windows")]`. A CA1416 *warning* at an unattributed call site is tolerated (the repo already builds with pre-existing CA1416 warnings); it is never an error (no `TreatWarningsAsErrors`).
- **Zero third-party deps in core `Darkraise`** — BCL only. `System.Text.Json` is BCL; OK.
- **`Nullable enable`, `ImplicitUsings enable`, `LangVersion latest`, file-scoped namespaces** throughout. `System`, `System.IO`, `System.Threading`, `System.Threading.Tasks`, `System.Collections.Generic` are implicit; `System.Text.Json*` and `Darkraise.Logging` are **not** — add explicit `using`s.
- **Async conventions:** `CancellationToken cancellationToken = default` is the last parameter; async methods end in `Async`; no `async void`.
- **Enums persist as strings** via `JsonStringEnumConverter`; the store uses its own `JsonSerializerOptions` (camelCase + indented + string enums), separate from `Darkraise.Constants.*`.
- **One JSON file** holds all sections (`settings.json` next to the executable by default).
- **Theme tests** must carry `[Collection("ThemeManager")]` and reset static state with `ThemeManager.Initialize()` in the test-class constructor (ThemeManager is process-global static state).
- **Formatting:** `csharpier format <files>` (standalone CLI, printWidth 130) — **never** `dotnet csharpier` (it silently no-ops).
- **Commits:** Conventional Commits (`feat(...)`, `test(...)`). The spec doc lives under the gitignored `docs/superpowers/`; source and test files are tracked normally.

## File Structure

**Create:**
- `src/Darkraise/Settings/SettingsOptions.cs` — options POCO (`FilePath`, `Marshal`).
- `src/Darkraise/Settings/SettingsStore.cs` — single-file multi-section store; vends `IApplicationSettings<T>` section views; self-marshals + self-logs.
- `src/Darkraise/Settings/SettingsRegistration.cs` — `AddSettings` / `AddSettingsSection<T>` DI extensions.
- `src/Darkraise.Win32UI/Theming/ThemeState.cs` — persisted theme DTO (`CopyFrom`, `FromConfiguration`).
- `src/Darkraise.Win32UI/Application/ThemeBootstrap.cs` — pure, testable bootstrap helpers (`ResolveStartupTheme`, `ApplyStartupTheme`, `CaptureInto`).
- `tests/Darkraise.Tests/Settings/SettingsStoreTests.cs`
- `tests/Darkraise.Tests/Settings/SettingsRegistrationTests.cs`
- `tests/Darkraise.Tests/Win32UI/ThemeStateTests.cs`
- `tests/Darkraise.Tests/Win32UI/ThemePersistenceTests.cs` — `CaptureState`/`Apply` round-trip + clamps.
- `tests/Darkraise.Tests/Win32UI/ThemeBootstrapTests.cs`

**Modify:**
- `src/Darkraise.Win32UI/Theming/ThemeManager.cs` — add `CaptureState()` and `Apply(ThemeState, bool)`.
- `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs` — add `PersistTheme`, `SettingsFilePath`.
- `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs` — fields, replace theme-init block, `OnThemeChanged`, Run() teardown.
- `samples/Darkraise.Win32UIDemo/App.cs` — set `config.PersistTheme = true`.

---

### Task 1: `SettingsStore` + `SettingsOptions` (core single-file multi-section store)

Implements spec §5. The cohesive deliverable is a working store with round-trip, unknown-section preservation, per-section error isolation, self-marshal, and self-logging.

**Files:**
- Create: `src/Darkraise/Settings/SettingsOptions.cs`
- Create: `src/Darkraise/Settings/SettingsStore.cs`
- Test: `tests/Darkraise.Tests/Settings/SettingsStoreTests.cs`

**Interfaces:**
- Consumes: `IApplicationSettings<T>` (existing, `src/Darkraise/Settings/IApplicationSettings.cs`: `{ TSettings Settings { get; } void Save(); Task SaveAsync(CancellationToken); }` where `TSettings : new()`); `ISimpleLogger` + `SimpleLoggerExtensions.Warning(this ISimpleLogger, string, Exception?)` (`Darkraise.Logging`).
- Produces:
  - `SettingsOptions { string? FilePath; Action<Action>? Marshal; }`
  - `SettingsStore(SettingsOptions? options = null, ISimpleLogger? logger = null)` with `IApplicationSettings<T> Section<T>(string? name = null) where T : class, new()`, `bool Contains(string name)`, `void Save()`, `Task SaveAsync(CancellationToken cancellationToken = default)`.

- [ ] **Step 1: Write the test file (all store behaviors)**

Create `tests/Darkraise.Tests/Settings/SettingsStoreTests.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Logging;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drsettings_" + Guid.NewGuid().ToString("N"));

    public SettingsStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string PathFor(string file) => Path.Combine(_dir, file);

    private sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    private sealed class Other
    {
        public bool Flag { get; set; }
    }

    private enum Mood { Calm, Happy, Excited }

    private sealed class WithEnum
    {
        public Mood Mood { get; set; } = Mood.Calm;
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<string> Warnings { get; } = [];
        public string CategoryName => "test";
        public bool IsEnabled(LogLevel level) => true;
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Warning) Warnings.Add(message);
        }
        public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
            Log(level, message, exception);
        public void Log(LogEvent logEvent) { }
    }

    [Fact]
    public void Sections_RoundTrip_ThroughOneFile()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<Prefs>().Settings.Name = "alice";
        store.Section<Prefs>().Settings.Count = 3;
        store.Section<Other>().Settings.Flag = true;
        store.Save();

        var reloaded = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.Equal("alice", reloaded.Section<Prefs>().Settings.Name);
        Assert.Equal(3, reloaded.Section<Prefs>().Settings.Count);
        Assert.True(reloaded.Section<Other>().Settings.Flag);
    }

    [Fact]
    public void Section_ReturnsSameCachedView()
    {
        var store = new SettingsStore(new SettingsOptions { FilePath = PathFor("s.json") });
        Assert.Same(store.Section<Prefs>(), store.Section<Prefs>());
    }

    [Fact]
    public void DefaultKey_IsCamelCasedTypeName()
    {
        var path = PathFor("s.json");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<Prefs>().Settings.Name = "x";
        store.Save();
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(json.ContainsKey("prefs"));
    }

    [Fact]
    public void Save_PreservesUnknownSections()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"foreign":{"keep":true},"prefs":{"name":"a","count":1}}""");

        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<Prefs>().Settings.Count = 2;     // materialize + change only prefs
        store.Save();

        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True((bool)json["foreign"]!["keep"]!);  // foreign section survived
        Assert.Equal(2, (int)json["prefs"]!["count"]!);
    }

    [Fact]
    public void Contains_ReflectsFileAsLoaded()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"theme":{}}""");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.True(store.Contains("theme"));
        Assert.False(store.Contains("missing"));
    }

    [Fact]
    public void Enums_SerializeAsStrings()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<WithEnum>().Settings.Mood = Mood.Excited;
        store.Save();
        Assert.Contains("\"Excited\"", File.ReadAllText(path));
    }

    [Fact]
    public void CorruptFile_FallsBackToDefaults_NoThrow()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, "{ this is not json ");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.Equal("", store.Section<Prefs>().Settings.Name);   // defaults, no throw
    }

    [Fact]
    public void CorruptSection_DefaultsThatSection_SiblingsLoad()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"withEnum":{"mood":"Nope"},"prefs":{"name":"ok","count":5}}""");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.Equal(Mood.Calm, store.Section<WithEnum>().Settings.Mood); // bad enum -> default
        Assert.Equal("ok", store.Section<Prefs>().Settings.Name);          // sibling fine
    }

    [Fact]
    public void SectionView_Save_WritesWholeDocument()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<Prefs>().Settings.Name = "p";
        store.Section<Other>().Settings.Flag = true;
        store.Section<Prefs>().Save();   // saving via one view persists both

        var reloaded = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.Equal("p", reloaded.Section<Prefs>().Settings.Name);
        Assert.True(reloaded.Section<Other>().Settings.Flag);
    }

    [Fact]
    public void Marshal_RoutesTheWrite()
    {
        var ran = false;
        var path = PathFor("settings.json");
        var store = new SettingsStore(new SettingsOptions
        {
            FilePath = path,
            Marshal = action => { ran = true; action(); },
        });
        store.Section<Prefs>().Settings.Name = "z";
        store.Save();
        Assert.True(ran);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void SaveFailure_IsLoggedAndSwallowed()
    {
        // Make the parent path a FILE so Directory.CreateDirectory throws IOException.
        var blocker = PathFor("blocker");
        File.WriteAllText(blocker, "x");
        var logger = new RecordingLogger();
        var store = new SettingsStore(new SettingsOptions { FilePath = Path.Combine(blocker, "settings.json") }, logger);
        store.Section<Prefs>().Settings.Name = "y";

        store.Save();   // must not throw
        Assert.NotEmpty(logger.Warnings);
    }

    [Fact]
    public void MissingFile_IsNotCreatedOnLoad()
    {
        var path = PathFor("settings.json");
        _ = new SettingsStore(new SettingsOptions { FilePath = path }).Contains("anything");
        Assert.False(File.Exists(path));   // lazy: no eager write
    }

    [Fact]
    public void ConcurrentSaves_DoNotProduceTornFile()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        store.Section<Prefs>().Settings.Name = "concurrent";

        Parallel.For(0, 20, _ => store.Save());   // semaphore serializes writes

        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.Equal("concurrent", (string)json["prefs"]!["name"]!);
    }
}
```

- [ ] **Step 2: Run the tests to confirm they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SettingsStoreTests"`
Expected: FAIL — `SettingsStore`/`SettingsOptions` do not exist (compile error).

- [ ] **Step 3: Create `SettingsOptions`**

Create `src/Darkraise/Settings/SettingsOptions.cs`:

```csharp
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
```

- [ ] **Step 4: Create `SettingsStore`**

Create `src/Darkraise/Settings/SettingsStore.cs`:

```csharp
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
        if (_views.TryGetValue(key, out var existing))
        {
            return (IApplicationSettings<T>)existing;
        }

        var view = new SectionView<T>(this, key, Materialize<T>(key));
        _views[key] = view;
        return view;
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
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _logger?.Warning($"Settings file unreadable ({_resolvedPath}); using defaults.", ex);
            _document = new JsonObject();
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
            foreach (var view in _views.Values)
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

    private sealed class SectionView<T>(SettingsStore store, string key, T instance)
        : IApplicationSettings<T>, ISectionView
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
```

- [ ] **Step 5: Run the tests to confirm they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SettingsStoreTests"`
Expected: PASS (all tests).

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise/Settings/SettingsOptions.cs src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Tests/Settings/SettingsStoreTests.cs
git add src/Darkraise/Settings/SettingsOptions.cs src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Tests/Settings/SettingsStoreTests.cs
git commit -m "feat(settings): single-file multi-section SettingsStore"
```

---

### Task 2: `SettingsRegistration` (DI extensions)

Implements spec §6.

**Files:**
- Create: `src/Darkraise/Settings/SettingsRegistration.cs`
- Test: `tests/Darkraise.Tests/Settings/SettingsRegistrationTests.cs`

**Interfaces:**
- Consumes: `IServiceRegistry` (`IsRegistered`, `RegisterInstance`, `AddSingleton<TService>(Func<IServiceResolver,TService>)`); `IServiceResolver.GetService<T>()` / `GetRequiredService<T>()`; `ISimpleLoggerFactory.CreateLogger(string)`; `SettingsStore`/`SettingsOptions` (Task 1).
- Produces: `AddSettings(this IServiceRegistry, Action<SettingsOptions>? configure = null)` and `AddSettingsSection<T>(this IServiceRegistry, string? name = null) where T : class, new()`.

- [ ] **Step 1: Write the test file**

Create `tests/Darkraise.Tests/Settings/SettingsRegistrationTests.cs`:

```csharp
using Darkraise.DependencyInjection;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsRegistrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drreg_" + Guid.NewGuid().ToString("N"));

    public SettingsRegistrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private sealed class AppPrefs
    {
        public string Theme { get; set; } = "dark";
    }

    [Fact]
    public void AddSettingsSection_ResolvesTypedView()
    {
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = Path.Combine(_dir, "s.json"));
        container.AddSettingsSection<AppPrefs>();

        var view = container.GetRequiredService<IApplicationSettings<AppPrefs>>();
        Assert.NotNull(view);
        Assert.Equal("dark", view.Settings.Theme);
    }

    [Fact]
    public void AllSections_ShareOneStoreInstance()
    {
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = Path.Combine(_dir, "s.json"));
        Assert.Same(
            container.GetRequiredService<SettingsStore>(),
            container.GetRequiredService<SettingsStore>());
    }

    [Fact]
    public void AddSettings_IsIdempotent_FirstConfigureWins()
    {
        var first = Path.Combine(_dir, "first.json");
        var container = new ServiceContainer();
        container.AddSettings(o => o.FilePath = first);
        container.AddSettings(o => o.FilePath = Path.Combine(_dir, "second.json"));

        Assert.Equal(first, container.GetRequiredService<SettingsOptions>().FilePath);
    }

    [Fact]
    public void Section_PersistsToConfiguredPath()
    {
        var path = Path.Combine(_dir, "s.json");
        var container = new ServiceContainer();
        container.AddSettingsSection<AppPrefs>();
        container.GetRequiredService<SettingsOptions>().FilePath = path; // before first materialization
        var view = container.GetRequiredService<IApplicationSettings<AppPrefs>>();
        view.Settings.Theme = "light";
        view.Save();

        Assert.True(File.Exists(path));
        Assert.Contains("light", File.ReadAllText(path));
    }
}
```

- [ ] **Step 2: Run the tests to confirm they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SettingsRegistrationTests"`
Expected: FAIL — `AddSettings`/`AddSettingsSection` do not exist.

- [ ] **Step 3: Create `SettingsRegistration`**

Create `src/Darkraise/Settings/SettingsRegistration.cs`:

```csharp
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Settings;

/// <summary>
/// DI registration for the single-file settings store and its typed sections.
/// </summary>
public static class SettingsRegistration
{
    /// <summary>Idempotently registers <see cref="SettingsOptions"/> and the singleton <see cref="SettingsStore"/>.</summary>
    public static IServiceRegistry AddSettings(this IServiceRegistry registry, Action<SettingsOptions>? configure = null)
    {
        if (!registry.IsRegistered(typeof(SettingsOptions)))
        {
            var options = new SettingsOptions();
            configure?.Invoke(options);
            registry.RegisterInstance(typeof(SettingsOptions), options);
        }

        if (!registry.IsRegistered(typeof(SettingsStore)))
        {
            registry.AddSingleton(r => new SettingsStore(
                r.GetService<SettingsOptions>(),
                r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Settings")));
        }

        return registry;
    }

    /// <summary>Ensures the store, then registers <see cref="IApplicationSettings{T}"/> as a shared-file section view.</summary>
    public static IServiceRegistry AddSettingsSection<T>(this IServiceRegistry registry, string? name = null)
        where T : class, new()
    {
        registry.AddSettings();
        if (!registry.IsRegistered(typeof(IApplicationSettings<T>)))
        {
            registry.AddSingleton<IApplicationSettings<T>>(
                r => r.GetRequiredService<SettingsStore>().Section<T>(name));
        }

        return registry;
    }
}
```

- [ ] **Step 4: Run the tests to confirm they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SettingsRegistrationTests"`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise/Settings/SettingsRegistration.cs tests/Darkraise.Tests/Settings/SettingsRegistrationTests.cs
git add src/Darkraise/Settings/SettingsRegistration.cs tests/Darkraise.Tests/Settings/SettingsRegistrationTests.cs
git commit -m "feat(settings): AddSettings/AddSettingsSection DI extensions"
```

---

### Task 3: `ThemeState` DTO (Win32UI)

Implements spec §7.

**Files:**
- Create: `src/Darkraise.Win32UI/Theming/ThemeState.cs`
- Test: `tests/Darkraise.Tests/Win32UI/ThemeStateTests.cs`

**Interfaces:**
- Consumes: enums `ThemeMode`, `ThemePreset`, `AccentPreset`, `SurfacePalette`, `Radius`, `BackgroundStyle`, `AppTheme` (`Darkraise.Win32UI.Theming`); `ApplicationConfiguration` (`Darkraise.Win32UI.Application`, props `Theme`/`Accent`/`Surface`/`Radius`/`BackgroundStyle`/`WindowBorderIntensity`/`AccentTitleBar`).
- Produces: `ThemeState` with the eight axis properties (`Mode`, `Preset`, `Accent`, `Surface`, `Radius`, `BackgroundStyle`, `WindowBorderIntensity`, `AccentTitleBar`), `void CopyFrom(ThemeState other)`, and `static ThemeState FromConfiguration(ApplicationConfiguration config)`.

- [ ] **Step 1: Write the test file**

Create `tests/Darkraise.Tests/Win32UI/ThemeStateTests.cs`:

```csharp
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

public class ThemeStateTests
{
    [Fact]
    public void CopyFrom_CopiesAllEightAxes()
    {
        var source = new ThemeState
        {
            Mode = ThemeMode.Light,
            Preset = ThemePreset.Glass,
            Accent = AccentPreset.Emerald,
            Surface = SurfacePalette.Slate,
            Radius = Radius.Pill,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 3,
            AccentTitleBar = true,
        };
        var target = new ThemeState();

        target.CopyFrom(source);

        Assert.Equal(ThemeMode.Light, target.Mode);
        Assert.Equal(ThemePreset.Glass, target.Preset);
        Assert.Equal(AccentPreset.Emerald, target.Accent);
        Assert.Equal(SurfacePalette.Slate, target.Surface);
        Assert.Equal(Radius.Pill, target.Radius);
        Assert.Equal(BackgroundStyle.Gradient, target.BackgroundStyle);
        Assert.Equal(3, target.WindowBorderIntensity);
        Assert.True(target.AccentTitleBar);
    }

    [Theory]
    [InlineData(AppTheme.Dark, ThemeMode.Dark)]
    [InlineData(AppTheme.Light, ThemeMode.Light)]
    public void FromConfiguration_ProjectsModeFromTheme(AppTheme theme, ThemeMode expected)
    {
        var config = new ApplicationConfiguration { Theme = theme };
        Assert.Equal(expected, ThemeState.FromConfiguration(config).Mode);
    }

    [Fact]
    public void FromConfiguration_CopiesRemainingAxes()
    {
        var config = new ApplicationConfiguration
        {
            Theme = AppTheme.Light,
            Accent = AccentPreset.Rose,
            Surface = SurfacePalette.Ocean,
            Radius = Radius.Sharp,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 4,
            AccentTitleBar = true,
        };

        var state = ThemeState.FromConfiguration(config);

        Assert.Equal(ThemePreset.Default, state.Preset);   // config has no Preset
        Assert.Equal(AccentPreset.Rose, state.Accent);
        Assert.Equal(SurfacePalette.Ocean, state.Surface);
        Assert.Equal(Radius.Sharp, state.Radius);
        Assert.Equal(BackgroundStyle.Gradient, state.BackgroundStyle);
        Assert.Equal(4, state.WindowBorderIntensity);
        Assert.True(state.AccentTitleBar);
    }
}
```

- [ ] **Step 2: Run the tests to confirm they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemeStateTests"`
Expected: FAIL — `ThemeState` does not exist.

- [ ] **Step 3: Create `ThemeState`**

Create `src/Darkraise.Win32UI/Theming/ThemeState.cs`:

```csharp
using Darkraise.Win32UI.Application;

namespace Darkraise.Win32UI.Theming;

/// <summary>
/// The persisted theme state — the eight enum/scalar axes only. Stores <see cref="Mode"/> (not the
/// derived <c>Theme</c>) so a "follow system" choice survives. Custom accent/surface and the surface
/// recipe are deferred (see spec §12).
/// </summary>
public sealed class ThemeState
{
    public ThemeMode Mode { get; set; } = ThemeMode.Dark;
    public ThemePreset Preset { get; set; } = ThemePreset.Default;
    public AccentPreset Accent { get; set; } = AccentPreset.Blue;
    public SurfacePalette Surface { get; set; } = SurfacePalette.Neutral;
    public Radius Radius { get; set; } = Radius.Rounded;
    public BackgroundStyle BackgroundStyle { get; set; } = BackgroundStyle.Solid;
    public int WindowBorderIntensity { get; set; } = 2;
    public bool AccentTitleBar { get; set; }

    /// <summary>Copy the eight axes from <paramref name="other"/> into this instance (in place).</summary>
    public void CopyFrom(ThemeState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Mode = other.Mode;
        Preset = other.Preset;
        Accent = other.Accent;
        Surface = other.Surface;
        Radius = other.Radius;
        BackgroundStyle = other.BackgroundStyle;
        WindowBorderIntensity = other.WindowBorderIntensity;
        AccentTitleBar = other.AccentTitleBar;
    }

    /// <summary>Project an <see cref="ApplicationConfiguration"/> onto a ThemeState (first run / no saved file).</summary>
    public static ThemeState FromConfiguration(ApplicationConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new ThemeState
        {
            Mode = config.Theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light,
            Preset = ThemePreset.Default,
            Accent = config.Accent,
            Surface = config.Surface,
            Radius = config.Radius,
            BackgroundStyle = config.BackgroundStyle,
            WindowBorderIntensity = config.WindowBorderIntensity,
            AccentTitleBar = config.AccentTitleBar,
        };
    }
}
```

- [ ] **Step 4: Run the tests to confirm they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemeStateTests"`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Theming/ThemeState.cs tests/Darkraise.Tests/Win32UI/ThemeStateTests.cs
git add src/Darkraise.Win32UI/Theming/ThemeState.cs tests/Darkraise.Tests/Win32UI/ThemeStateTests.cs
git commit -m "feat(win32ui): ThemeState DTO with CopyFrom/FromConfiguration"
```

---

### Task 4: `ThemeManager.CaptureState` + `Apply` (Win32UI)

Implements spec §8. Closes the round-trip gaps (`Initialize` ignores `Mode`/`Preset`; no full-state getter), clamps `WindowBorderIntensity` and a `Custom` surface.

**Files:**
- Modify: `src/Darkraise.Win32UI/Theming/ThemeManager.cs` (add two methods after `Initialize`, near line 63)
- Test: `tests/Darkraise.Tests/Win32UI/ThemePersistenceTests.cs`

**Interfaces:**
- Consumes: existing `ThemeManager` static getters (`Mode`, `Preset`, `Accent`, `Surface`, `RadiusAxis`, `BackgroundStyle`, `WindowBorderIntensity`, `AccentTitleBar`, `Theme`), `DetectSystemTheme()`, `Presets.For(...)`, `RebuildTokens()`, `TokensChanged`, private fields `_customAccentBase/_customAccentForeground/_customSurface`; `ThemeState` (Task 3); `GetSurfaceTokens` (public).
- Produces: `static ThemeState CaptureState()` and `[SupportedOSPlatform("windows")] static void Apply(ThemeState state, bool notify = false)`.

- [ ] **Step 1: Write the test file**

Create `tests/Darkraise.Tests/Win32UI/ThemePersistenceTests.cs`:

```csharp
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class ThemePersistenceTests
{
    public ThemePersistenceTests() => ThemeManager.Initialize();

    [Fact]
    public void Apply_Then_CaptureState_RoundTripsAllAxes()
    {
        var state = new ThemeState
        {
            Mode = ThemeMode.Light,
            Preset = ThemePreset.Glass,
            Accent = AccentPreset.Emerald,
            Surface = SurfacePalette.Slate,
            Radius = Radius.Pill,
            BackgroundStyle = BackgroundStyle.Gradient,
            WindowBorderIntensity = 3,
            AccentTitleBar = true,
        };
        try
        {
            ThemeManager.Apply(state);
            var captured = ThemeManager.CaptureState();

            Assert.Equal(ThemeMode.Light, captured.Mode);
            Assert.Equal(ThemePreset.Glass, captured.Preset);
            Assert.Equal(AccentPreset.Emerald, captured.Accent);
            Assert.Equal(SurfacePalette.Slate, captured.Surface);
            Assert.Equal(Radius.Pill, captured.Radius);
            Assert.Equal(BackgroundStyle.Gradient, captured.BackgroundStyle);
            Assert.Equal(3, captured.WindowBorderIntensity);
            Assert.True(captured.AccentTitleBar);
        }
        finally { ThemeManager.Initialize(); }
    }

    [Fact]
    public void Apply_DoesNotFireTokensChanged_WhenNotNotifying()
    {
        var fired = false;
        void Handler() => fired = true;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light });
            Assert.False(fired);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Apply_ClampsWindowBorderIntensity()
    {
        try
        {
            ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Dark, WindowBorderIntensity = 99 });
            Assert.Equal(4, ThemeManager.CaptureState().WindowBorderIntensity);
        }
        finally { ThemeManager.Initialize(); }
    }

    [Fact]
    public void CaptureState_ClampsCustomSurface()
    {
        try
        {
            var tokens = ThemeManager.GetSurfaceTokens(AppTheme.Dark, SurfacePalette.Slate);
            ThemeManager.SetSurface(tokens);                          // sets Surface == Custom
            Assert.Equal(SurfacePalette.Custom, ThemeManager.Surface);
            Assert.NotEqual(SurfacePalette.Custom, ThemeManager.CaptureState().Surface);
        }
        finally { ThemeManager.Initialize(); }
    }
}
```

- [ ] **Step 2: Run the tests to confirm they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemePersistenceTests"`
Expected: FAIL — `CaptureState`/`Apply` do not exist.

- [ ] **Step 3: Add the two methods to `ThemeManager`**

In `src/Darkraise.Win32UI/Theming/ThemeManager.cs`, insert these two methods immediately after the `Initialize(...)` method's closing brace (after line 63, before `SetPreset`):

```csharp
    /// <summary>Read the eight persistable axes into a fresh <see cref="ThemeState"/>. Clamps a Custom
    /// surface to Neutral (custom surface tokens are not persistable).</summary>
    public static ThemeState CaptureState() =>
        new()
        {
            Mode = Mode,
            Preset = Preset,
            Accent = Accent,
            Surface = Surface == SurfacePalette.Custom ? SurfacePalette.Neutral : Surface,
            Radius = RadiusAxis,
            BackgroundStyle = BackgroundStyle,
            WindowBorderIntensity = WindowBorderIntensity,
            AccentTitleBar = AccentTitleBar,
        };

    /// <summary>Apply a persisted <see cref="ThemeState"/> to all eight axes in one shot. Mirrors
    /// <see cref="Initialize"/> (sets Style from the preset, clears custom overrides, clamps intensity),
    /// resolves <see cref="ThemeMode.System"/> to the OS theme, and rebuilds tokens. Raises
    /// <see cref="TokensChanged"/> only when <paramref name="notify"/> is true.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Apply(ThemeState state, bool notify = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        Mode = state.Mode;
        Theme = state.Mode switch
        {
            ThemeMode.Light => AppTheme.Light,
            ThemeMode.Dark => AppTheme.Dark,
            _ => DetectSystemTheme(),
        };
        Preset = state.Preset;
        Style = Presets.For(state.Preset).Surface;
        Accent = state.Accent;
        Surface = state.Surface;
        RadiusAxis = state.Radius;
        BackgroundStyle = state.BackgroundStyle;
        WindowBorderIntensity = Math.Clamp(state.WindowBorderIntensity, 1, 4);
        AccentTitleBar = state.AccentTitleBar;
        _customAccentBase = null;
        _customAccentForeground = null;
        _customSurface = null;
        RebuildTokens();
        if (notify)
        {
            TokensChanged?.Invoke();
        }
    }
```

- [ ] **Step 4: Run the tests to confirm they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemePersistenceTests"`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Theming/ThemeManager.cs tests/Darkraise.Tests/Win32UI/ThemePersistenceTests.cs
git add src/Darkraise.Win32UI/Theming/ThemeManager.cs tests/Darkraise.Tests/Win32UI/ThemePersistenceTests.cs
git commit -m "feat(win32ui): ThemeManager.CaptureState/Apply with clamps"
```

---

### Task 5: Bootstrap wiring (`ApplicationConfiguration`, `ThemeBootstrap`, `DarkraiseApplication`)

Implements spec §9. The pure decision logic goes in a testable `ThemeBootstrap` helper; the non-testable message-loop wiring goes in `DarkraiseApplication.Run()`.

**Files:**
- Modify: `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs` (add two properties)
- Create: `src/Darkraise.Win32UI/Application/ThemeBootstrap.cs`
- Modify: `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs` (usings, fields, theme-init block, `OnThemeChanged`, teardown)
- Test: `tests/Darkraise.Tests/Win32UI/ThemeBootstrapTests.cs`

**Interfaces:**
- Consumes: `SettingsStore`/`SettingsOptions`/`IApplicationSettings<T>` (Tasks 1–2), `ThemeState` (Task 3), `ThemeManager.Apply/CaptureState` (Task 4), `MessageLoop.Invoke`, `DebounceDispatcher`, `ApplicationConfiguration`.
- Produces:
  - `ApplicationConfiguration.PersistTheme : bool` and `.SettingsFilePath : string?`.
  - `ThemeBootstrap.ResolveStartupTheme(SettingsStore, IApplicationSettings<ThemeState>, ApplicationConfiguration) : ThemeState`.
  - `ThemeBootstrap.ApplyStartupTheme(...)` (windows-attributed) and `ThemeBootstrap.CaptureInto(IApplicationSettings<ThemeState>)`.

- [ ] **Step 1: Write the test file (pure helpers only)**

Create `tests/Darkraise.Tests/Win32UI/ThemeBootstrapTests.cs`:

```csharp
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public sealed class ThemeBootstrapTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drboot_" + Guid.NewGuid().ToString("N"));

    public ThemeBootstrapTests()
    {
        Directory.CreateDirectory(_dir);
        ThemeManager.Initialize();
    }

    public void Dispose()
    {
        ThemeManager.Initialize();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void ResolveStartupTheme_NoSavedFile_UsesConfiguration()
    {
        var store = new SettingsStore(new SettingsOptions { FilePath = Path.Combine(_dir, "settings.json") });
        var section = store.Section<ThemeState>("theme");
        var config = new ApplicationConfiguration { Theme = AppTheme.Light, Accent = AccentPreset.Rose };

        var resolved = ThemeBootstrap.ResolveStartupTheme(store, section, config);

        Assert.Equal(ThemeMode.Light, resolved.Mode);   // from config.Theme
        Assert.Equal(AccentPreset.Rose, resolved.Accent);
    }

    [Fact]
    public void ResolveStartupTheme_WithSavedTheme_UsesPersistedSection()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"theme":{"mode":"Dark","accent":"Emerald"}}""");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        var section = store.Section<ThemeState>("theme");
        var config = new ApplicationConfiguration { Theme = AppTheme.Light, Accent = AccentPreset.Rose };

        var resolved = ThemeBootstrap.ResolveStartupTheme(store, section, config);

        Assert.Equal(AccentPreset.Emerald, resolved.Accent);   // persisted wins over config
    }

    [Fact]
    public void CaptureInto_CopiesCurrentThemeIntoSection_InPlace()
    {
        var store = new SettingsStore(new SettingsOptions { FilePath = Path.Combine(_dir, "settings.json") });
        var section = store.Section<ThemeState>("theme");
        var before = section.Settings;   // identity must be preserved (get-only)

        ThemeManager.Apply(new ThemeState { Mode = ThemeMode.Light, Accent = AccentPreset.Teal });
        ThemeBootstrap.CaptureInto(section);

        Assert.Same(before, section.Settings);                 // mutated in place, not reassigned
        Assert.Equal(AccentPreset.Teal, section.Settings.Accent);
        Assert.Equal(ThemeMode.Light, section.Settings.Mode);
    }
}
```

- [ ] **Step 2: Run the tests to confirm they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemeBootstrapTests"`
Expected: FAIL — `ThemeBootstrap` and the config properties do not exist.

- [ ] **Step 3: Add `ApplicationConfiguration` properties**

In `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs`, add inside the class (after `AccentTitleBar`, before `SingleInstance`):

```csharp
    /// <summary>When true, the configured theme persists to (and loads from) a settings file across restarts.</summary>
    public bool PersistTheme { get; set; }

    /// <summary>Optional settings file path. Null = next to the executable (AppContext.BaseDirectory/settings.json).</summary>
    public string? SettingsFilePath { get; set; }
```

- [ ] **Step 4: Create `ThemeBootstrap`**

Create `src/Darkraise.Win32UI/Application/ThemeBootstrap.cs`:

```csharp
using System.Runtime.Versioning;
using Darkraise.Settings;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Application;

/// <summary>
/// Pure helpers for theme persistence bootstrap, factored out of <see cref="DarkraiseApplication"/>
/// so the load/capture logic is unit-testable without a message loop.
/// </summary>
public static class ThemeBootstrap
{
    /// <summary>The persisted theme if the file has one; otherwise a state projected from configuration.</summary>
    public static ThemeState ResolveStartupTheme(
        SettingsStore store,
        IApplicationSettings<ThemeState> themeSection,
        ApplicationConfiguration config) =>
        store.Contains("theme") ? themeSection.Settings : ThemeState.FromConfiguration(config);

    /// <summary>Resolve and apply the startup theme. Windows-only because it resolves System mode via the OS.</summary>
    [SupportedOSPlatform("windows")]
    public static void ApplyStartupTheme(
        SettingsStore store,
        IApplicationSettings<ThemeState> themeSection,
        ApplicationConfiguration config) =>
        ThemeManager.Apply(ResolveStartupTheme(store, themeSection, config));

    /// <summary>Copy the live theme into the section instance IN PLACE (its <c>Settings</c> is get-only).</summary>
    public static void CaptureInto(IApplicationSettings<ThemeState> themeSection) =>
        themeSection.Settings.CopyFrom(ThemeManager.CaptureState());
}
```

- [ ] **Step 5: Run the helper tests to confirm they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ThemeBootstrapTests"`
Expected: PASS.

- [ ] **Step 6: Wire `DarkraiseApplication`**

In `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`:

(a) Add `using Darkraise.Settings;` to the using block (after `using Darkraise.Mvvm;`).

(b) Add fields right after `public ServiceContainer Container { get; private set; } = null!;` (line 14):

```csharp
    private SettingsStore? _settingsStore;
    private IApplicationSettings<ThemeState>? _themeSection;
    private DebounceDispatcher? _themeSaveDebounce;
    private CancellationTokenSource? _themeSaveCts;
```

No new `using` is needed for these: `DebounceDispatcher` is in the root `Darkraise` namespace, which is an enclosing namespace of `Darkraise.Win32UI.Application`, so it resolves unqualified; `CancellationTokenSource` comes from the implicit `System.Threading`. (`SettingsStore`/`IApplicationSettings<T>` come from the `using Darkraise.Settings;` added in (a); `ThemeState` from the existing `using Darkraise.Win32UI.Theming;`.)

(c) Replace the theme-init block (current lines 42–55, from the `// Initialize theming` comment through `Core.NativeMethods.FlushMenuThemes();`) with:

```csharp
        // Initialize theming — persisted if the app opted in, else seeded from configuration.
        if (config.PersistTheme)
        {
            if (!Container.IsRegistered(typeof(SettingsStore)))
            {
                Container.AddSettings(o =>
                {
                    if (config.SettingsFilePath is not null)
                        o.FilePath = config.SettingsFilePath;
                    o.Marshal = MessageLoop.Invoke;
                });
            }
            else
            {
                var opts = Container.GetRequiredService<SettingsOptions>();
                if (config.SettingsFilePath is not null)
                    opts.FilePath = config.SettingsFilePath;
                opts.Marshal ??= MessageLoop.Invoke;
            }

            _settingsStore = Container.GetRequiredService<SettingsStore>();
            _themeSection = _settingsStore.Section<ThemeState>("theme");
            ThemeBootstrap.ApplyStartupTheme(_settingsStore, _themeSection, config);

            _themeSaveDebounce = new DebounceDispatcher(300);
            _themeSaveCts = new CancellationTokenSource();
            ThemeManager.TokensChanged += OnThemeChanged;
        }
        else
        {
            ThemeManager.Initialize(
                config.Theme,
                config.Accent,
                config.Surface,
                config.Radius,
                config.BackgroundStyle,
                windowBorderIntensity: config.WindowBorderIntensity,
                accentTitleBar: config.AccentTitleBar
            );
        }

        // Set dark/light mode for common controls based on the EFFECTIVE theme (not config.Theme,
        // which can differ from a persisted or System-resolved theme).
        Core.NativeMethods.SetPreferredAppMode(ThemeManager.Theme == AppTheme.Dark ? 2 : 3); // 2=ForceDark, 3=ForceLight
        Core.NativeMethods.FlushMenuThemes();
```

(d) Replace the cleanup block (current lines 71–78, from `// Run message loop` through `D2DFactoryManager.Shutdown();`) with:

```csharp
        // Run message loop (blocks until WM_QUIT)
        MessageLoop.Run();

        // Persistence teardown — framework-controlled (NOT in the overridable OnExit, which a
        // subclass could override without calling base).
        if (_settingsStore is not null)
        {
            ThemeManager.TokensChanged -= OnThemeChanged;
            _themeSaveCts?.Cancel();
            _settingsStore.Save();
        }

        // Cleanup
        OnExit();
        Container.Dispose();

        D2DFactoryManager.Shutdown();
```

(e) Add the handler method right before `protected abstract void ConfigureServices(...)` (near line 81):

```csharp
    private void OnThemeChanged()
    {
        if (_themeSection is null || _themeSaveDebounce is null || _settingsStore is null)
            return;

        // (1) Keep the cached section current, synchronously on the UI thread.
        ThemeBootstrap.CaptureInto(_themeSection);

        // (2) Debounced save. The store self-marshals serialize+write onto the UI thread.
        _themeSaveDebounce.Debounce(() => _settingsStore.Save(), _themeSaveCts!.Token);
    }
```

- [ ] **Step 7: Build the whole solution (catches the integration + CA1416 expectations)**

Run: `dotnet build "Darkraise Framework.slnx"`
Expected: Build succeeded, 0 errors. (Warnings tolerated, including a CA1416 at the `ThemeBootstrap.ApplyStartupTheme` call site in `Run()` — consistent with the repo's existing CA1416 warnings.)

- [ ] **Step 8: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: PASS (no regressions; all new tests green).

- [ ] **Step 9: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs src/Darkraise.Win32UI/Application/ThemeBootstrap.cs src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Tests/Win32UI/ThemeBootstrapTests.cs
git add src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs src/Darkraise.Win32UI/Application/ThemeBootstrap.cs src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Tests/Win32UI/ThemeBootstrapTests.cs
git commit -m "feat(win32ui): opt-in theme persistence bootstrap wiring"
```

---

### Task 6: Demo opt-in + end-to-end verification

Implements spec §17 steps 4–5. Confirms persistence works in a real app.

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/App.cs` (set `config.PersistTheme = true`)

**Interfaces:**
- Consumes: everything from Tasks 1–5.

- [ ] **Step 1: Enable persistence in the demo**

In `samples/Darkraise.Win32UIDemo/App.cs`, inside the `Configure(ApplicationConfiguration config)` override, add (after the existing `config.Surface = ...;` line):

```csharp
        config.PersistTheme = true;
```

- [ ] **Step 2: Build the demo**

Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Manual end-to-end verification**

This step cannot be unit-tested (needs a real window + message loop). Run the demo, change the theme, and confirm it persists:

```bash
dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
```

1. In the running app, open the theme settings and change an axis (e.g., switch Mode to Light and Accent to Emerald).
2. Close the app normally.
3. Confirm a `settings.json` appeared next to the demo executable (e.g. `samples/Darkraise.Win32UIDemo/bin/Debug/net10.0/settings.json`) containing a `"theme"` block with `"mode": "Light"` and `"accent": "Emerald"`.
4. Re-run the app and confirm it opens with Light/Emerald (the persisted theme), not the configured Dark/Blue defaults.

If any step fails, the integration is broken — stop and diagnose (do not mark complete). Report the actual `settings.json` contents observed.

- [ ] **Step 4: Final format + full build + full test**

```bash
csharpier format samples/Darkraise.Win32UIDemo/App.cs
```

Run: `dotnet build "Darkraise Framework.slnx"` → Expected: 0 errors.
Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` → Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/App.cs
git commit -m "feat(win32ui): enable theme persistence in the demo app"
```

---

## Self-Review (plan author)

**1. Spec coverage:**
- §5 SettingsStore (lazy load, isolated materialization, whole-file save + unknown-section preservation, self-marshal, self-log, get-only section view, string-enum options) → Task 1. ✓
- §6 registration (`AddSettings`/`AddSettingsSection`, IsRegistered guard, shared store, factory logger) → Task 2. ✓
- §7 `ThemeState` (`BackgroundStyle` name, `CopyFrom`, `FromConfiguration` explicit Mode projection) → Task 3. ✓
- §8 `CaptureState`/`Apply` (Style-from-preset, custom-field clear, `WindowBorderIntensity` clamp, `Surface==Custom` clamp, `notify:false`, `[SupportedOSPlatform]`) → Task 4. ✓
- §9 bootstrap (config flags, fields, FilePath+Marshal at registration with the already-registered fallback, `ApplyStartupTheme` before first window, effective-theme common-control mode, `OnThemeChanged` in-place `CopyFrom` + debounce, teardown in `Run()` not `OnExit`, debounce CTS) → Task 5. ✓
- §11 error handling (corrupt file/section, save-failure log+swallow, clamp) → Tasks 1 & 4 tests. ✓
- §12 deferrals (custom surface clamp) → Task 4. ✓
- §16 testing matrix → Tasks 1–5 test files. ✓
- §17 build sequence → Tasks 1–6. ✓
- Not separately implemented (intentional, per spec): source-gen JSON context (§13 future), live OS-follow (§2 non-goal).

**2. Placeholder scan:** No TBD/TODO/"add error handling"/"similar to Task N". Every code step shows complete code; every run step shows the command and expected result. ✓

**3. Type consistency:** `SettingsStore`/`SettingsOptions`/`Section<T>`/`Contains`/`Save` signatures match across Tasks 1, 2, 5. `ThemeState` axis names (`BackgroundStyle`, not `Background`) consistent across Tasks 3, 4, 5 and the §14 JSON (`backgroundStyle`). `ThemeBootstrap.ResolveStartupTheme`/`ApplyStartupTheme`/`CaptureInto` signatures match between Task 5 definition and its tests. `IApplicationSettings<T>.Settings` treated as get-only everywhere (mutate-in-place / `CopyFrom`). ✓

**4. Round-2 grounding (verified against source):** demo edit anchor (`config.Surface` at `App.cs:16`) confirmed; `[Collection("ThemeManager")]` needs no `CollectionDefinition` (existing `ThemeManagerTests` uses the bare attribute), so the new theme test classes join the same serialized collection; `DebounceDispatcher` resolves via the enclosing `Darkraise` namespace (note added to Task 5). Two fixes applied: added the `ConcurrentSaves_DoNotProduceTornFile` test to Task 1 (spec §16 had claimed-but-missing coverage), and renamed the store's private `Run` → `Dispatch` to avoid confusion with `DarkraiseApplication.Run`. Note: the store uses `System.Text.Json.Nodes` APIs (`JsonNode.Parse`, `SerializeToNode`, `JsonObject.ToJsonString`, `JsonNode.Deserialize<T>`) — standard BCL on net10.0, but new to this repo (which previously used only string-based `JsonSerializer.Deserialize`); the first `dotnet build` in Task 1 Step 5 is the compile gate.

## Execution Handoff

(See the skill's handoff options after the plan is reviewed.)
