# Win32UI Settings Persistence — Theme Now, App Config Later

**Status:** Design — awaiting review
**Date:** 2026-06-25
**Author:** Darkraise

## 1. Summary

Add opt-in persistence for the Win32UI theme so that changes made through the
`ThemeSettings` control survive application restarts, built on a small,
reusable settings core that is explicitly designed to host arbitrary
application configuration later.

The design has two layers, separated by concern:

- A **generic, UI-agnostic settings store** (core `Darkraise.Settings`) that
  owns exactly one JSON file but holds many independent, strongly-typed
  *sections*. Each section is exposed through the existing
  `IApplicationSettings<T>` contract, so consumers inject
  `IApplicationSettings<MySettings>` as usual.
- A **theme glue layer** (`Darkraise.Win32UI`) that defines the persisted
  `ThemeState`, adds two small `ThemeManager` methods to close its round-trip
  gaps, and wires automatic load-on-startup / save-on-change behind a single
  opt-in flag.

The `ThemeSettings` control requires no changes — it already drives
`ThemeManager`, so persistence is transparent.

## 2. Goals and non-goals

### Goals

- Theme changes made at runtime persist across restarts when the consumer
  opts in.
- One JSON file holds the theme and any number of consumer config sections,
  each strongly typed and independently registered.
- Off by default — existing apps gain nothing on disk unless they ask for it.
- Zero theme-persistence code in the consuming app (just one flag).
- A clean, reusable seam for general app config (window placement, recent
  files, user preferences) added incrementally.

### Non-goals (deferred, see §12)

- Persisting custom-`Color` accents, custom `SurfaceTokens`, or the
  `SurfaceStyle` recipe.
- Live cross-process config sync, file watching, or hot reload.
- A settings-editing UI beyond the existing `ThemeSettings` control.
- Source-generated JSON contexts / full NativeAOT trim-safety for arbitrary
  consumer sections (the framework's own theme path can adopt one later).

## 3. Constraints and decisions

These were settled during brainstorming and a subsequent self-review that was
grounded against the current code.

| Decision | Choice | Rationale |
|---|---|---|
| Scope | Theme persistence now, on a reusable settings core | Deliver value now without over-building a config subsystem |
| Wiring | Opt-in, fully automatic; off by default | One switch; existing apps unaffected |
| API shape | Independent typed sections via `IApplicationSettings<T>` | Modular (SRP/ISP); matches the existing primitive; theme stays framework-owned |
| On-disk shape | **One JSON file**, many named sections | Explicit user constraint |
| File location | Next to the executable (`AppContext.BaseDirectory/settings.json`), overridable | Portable-app friendly; user choice |
| Substrate | New `SettingsStore` vending `IApplicationSettings<T>` views | The one-file + typed-section combination cannot be met by the per-type `ApplicationSettings<T>` |
| Enum encoding | Strings (`JsonStringEnumConverter`) | Readable, forward-compatible files |
| Threading | All section mutation + `Save()` happen on the UI thread; theme saves marshal via `MessageLoop.BeginInvoke` | Prevents a serialize-vs-mutate data race on the shared document |

### Verified facts the design relies on

- `DebounceDispatcher.Debounce/DebounceAsync` run their callback on a
  **threadpool thread** (`Task.Run`). It coalesces timing only; it does not
  marshal to the UI thread.
- `MessageLoop` provides `BeginInvoke(Action)` (non-blocking, posts
  `WM_INVOKE`), `Invoke(Action)` (blocking), and `CheckAccess()`.
- `ServiceContainer` exposes `IsRegistered`, `TryAdd`, and `RegisterInstance`
  and has **no `Build`/freeze step**, so idempotent registration after
  `ConfigureServices` is safe.
- `DarkraiseApplication.Run()` order: `ConfigureServices` → `Configure(config)`
  → `ThemeManager.Initialize` → first window (`ShowRootView`) → `OnStarted` →
  `MessageLoop.Run` → `OnExit`.
- `ThemeManager` is a static class; every `Set*` raises `TokensChanged`;
  `Initialize` does **not** raise it and does **not** set `Mode`.
- `IApplicationSettings<T>` (core `Darkraise.Settings`) is
  `{ TSettings Settings { get; } void Save(); Task SaveAsync(CancellationToken); }`
  with `where TSettings : new()`.

## 4. Architecture overview

```
Consumer app
  ├─ ConfigureServices: services.AddSettingsSection<MyAppSettings>()   (optional)
  └─ Configure:         config.PersistTheme = true                    (opt-in)

Darkraise.Win32UI  (theme glue)
  ├─ ApplicationConfiguration.PersistTheme / .SettingsFilePath
  ├─ ThemeState  (the persisted DTO)
  ├─ ThemeManager.CaptureState() / .Apply(ThemeState, notify)
  └─ DarkraiseApplication.Run(): load-before-first-window + save-on-change wiring
            │ uses
            ▼
Darkraise.Settings  (core, UI-agnostic)
  ├─ SettingsStore        — one file, many sections; vends IApplicationSettings<T> views
  ├─ SettingsOptions      — file path
  ├─ SettingsRegistration — AddSettings / AddSettingsSection<T>
  └─ IApplicationSettings<T>  (reused, existing contract)
            │ persists to
            ▼
        settings.json  (next to the .exe by default)
```

The store knows nothing about theming; the theme glue knows nothing about JSON
internals.

## 5. Component: `SettingsStore` (core `Darkraise.Settings`)

A single-file, multi-section JSON store. One file, parsed into a
`System.Text.Json.Nodes.JsonObject`; each top-level property is a *section*.

### API sketch

```csharp
namespace Darkraise.Settings;

public sealed class SettingsOptions
{
    /// <summary>Null resolves to AppContext.BaseDirectory/settings.json at load time.</summary>
    public string? FilePath { get; set; }
}

public sealed class SettingsStore
{
    public SettingsStore(SettingsOptions? options = null);

    /// <summary>Get-or-create a typed view onto a named section. Key defaults to the camelCased type name.</summary>
    public IApplicationSettings<T> Section<T>(string? name = null) where T : class, new();

    /// <summary>True if the named section was present in the file as loaded.</summary>
    public bool Contains(string name);

    /// <summary>Re-serialize every materialized section and write the whole file. Caller's thread.</summary>
    public void Save();
    public Task SaveAsync(CancellationToken cancellationToken = default);
}
```

### Behavior

- **Lazy load.** The file is parsed on first `Section`/`Contains` call. A
  missing file yields an empty document (no exception, no file created).
- **Lazy, isolated materialization.** `Section<T>(name)` returns a cached view.
  On first access it deserializes that section's JSON block into a `T`; **if
  that single block is missing or fails to parse (including an unknown enum
  string), it falls back to `new T()`** and leaves other sections untouched.
  The raw bad block is preserved in the document until the next save overwrites
  it.
- **Whole-file save, section-preserving.** `Save()` walks every *materialized*
  section, re-serializes its live instance into the document under its key,
  and writes the entire `JsonObject`. Sections that were never materialized
  (foreign sections, or sections not loaded this run) are written back
  **verbatim** from their original node — they are never dropped. The directory
  is created if missing; the file is created on first save.
- **Thread-agnostic mechanism, internally serialized.** `Save`/`SaveAsync` are
  guarded by a `SemaphoreSlim(1,1)` so two saves cannot produce a torn file.
  The store does **not** marshal threads; the threading *policy* (run on the UI
  thread) is the caller's responsibility — see §9.
- **Section view semantics.** The returned `IApplicationSettings<T>`:
  - `.Settings` returns the cached `T` instance (mutate in place).
  - `.Save()` / `.SaveAsync()` delegate to the store and therefore persist the
    **whole document**, co-persisting any other materialized sections. This is
    intentional and documented: sections share a file.

### Serialization options

A store-owned `JsonSerializerOptions`:

```csharp
new JsonSerializerOptions
{
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    Converters = { new JsonStringEnumConverter() },
};
```

This is deliberately separate from `Darkraise.Constants.*` (which configure no
enum converter) and from `ApplicationSettings<T>`'s private options. Enums
serialize as readable strings; unknown strings on read are contained per
section (above).

## 6. Component: registration (core `Darkraise.Settings`)

```csharp
public static class SettingsRegistration
{
    /// <summary>Idempotently registers SettingsOptions and the singleton SettingsStore.</summary>
    public static IServiceRegistry AddSettings(
        this IServiceRegistry registry, Action<SettingsOptions>? configure = null);

    /// <summary>Ensures the store, then registers IApplicationSettings<T> as a view onto a shared-file section.</summary>
    public static IServiceRegistry AddSettingsSection<T>(
        this IServiceRegistry registry, string? name = null) where T : class, new();
}
```

- `AddSettings` registers, **behind an `IsRegistered` guard**, a
  `SettingsOptions` *instance* (after applying `configure`) and a
  `SettingsStore` singleton via the `AddSingleton(Func<IServiceResolver,T>)`
  factory overload that resolves those options. The framework's `TryAdd` helper
  is type-to-type only (`TryAdd<TService,TImplementation>`) — there is **no**
  factory/instance `TryAdd` overload — so idempotency here is an explicit
  `if (!registry.IsRegistered(typeof(T)))` check, exactly as `TryAdd` does
  internally. First registration wins; a later `AddSettings` with a different
  `configure` is ignored.
- The `SettingsOptions` is registered as a held **instance** so the bootstrap
  (§9) can resolve and mutate its `FilePath` after registration; the store
  reads `FilePath` lazily at load time, so that mutation takes effect.
- `AddSettingsSection<T>` calls `AddSettings` (idempotent), then registers
  `IApplicationSettings<T>` via `AddSingleton`'s factory overload:
  `r => r.GetRequiredService<SettingsStore>().Section<T>(name)`.
- The store singleton is shared, so **every section lands in the same file**.

> Do not register the same `T` through both `AddApplicationSettings<T>()`
> (one file per type) and `AddSettingsSection<T>()` (shared file) — both
> register `IApplicationSettings<T>` and the second wins ambiguously.

## 7. Component: `ThemeState` (Win32UI)

The persisted theme DTO. Persists the eight enum/scalar axes only. It stores
`Mode` (not the derived `Theme`) so a "follow system" choice survives.

```csharp
namespace Darkraise.Win32UI.Theming;

public sealed class ThemeState
{
    public ThemeMode Mode { get; set; } = ThemeMode.Dark;
    public ThemePreset Preset { get; set; } = ThemePreset.Default;
    public AccentPreset Accent { get; set; } = AccentPreset.Blue;
    public SurfacePalette Surface { get; set; } = SurfacePalette.Neutral;
    public Radius Radius { get; set; } = Radius.Rounded;
    public BackgroundStyle Background { get; set; } = BackgroundStyle.Solid;
    public int WindowBorderIntensity { get; set; } = 2;
    public bool AccentTitleBar { get; set; }

    /// <summary>Project the legacy ApplicationConfiguration onto a ThemeState (first run / no saved file).</summary>
    public static ThemeState FromConfiguration(ApplicationConfiguration config);
}
```

`FromConfiguration` maps `Mode = config.Theme` (Light/Dark — `ApplicationConfiguration`
has no `System` or `Preset`), `Preset = Default`, and the remaining axes
directly from config. This guarantees `Mode` is coherent on first run (see §8,
the gap that `Initialize` alone leaves `Mode` unset).

## 8. Component: `ThemeManager` additions (Win32UI)

Two methods close the round-trip gaps the exploration found (`Initialize`
ignores `Mode`/`Preset`; no public getter for the full state):

```csharp
public static ThemeState CaptureState();

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static void Apply(ThemeState state, bool notify = false);
```

- `CaptureState()` reads the eight live axes (`Mode`, `Preset`, `Accent`,
  `Surface`, `RadiusAxis`, `BackgroundStyle`, `WindowBorderIntensity`,
  `AccentTitleBar`) into a fresh `ThemeState`. No platform attribute (no OS
  calls).
- `Apply(state, notify)` sets all eight axes in one shot, including
  `Style = Presets.For(state.Preset).Surface` (mirroring `Initialize` and
  `SetPreset`, so the surface recipe stays coherent with the applied preset),
  clears the private custom-accent/custom-surface override fields (as
  `Initialize` does), resolves `Mode == System` to an effective `Theme` via
  `DetectSystemTheme()`, and rebuilds tokens. It carries
  `[SupportedOSPlatform("windows")]` because `DetectSystemTheme()` is
  Windows-only (otherwise CA1416). When `notify` is `false` (startup), it does
  **not** raise `TokensChanged`.

## 9. Bootstrap integration and threading

### `ApplicationConfiguration` additions

```csharp
public bool PersistTheme { get; set; }            // default false
public string? SettingsFilePath { get; set; }     // null => store default (next to .exe)
```

### `DarkraiseApplication.Run()` — replace the theme-init block

The current block (lines 43–55) is `ThemeManager.Initialize(config…)` followed
by `SetPreferredAppMode(config.Theme == AppTheme.Dark ? 2 : 3)` and
`FlushMenuThemes()`. Replace it with:

1. **Seed the theme:**
   - If `!config.PersistTheme`: keep today's behavior —
     `ThemeManager.Initialize(config…)`.
   - If `config.PersistTheme`:
     - Ensure the store is registered:
       `if (!Container.IsRegistered(typeof(SettingsStore))) Container.AddSettings();`
     - If `config.SettingsFilePath` is set, mutate the resolved options:
       `Container.GetRequiredService<SettingsOptions>().FilePath = config.SettingsFilePath;`
       (explicit app intent wins; the store reads `FilePath` lazily at first
       section access).
     - `var store = Container.GetRequiredService<SettingsStore>();`
     - `var section = store.Section<ThemeState>("theme");`
     - **Load:** `ThemeManager.Apply(store.Contains("theme") ? section.Settings : ThemeState.FromConfiguration(config));`
       — always `Apply` on this branch, so `Mode` (and `Style`) are coherent for
       later captures.
     - **Subscribe save-on-change:** `ThemeManager.TokensChanged += OnThemeChanged;`
2. **Common controls (both branches):** drive the native dark/light mode from
   the **effective** theme, not `config.Theme`:
   `SetPreferredAppMode(ThemeManager.Theme == AppTheme.Dark ? 2 : 3);`
   then `FlushMenuThemes();`. This is behavior-preserving when not persisting
   (`Initialize` sets `Theme = config.Theme`) and correct when persisting (the
   persisted/`System`-resolved theme can differ from `config.Theme`; using
   `config.Theme` there would theme scrollbars and menus to the wrong mode).

`Apply`/`Initialize` runs before `ShowRootView`, so the first window renders
with the persisted theme; and because `Apply` passes `notify: false`, no
spurious save fires at startup.

### Save-on-change handler

`OnThemeChanged` runs on the UI thread (theme changes originate there). It does
two things:

1. **Synchronously** copy `ThemeManager.CaptureState()` into
   `section.Settings` (cheap, UI thread). This keeps the in-memory section
   current at all times.
2. Schedule a **debounced** save (`DebounceDispatcher`, ~300 ms) whose callback
   marshals to the UI thread before touching the store:
   `_debounce.Debounce(() => MessageLoop.BeginInvoke(() => store.Save()));`

Because step 1 is synchronous on the UI thread and step 2's actual `Save()`
also executes on the UI thread (via `BeginInvoke`), serialization never races a
mutation of any section POCO. The debounce is purely an I/O-rate optimization
(dragging the radius slider fires `TokensChanged` many times).

### Flush on exit

`OnExit` (after the message loop ends) force-saves synchronously:
`store.Save();` (and unsubscribes `TokensChanged`). Since step 1 above keeps the
section current, this captures the final state even if the last debounced write
never fired or its `BeginInvoke` was posted to an already-stopped loop.

### Why marshaling is mandatory (self-review finding)

`DebounceDispatcher` runs on a threadpool thread. Without the `BeginInvoke`
hop, `store.Save()` would serialize the shared `JsonObject` on a background
thread while the UI thread could be mutating a section POCO (theme capture, or
a consumer's `recentFiles.Add(...)`), producing torn data or a
`Collection was modified` exception. The store's semaphore prevents two
overlapping *writes*, not a write overlapping a *mutation*; UI-thread
marshaling is what closes that race.

## 10. Data flow

**Startup (PersistTheme on):**
`Run` → `Configure` → ensure store → read `theme` section →
`ThemeManager.Apply(saved or from-config)` → `ShowRootView` (first window paints
persisted theme).

**Runtime change:**
user edits an axis in `ThemeSettings` → `ThemeManager.SetX` → `TokensChanged`
→ `OnThemeChanged` captures state into the section (sync, UI thread) + schedules
debounced save → debounce elapses → `MessageLoop.BeginInvoke(store.Save)` →
file rewritten (theme section replaced; other sections preserved).

**Exit:**
`OnExit` → `store.Save()` (final flush) → unsubscribe.

## 11. Error handling

- **Missing/corrupt file:** load yields an empty document; each section falls
  back to defaults (`new T()`). No crash, no eager overwrite.
- **Per-section parse failure / unknown enum string:** contained to that
  section (defaults), other sections load normally, bad block preserved until
  overwritten.
- **Save failure (e.g., app installed under `Program Files`, read-only for a
  standard user):** caught and logged via the framework logger; the UI never
  crashes. Theme simply will not persist in that location — an accepted
  consequence of the next-to-exe default (see §13).
- **Crash/kill within the debounce window (~300 ms):** at most the last change
  is lost; normal exit force-flushes.

## 12. Persisted scope and deferrals

**Persisted (v1):** `Mode`, `Preset`, `Accent`, `Surface`, `Radius`,
`Background`, `WindowBorderIntensity`, `AccentTitleBar`.

**Deferred:** custom-`Color` accent and custom `SurfaceTokens` (no public
getters on `ThemeManager` today; not reachable from the `ThemeSettings` UI) and
the `SurfaceStyle` recipe (delegate-bearing, preset-driven). Adding these later
means exposing getters on `ThemeManager` and extending `ThemeState` — additive,
non-breaking.

## 13. Risks

- **Next-to-exe writability.** Per-machine installs under `Program Files` are
  read-only for standard users; saves there fail (logged, non-fatal). Fine for
  portable apps; the path is overridable via `config.SettingsFilePath` (e.g.,
  point it at `%APPDATA%`). `SpecialFolders.AppData` exists if an app wants it.
- **NativeAOT / trimming.** Reflection-based serialization of arbitrary
  consumer sections is not trim-safe, consistent with `Run()` already being
  `[RequiresUnreferencedCode]`. The theme path can adopt a source-generated
  `JsonSerializerContext` later without affecting the public API.
- **Shared-file Save semantics.** A section's `Save()` flushes siblings.
  Documented; benign because all saves run on the UI thread.

## 14. Consumer usage (illustrative)

```csharp
// Program / App
protected override void ConfigureServices(IServiceRegistry services)
{
    services.AddSettingsSection<MyAppSettings>();          // shares settings.json
}

protected override void Configure(ApplicationConfiguration config)
{
    config.PersistTheme = true;                            // theme now persists, zero extra code
    // config.SettingsFilePath = Path.Combine(SpecialFolders.AppData, "MyApp", "settings.json");
}

// Any ViewModel
var s = Resolve<IApplicationSettings<MyAppSettings>>();
s.Settings.RecentFiles.Add(path);
s.Save();                                                  // call on the UI thread
```

Resulting `settings.json`:

```json
{
  "theme": {
    "mode": "Dark", "preset": "Default", "accent": "Blue", "surface": "Neutral",
    "radius": "Rounded", "background": "Solid", "windowBorderIntensity": 2, "accentTitleBar": false
  },
  "myAppSettings": { "recentFiles": ["..."] }
}
```

## 15. File and namespace placement

| Item | Project / namespace | Path |
|---|---|---|
| `SettingsStore`, `SettingsOptions` | `Darkraise.Settings` | `src/Darkraise/Settings/` |
| `SettingsRegistration` | `Darkraise.Settings` | `src/Darkraise/Settings/` |
| `IApplicationSettings<T>` | `Darkraise.Settings` (existing) | `src/Darkraise/Settings/` |
| `ThemeState` | `Darkraise.Win32UI.Theming` | `src/Darkraise.Win32UI/Theming/` |
| `ThemeManager.CaptureState/Apply` | `Darkraise.Win32UI.Theming` | `src/Darkraise.Win32UI/Theming/ThemeManager.cs` |
| `ApplicationConfiguration` additions | `Darkraise.Win32UI.Application` | `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs` |
| `Run()` wiring | `Darkraise.Win32UI.Application` | `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs` |

The generic store lives in core because it is UI-agnostic and a natural sibling
of `ApplicationSettings<T>` (WpfEx could reuse it). Only the theme-aware glue
lives in Win32UI.

## 16. Testing

**`SettingsStore` (core, xUnit):**
- Round-trips multiple sections through one file; values survive reload.
- Preserves an unknown/foreign section across a save that touches only one
  section.
- Corrupt file → all sections default; no throw.
- One corrupt section (e.g., bad enum string) → that section defaults, siblings
  load.
- A section view's `Save()` writes the whole document.
- `Contains` reflects file-as-loaded.
- Concurrent `Save` calls do not produce a torn file (semaphore).

**Theme round-trip (Win32UI):**
- `CaptureState()` then `Apply()` reproduces all eight axes, including `Mode`
  (closing the `Initialize`-ignores-`Mode` gap).
- `Apply(state, notify: false)` does not raise `TokensChanged`.
- `ThemeState.FromConfiguration` yields a coherent `Mode`.
- String-enum encoding produces a human-readable file and reloads.

**Bootstrap (Win32UI, without a live message loop):**
- The load branch (`Apply(saved ?? from-config)`) is invoked before the first
  window — tested by exercising the extracted load method directly.
- The save handler keeps `section.Settings` current on `TokensChanged`.

## 17. Build sequence (for the implementation plan)

1. Core: `SettingsOptions`, `SettingsStore`, section-view, `SettingsRegistration`
   + tests.
2. Win32UI: `ThemeState` + `ThemeManager.CaptureState/Apply` + tests.
3. Win32UI: `ApplicationConfiguration` flags + `Run()` wiring + save handler +
   `OnExit` flush.
4. Demo: flip `config.PersistTheme = true`; manual verify a theme change
   survives restart.
5. `csharpier format` the touched files; `dotnet build` + `dotnet test`.
