# Win32UI Settings Persistence — Theme Now, App Config Later

**Status:** Design — revised after a multi-agent review pass (2026-06-25); awaiting user review
**Date:** 2026-06-25
**Author:** Darkraise

## 1. Summary

Add opt-in persistence for the Win32UI theme so the configured theme state —
including any axes a user edits at runtime via the `ThemeSettings` control —
survives application restarts, built on a small, reusable settings core that is
explicitly designed to host arbitrary application configuration later.

The design has two layers, separated by concern:

- A **generic, UI-agnostic settings store** (core `Darkraise.Settings`) that
  owns exactly one JSON file but holds many independent, strongly-typed
  *sections*. Each section is exposed through the existing
  `IApplicationSettings<T>` contract, so consumers inject
  `IApplicationSettings<MySettings>` as usual.
- A **theme glue layer** (`Darkraise.Win32UI`) that defines the persisted
  `ThemeState`, adds small `ThemeManager` methods to close its round-trip gaps,
  and wires automatic load-on-startup / save-on-change behind a single opt-in
  flag.

The `ThemeSettings` control requires no changes — every change it makes flows
through `ThemeManager`, so those changes persist transparently. Note that the
persisted axis set (eight axes, §12) is a **superset** of what `ThemeSettings`
can edit (seven axes — it has no `Surface` row; see §7/§12). Persisting the
extra axis (`Surface`) faithfully round-trips a code- or config-driven palette;
"persistence is transparent" refers specifically to `ThemeSettings`-driven
changes, which are a subset.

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
- **Live OS-theme following during a session.** A persisted `Mode = System`
  resolves to the OS light/dark preference *at each startup* (via
  `DetectSystemTheme`); the framework has no `WM_SETTINGCHANGE`/`ImmersiveColorSet`
  broadcast handler, so it does not re-follow an OS switch mid-session. This is
  a pre-existing `ThemeManager` limitation, not introduced here; called out so
  persistence is not assumed to enable live following.
- A settings-editing UI beyond the existing `ThemeSettings` control.
- Source-generated JSON contexts / full NativeAOT trim-safety for arbitrary
  consumer sections (the framework's own theme path can adopt one later).

## 3. Constraints and decisions

These were settled during brainstorming and two self-review passes (one inline,
one a six-dimension multi-agent review), all grounded against the current code.

| Decision | Choice | Rationale |
|---|---|---|
| Scope | Theme persistence now, on a reusable settings core | Deliver value now without over-building a config subsystem |
| Wiring | Opt-in, fully automatic; off by default | One switch; existing apps unaffected |
| API shape | Independent typed sections via `IApplicationSettings<T>` | Modular (SRP/ISP); matches the existing primitive; theme stays framework-owned |
| On-disk shape | **One JSON file**, many named sections | Explicit user constraint |
| File location | Next to the executable (`AppContext.BaseDirectory/settings.json`), overridable | Portable-app friendly; user choice |
| Substrate | New `SettingsStore` vending `IApplicationSettings<T>` views | The one-file + typed-section combination cannot be met by the per-type `ApplicationSettings<T>` |
| Enum encoding | Strings (`JsonStringEnumConverter`) | Readable, forward-compatible files |
| Threading | The store **self-marshals** serialize+write through an optional `SettingsOptions.Marshal` delegate (Win32UI wires it to `MessageLoop.Invoke`); the per-save `SemaphoreSlim` orders write-vs-write | Makes `Save`/`SaveAsync` safe from any thread, closing the serialize-vs-mutate race for *consumer* sections too — not just the framework theme path (see §5/§9) |

### Verified facts the design relies on

- `DebounceDispatcher.Debounce/DebounceAsync` run their callback on a
  **threadpool thread** (`Task.Run`), coalesce timing only, do **not** marshal
  to the UI thread, **require an interval constructor** (`new DebounceDispatcher(300)`;
  no parameterless ctor), and are **stateful** — coalescing works only if a
  **single** instance is reused, not re-created per event.
- `MessageLoop` provides `BeginInvoke(Action)` (non-blocking, posts
  `WM_INVOKE`), `Invoke(Action)` (blocking, runs inline if already on the UI
  thread via `CheckAccess()`, rethrows as `AggregateException`), and
  `CheckAccess()`.
- `ServiceContainer` exposes `IsRegistered`, `TryAdd` (type-to-type only — no
  factory/instance overload), `AddSingleton(Func<IServiceResolver,T>)`,
  `RegisterInstance` (returns the instance by reference; last-write-wins per
  key), and has **no `Build`/freeze step**, so idempotent registration after
  `ConfigureServices` is safe. Factory singletons are materialized lazily on
  first resolve and cached.
- `DarkraiseApplication.Run()` order: `AddLogging` → `ConfigureServices` →
  `Configure(config)` → `ThemeManager.Initialize` → first window
  (`ShowRootView`) → `OnStarted` → `MessageLoop.Run` → `OnExit` →
  `Container.Dispose`. `AddLogging` runs **before** `ConfigureServices`, so
  `ISimpleLoggerFactory`/`ISimpleLogger` are resolvable throughout.
- `ThemeManager` is a static class; every `Set*` raises `TokensChanged`;
  `Initialize` does **not** raise it and does **not** set `Mode`. `Initialize`
  and `SetWindowBorderIntensity` clamp intensity via `Math.Clamp(.,1,4)`.
- `IApplicationSettings<T>` (core `Darkraise.Settings`) is
  `{ TSettings Settings { get; } void Save(); Task SaveAsync(CancellationToken); }`
  with `where TSettings : new()`. **`Settings` is get-only** — consumers and the
  framework handler mutate the returned instance in place; they cannot reassign
  it.
- `OnExit()` is a `protected virtual` consumer-overridable hook; an override
  that omits `base.OnExit()` would skip anything placed there. Framework
  persistence teardown therefore lives in `Run()` itself, not in `OnExit()`.

## 4. Architecture overview

```
Consumer app
  ├─ ConfigureServices: services.AddSettingsSection<MyAppSettings>()   (optional)
  └─ Configure:         config.PersistTheme = true                    (opt-in)

Darkraise.Win32UI  (theme glue)
  ├─ ApplicationConfiguration.PersistTheme / .SettingsFilePath
  ├─ ThemeState  (the persisted DTO, with CopyFrom)
  ├─ ThemeManager.CaptureState() / .Apply(ThemeState, notify)
  └─ DarkraiseApplication.Run(): load-before-first-window + save-on-change wiring
            │ uses (and sets SettingsOptions.Marshal = MessageLoop.Invoke,
            │       injects ISimpleLogger)
            ▼
Darkraise.Settings  (core, UI-agnostic)
  ├─ SettingsStore        — one file, many sections; vends IApplicationSettings<T> views;
  │                         self-marshals + self-logs save failures
  ├─ SettingsOptions      — file path + optional marshal delegate
  ├─ SettingsRegistration — AddSettings / AddSettingsSection<T>
  └─ IApplicationSettings<T>  (reused, existing contract)
            │ persists to
            ▼
        settings.json  (next to the .exe by default)
```

The store knows nothing about theming or Win32 (it depends only on the core
`ISimpleLogger` abstraction and an injected marshal delegate); the theme glue
knows nothing about JSON internals.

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

    /// <summary>Optional UI-thread marshaler. When set, the store routes the serialize+write
    /// step through it so Save/SaveAsync are safe to call from any thread. Win32UI wires this to
    /// MessageLoop.Invoke (which runs inline if already on the UI thread). Null = run inline.</summary>
    public Action<Action>? Marshal { get; set; }
}

public sealed class SettingsStore
{
    // logger optional; when supplied, save I/O failures are caught + logged + swallowed (non-fatal).
    public SettingsStore(SettingsOptions? options = null, ISimpleLogger? logger = null);

    /// <summary>Get-or-create a typed view onto a named section. Key defaults to the camelCased type name.</summary>
    public IApplicationSettings<T> Section<T>(string? name = null) where T : class, new();

    /// <summary>True if the named section was present in the file as loaded.</summary>
    public bool Contains(string name);

    /// <summary>Serialize every materialized section and write the whole file.
    /// Routed through SettingsOptions.Marshal when set; I/O failures are logged + swallowed.</summary>
    public void Save();
    public Task SaveAsync(CancellationToken cancellationToken = default);
}
```

### Behavior

- **Lazy load.** The file is parsed on first `Section`/`Contains` call (the
  constructor reads no file, so `FilePath` mutations made before first access
  take effect). A missing file yields an empty document (no exception, no file
  created).
- **Lazy, isolated materialization.** `Section<T>(name)` returns a cached view.
  On first access it deserializes that section's JSON block into a `T` inside
  `try { … } catch (System.Text.Json.JsonException) { instance = new T(); }`
  (matching `ApplicationSettings<T>.Load`). An unknown enum string under
  `JsonStringEnumConverter` surfaces as `JsonException`, so this catch contains
  the headline forward-compat case; other sections are untouched, and the raw
  bad block is preserved until the next save overwrites it.
- **Whole-file save, section-preserving.** `Save()` walks every *materialized*
  section, re-serializes its live instance into the document under its key, and
  writes the entire `JsonObject`. Sections that were never materialized (foreign
  sections, or sections not loaded this run) are written back **verbatim** from
  their original node — they are never dropped. The directory is created if
  missing; the file is created on first save. **Note:** a materialized section
  (any section read via `Section<T>()` this run, even if unchanged) is
  re-serialized and thus *normalized* on save — its JSON formatting and property
  ordering are not preserved; only never-materialized sections are byte-for-byte
  verbatim. (This matches the existing `ApplicationSettings<T>.Save`, which also
  fully re-serializes.)
- **Self-marshaling + internally serialized.** The store routes the
  serialize+write step through `SettingsOptions.Marshal` when set (Win32UI wires
  it to `MessageLoop.Invoke`), so `Save`/`SaveAsync` are safe to call from any
  thread — closing the serialize-vs-mutate race for consumer sections, not only
  the theme path. A `SemaphoreSlim(1,1)` additionally orders write-vs-write so
  two saves cannot produce a torn file. When no marshal delegate is set
  (`Marshal == null`), the store runs inline and the caller is responsible for
  not mutating a section on one thread while saving on another. *(Snapshot-
  under-lock alone is insufficient: serializing a POCO on a pool thread while
  the UI thread mutates it still tears the read; marshaling the serialize step
  onto one thread is what actually closes it.)*
- **Self-logging save failures.** When constructed with an `ISimpleLogger`, the
  store's save catches `IOException`/`UnauthorizedAccessException`, logs a
  warning, and swallows (non-fatal) — so §11's "logged, never crashes" holds
  uniformly on both the runtime and exit paths, in Release builds, without each
  caller wrapping. (`Debug.WriteLine` in `MessageLoop.ProcessInvokeQueue` /
  `DebounceDispatcher` is compiled out in Release, so it cannot be the logging
  mechanism.)
- **Section view semantics.** The returned `IApplicationSettings<T>`:
  - `.Settings` is **get-only** and returns the cached `T` instance. Mutate it
    **in place**; you cannot reassign `.Settings`.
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
  factory overload. The factory resolves the options and an optional logger:
  `r => new SettingsStore(r.GetService<SettingsOptions>(), r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Settings"))`.
  The framework's `TryAdd` helper is type-to-type only — there is **no**
  factory/instance `TryAdd` — so idempotency is an explicit
  `if (!registry.IsRegistered(typeof(T)))` check. First registration wins; a
  later `AddSettings` with a different `configure` is ignored.
- The `SettingsOptions` is registered as a held **instance** so the bootstrap
  (§9) can finalize its `FilePath`/`Marshal`; the store reads `FilePath` lazily
  at load time. **Prefer setting the path at registration** (via `configure`)
  over post-hoc mutation — see §9 — so correctness does not depend on no section
  being materialized first.
- `AddSettingsSection<T>` calls `AddSettings` (idempotent), then registers
  `IApplicationSettings<T>` via `AddSingleton`'s factory overload:
  `r => r.GetRequiredService<SettingsStore>().Section<T>(name)`.
- The store singleton is shared, so **every section lands in the same file**.

> **Do not register the same `T` through both `AddApplicationSettings<T>()`
> and `AddSettingsSection<T>()`.** They bind *different* DI key sets.
> `AddApplicationSettings<T>()` binds four keys — `ApplicationSettings<T>`,
> `IApplicationSettings<T>`, the non-generic `IApplicationSettings`, and bare
> `T` — all to a per-type `ApplicationSettings<T>` writing its own file
> (`ApplicationSettingsRegistration.cs:34-37`). `AddSettingsSection<T>()` binds
> only `IApplicationSettings<T>` to a shared-file section view (it deliberately
> omits bare-`T` and the non-generic key). Because `RegisterInstance` is
> last-write-wins per key while the section API never touches the other three
> keys, mixing the two leaves `IApplicationSettings<T>` pointing at whichever
> ran last, while `ApplicationSettings<T>`, `IApplicationSettings`, and bare `T`
> still point at the per-type file — a split-brain where differently-injected
> shapes read/write different files. Use one or the other for a given `T`.

## 7. Component: `ThemeState` (Win32UI)

The persisted theme DTO. Persists the eight enum/scalar axes only. It stores
`Mode` (not the derived `Theme`) so a "follow system" choice survives (resolved
at each startup — see the §2 non-goal on live following).

```csharp
namespace Darkraise.Win32UI.Theming;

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

    /// <summary>Copy the eight axes from another instance into this one (in-place; used by the
    /// save handler because IApplicationSettings&lt;T&gt;.Settings is get-only).</summary>
    public void CopyFrom(ThemeState other);

    /// <summary>Project ApplicationConfiguration onto a ThemeState (first run / no saved file).</summary>
    public static ThemeState FromConfiguration(ApplicationConfiguration config);
}
```

- The axis property is named `BackgroundStyle` to match both
  `ApplicationConfiguration.BackgroundStyle` and `ThemeManager.BackgroundStyle`
  (JSON key `"backgroundStyle"`), so the DTO is a 1:1 name copy with no rename
  to remember.
- `FromConfiguration` maps `Mode = config.Theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light`
  (an explicit projection — `AppTheme` and `ThemeMode` are distinct enums, so a
  direct `Mode = config.Theme` is a compile error and a `(ThemeMode)config.Theme`
  cast is fragile to future reordering), `Preset = Default`
  (`ApplicationConfiguration` has neither), and the remaining axes directly from
  config (`Surface`, `Radius`, `BackgroundStyle`, `WindowBorderIntensity`,
  `AccentTitleBar`). This guarantees `Mode` is coherent on first run (closing
  the gap that `Initialize` alone leaves `Mode` unset).
- `CopyFrom` exists because the save handler must update the store's cached
  section instance in place — `IApplicationSettings<T>.Settings` is get-only and
  cannot be reassigned (see §9).

## 8. Component: `ThemeManager` additions (Win32UI)

Methods that close the round-trip gaps the exploration found (`Initialize`
ignores `Mode`/`Preset`; no public getter for the full state):

```csharp
public static ThemeState CaptureState();

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static void Apply(ThemeState state, bool notify = false);
```

- `CaptureState()` reads the eight live axes (`Mode`, `Preset`, `Accent`,
  `Surface`, `RadiusAxis`, `BackgroundStyle`, `WindowBorderIntensity`,
  `AccentTitleBar`) into a fresh `ThemeState`. No platform attribute (no OS
  calls). **Clamps the `Surface` axis:** if `ThemeManager.Surface ==
  SurfacePalette.Custom` (set via the deferred `SetSurface(SurfaceTokens)`
  overload, which has no persistable tokens), write the active non-custom
  palette (or `Neutral`) into `ThemeState.Surface` rather than the literal
  `Custom`. Otherwise a persisted `"Custom"` would, on reload, hit
  `GetSurfaceTokens`'s no-`Custom`-case fallback and silently become `Neutral` —
  a surprising revert. Clamping at capture keeps the (already deferred) custom
  surface out of the persisted state explicitly.
- `Apply(state, notify)` sets all eight axes in one shot, including
  `Style = Presets.For(state.Preset).Surface` (mirroring `Initialize` and
  `SetPreset`, so the surface recipe stays coherent with the applied preset),
  **clamps `WindowBorderIntensity` via `Math.Clamp(state.WindowBorderIntensity,
  1, 4)`** (mirroring `Initialize`/`SetWindowBorderIntensity`, so a corrupt or
  hand-edited `99` cannot bypass the 1–4 invariant `ThemeTokens` documents),
  clears the private custom-accent/custom-surface override fields (as
  `Initialize` does), resolves `Mode == System` to an effective `Theme` via
  `DetectSystemTheme()`, and rebuilds tokens. It carries
  `[SupportedOSPlatform("windows")]` because `DetectSystemTheme()` is
  Windows-only. When `notify` is `false` (startup), it does **not** raise
  `TokensChanged`.

**CA1416 note:** `Darkraise.Win32UI` targets `net10.0` (not `net10.0-windows`),
so CA1416 is active. Gating `Apply` with `[SupportedOSPlatform("windows")]`
surfaces a fresh CA1416 warning at its call site inside the unattributed
`Run()`. Annotate the small load helper that wraps the `Apply` call (the one §16
extracts for testing) with `[SupportedOSPlatform("windows")]` to localize the
assertion, rather than the whole `Run()`. This is a warning, not a build break —
the project already builds with pre-existing CA1416 warnings (e.g.
`ThemeSettings.cs:389`).

## 9. Bootstrap integration and threading

### `ApplicationConfiguration` additions

```csharp
public bool PersistTheme { get; set; }            // default false
public string? SettingsFilePath { get; set; }     // null => store default (next to .exe)
```

### State held on `DarkraiseApplication`

The persistence wiring spans `Run()` (subscribe), the change handler, and
teardown, so the following are **private instance fields**, assigned in the
`PersistTheme` branch of `Run()`:

```csharp
private SettingsStore? _settingsStore;
private IApplicationSettings<ThemeState>? _themeSection;
private DebounceDispatcher? _themeSaveDebounce;     // single long-lived instance
private CancellationTokenSource? _themeSaveCts;     // cancels the debounce at teardown
```

A single long-lived `DebounceDispatcher` is mandatory: it coalesces via instance
state, so a per-event instance would never coalesce.

### `DarkraiseApplication.Run()` — replace the theme-init block

The current block (lines 43–55) is `ThemeManager.Initialize(config…)` followed
by `SetPreferredAppMode(config.Theme == AppTheme.Dark ? 2 : 3)` and
`FlushMenuThemes()`. Replace it with:

1. **Seed the theme:**
   - If `!config.PersistTheme`: keep today's behavior —
     `ThemeManager.Initialize(config…)`.
   - If `config.PersistTheme`:
     - Ensure the store is registered **with the path and marshaler set at
       registration** (avoids the post-hoc-mutation ordering trap):
       ```csharp
       if (!Container.IsRegistered(typeof(SettingsStore)))
           Container.AddSettings(o =>
           {
               if (config.SettingsFilePath is not null) o.FilePath = config.SettingsFilePath;
               o.Marshal = MessageLoop.Invoke;     // self-marshal saves onto the UI thread
           });
       ```
       If a consumer already called `AddSettingsSection<T>()` in
       `ConfigureServices`, `AddSettings` is a no-op; in that case resolve
       `SettingsOptions` and set `FilePath`/`Marshal` *before the first section
       is materialized* (the theme `Section` call below is the first
       materialization, so this is safe; consumers must not resolve a section
       during `ConfigureServices`).
     - `_settingsStore = Container.GetRequiredService<SettingsStore>();`
     - `_themeSection = _settingsStore.Section<ThemeState>("theme");`
     - **Load:** `ThemeManager.Apply(_settingsStore.Contains("theme") ? _themeSection.Settings : ThemeState.FromConfiguration(config));`
       — always `Apply` on this branch, so `Mode` (and `Style`) are coherent for
       later captures.
     - `_themeSaveDebounce = new DebounceDispatcher(300);`
       `_themeSaveCts = new CancellationTokenSource();`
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

### Save-on-change handler (private instance method, not a lambda)

```csharp
private void OnThemeChanged()
{
    if (_themeSection is null || _themeSaveDebounce is null) return;

    // (1) Mutate the cached section IN PLACE — .Settings is get-only, so reassign is impossible.
    _themeSection.Settings.CopyFrom(ThemeManager.CaptureState());

    // (2) Debounced save. The store self-marshals onto the UI thread (SettingsOptions.Marshal)
    //     and self-logs/swallows I/O failures, so this is correct from the threadpool debounce thread.
    _themeSaveDebounce.Debounce(() => _settingsStore!.Save(), _themeSaveCts!.Token);
}
```

Step 1 runs synchronously on the UI thread (theme changes originate there),
keeping the in-memory section current at all times. Step 2's `Save()` self-
marshals its serialize+write back onto the UI thread, so serialization never
races a section-POCO mutation. The debounce is purely an I/O-rate optimization
(dragging the radius slider fires `TokensChanged` many times).

### Teardown — in `Run()`, not `OnExit()`

`OnExit()` is consumer-overridable; an override omitting `base.OnExit()` would
silently drop the final save and leak the static `TokensChanged` subscription.
So the teardown lives in framework-controlled `Run()` code, immediately after
`MessageLoop.Run()` returns and before the existing `OnExit(); Container.Dispose();`:

```csharp
if (_settingsStore is not null)
{
    ThemeManager.TokensChanged -= OnThemeChanged;   // stop new captures
    _themeSaveCts?.Cancel();                         // tear down the trailing debounce task deterministically
    _settingsStore.Save();                           // final flush (self-marshals; on the UI thread here it runs inline;
}                                                    //              self-logs/swallows I/O failures — never throws past here)
```

Because step 1 of the handler keeps `_themeSection.Settings` current, this final
`Save()` captures the latest state even if the last debounced write never fired.
The store's self-logging means a read-only-folder failure here is logged and
swallowed, not propagated — honoring §11's "never crashes."

### Why self-marshaling is the load-bearing safeguard

`DebounceDispatcher` runs on a threadpool thread, and the section view's
interface-mandated `SaveAsync` invites consumers to save from a continuation
thread after an `await`. Either path would serialize the shared `JsonObject`
off the UI thread while the UI thread mutates a section POCO (theme capture, or
a consumer's `recentFiles.Add(...)`), producing torn data or a
`Collection was modified` exception. The per-save semaphore prevents two
overlapping *writes*, not a write overlapping a *mutation*. Routing the
serialize+write through `SettingsOptions.Marshal = MessageLoop.Invoke` (which
runs inline when already on the UI thread, else posts and blocks) collapses all
saves onto the UI thread, closing the race for consumer sections as well as the
framework theme path.

## 10. Data flow

**Startup (PersistTheme on):**
`Run` → `Configure` → register store (path+marshaler) → read `theme` section →
`ThemeManager.Apply(saved or from-config)` → set common-control mode from
effective theme → `ShowRootView` (first window paints persisted theme).

**Runtime change:**
user edits an axis in `ThemeSettings` → `ThemeManager.SetX` → `TokensChanged`
→ `OnThemeChanged` copies state into the section in place (sync, UI thread) +
schedules a debounced save → debounce elapses (threadpool) → `store.Save()`
self-marshals serialize+write onto the UI thread → file rewritten (theme section
replaced; other sections preserved; I/O errors logged + swallowed).

**Exit:**
`MessageLoop.Run()` returns → Run() unsubscribes, cancels the debounce CTS, and
force-saves (final flush) → `OnExit()` (consumer hook) → `Container.Dispose()`.

## 11. Error handling

- **Missing/corrupt file:** load yields an empty document; each section falls
  back to defaults (`new T()`). Load never writes (no eager overwrite).
- **Per-section parse failure / unknown enum string:** caught as
  `JsonException` and contained to that section (defaults); other sections load
  normally; the bad block is preserved until overwritten.
- **Out-of-domain scalar axis:** `Apply` clamps `WindowBorderIntensity` to 1–4,
  so a hand-edited/corrupt value is healed on load and re-persisted in range
  (the other seven persisted axes are string-encoded enums — contained at parse
  time — or a bool).
- **Save failure (e.g., app installed under `Program Files`, read-only for a
  standard user):** the `SettingsStore`, constructed with an `ISimpleLogger`,
  catches `IOException`/`UnauthorizedAccessException`, logs a warning, and
  swallows — on both the runtime and the exit-flush paths, in Release builds.
  The UI never crashes; theme simply does not persist in that location (see
  §13). *(This must be an explicit catch + framework-logger call: `Debug.WriteLine`
  in `MessageLoop.ProcessInvokeQueue`/`DebounceDispatcher` is compiled out in
  Release and cannot satisfy this promise.)*
- **First-clean-exit file creation:** with `PersistTheme` on, the theme section
  is materialized at startup and the Run() force-flush writes `settings.json` on
  first clean exit even if no axis changed. This does not violate the
  "off by default" goal — the app opted in via `PersistTheme = true`.
- **Crash/kill within the debounce window (~300 ms):** at most the last change
  is lost; normal exit force-flushes.

## 12. Persisted scope and deferrals

**Persisted (v1):** `Mode`, `Preset`, `Accent`, `Surface`, `Radius`,
`BackgroundStyle`, `WindowBorderIntensity`, `AccentTitleBar`.

**Note on `Surface`:** it is persisted to faithfully round-trip a configured
palette, but it is **not** an editable axis in `ThemeSettings` (`ThemeAxis` has
no `Surface` flag; the control builds no surface row). So the persisted set
(eight axes) is a superset of the UI-editable set (seven). A code-/config-driven
`Surface` survives restart; there is no Surface picker.

**Deferred:** custom-`Color` accent and custom `SurfaceTokens` (no public
getters on `ThemeManager` today; not reachable from the `ThemeSettings` UI) and
the `SurfaceStyle` recipe (delegate-bearing, preset-driven). A runtime
`SetSurface(SurfaceTokens)` override is *not* persisted — `CaptureState` clamps
`Surface` to the active non-custom palette so a `"Custom"` value never reaches
the file and never silently reverts to `Neutral` on reload (§8). Adding any of
these later means exposing getters on `ThemeManager` and extending `ThemeState` —
additive, non-breaking.

## 13. Risks

- **Next-to-exe writability.** Per-machine installs under `Program Files` are
  read-only for standard users; saves there fail (logged via the store's
  `ISimpleLogger`, swallowed, non-fatal). Fine for portable apps; the path is
  overridable via `config.SettingsFilePath` (e.g., point it at `%APPDATA%`).
  `SpecialFolders.AppData` exists if an app wants it.
- **NativeAOT / trimming.** Reflection-based serialization of arbitrary
  consumer sections is not trim-safe, consistent with `Run()` already being
  `[RequiresUnreferencedCode]`. The theme path can adopt a source-generated
  `JsonSerializerContext` later without affecting the public API.
- **Shared-file Save semantics.** A section's `Save()` flushes siblings. This is
  safe because the store self-marshals the serialize+write onto one thread (via
  `SettingsOptions.Marshal`); absent a marshal delegate (a consumer using the
  core store standalone), the caller must mutate + save on a single thread.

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

// Any ViewModel — mutate the cached instance IN PLACE (Settings is get-only), then Save.
var s = Resolve<IApplicationSettings<MyAppSettings>>();
s.Settings.RecentFiles.Add(path);
s.Save();        // safe from any thread: the store self-marshals serialize+write onto the UI thread.
// await s.SaveAsync();  // also safe — though note an await typically resumes off the UI thread;
                          // the store's marshaler is what makes that safe, not the call site.
```

Resulting `settings.json`:

```json
{
  "theme": {
    "mode": "Dark", "preset": "Default", "accent": "Blue", "surface": "Neutral",
    "radius": "Rounded", "backgroundStyle": "Solid", "windowBorderIntensity": 2, "accentTitleBar": false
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
| `ThemeState` (+ `CopyFrom`, `FromConfiguration`) | `Darkraise.Win32UI.Theming` | `src/Darkraise.Win32UI/Theming/` |
| `ThemeManager.CaptureState/Apply` | `Darkraise.Win32UI.Theming` | `src/Darkraise.Win32UI/Theming/ThemeManager.cs` |
| `ApplicationConfiguration` additions | `Darkraise.Win32UI.Application` | `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs` |
| `Run()` wiring + fields + `OnThemeChanged` | `Darkraise.Win32UI.Application` | `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs` |

The generic store lives in core because it is UI-agnostic and a natural sibling
of `ApplicationSettings<T>` (WpfEx could reuse it). Only the theme-aware glue
lives in Win32UI.

## 16. Testing

**`SettingsStore` (core, xUnit):**
- Round-trips multiple sections through one file; values survive reload.
- Preserves an unknown/foreign section across a save that touches only one
  section.
- Corrupt file → all sections default; no throw; no file written on load.
- One corrupt section (bad enum string) → that section defaults (caught as
  `JsonException`), siblings load.
- A section view's `Save()` writes the whole document.
- `Contains` reflects file-as-loaded.
- Concurrent `Save` calls do not produce a torn file (semaphore).
- Save I/O failure with an injected `ISimpleLogger` → logged, swallowed, no
  throw (simulate via a read-only path / unwritable `FilePath`).
- With a `Marshal` delegate set, `Save` routes the serialize+write through it
  (assert the delegate is invoked / runs on the designated thread).
- `FilePath` set via `AddSettings(configure)` is honored even though the store
  loads lazily.

**Theme round-trip (Win32UI):**
- `CaptureState()` then `Apply()` reproduces all eight axes, including `Mode`
  (closing the `Initialize`-ignores-`Mode` gap).
- `Apply(state, notify: false)` does not raise `TokensChanged`.
- `Apply` with `WindowBorderIntensity = 99` → `CaptureState()` returns `4`
  (clamp heals + re-persists in range).
- `SetSurface(customTokens)` then `CaptureState()` → `Surface` is a non-custom
  palette (not `Custom`), so a reload does not silently fall to `Neutral`.
- `ThemeState.FromConfiguration` yields a coherent `Mode` (Dark↔Dark, Light↔Light).
- `ThemeState.CopyFrom` copies all eight axes into an existing instance.
- String-enum encoding produces a human-readable file and reloads; the
  `backgroundStyle` key round-trips.

**Bootstrap (Win32UI, without a live message loop):**
- The load branch (`Apply(saved ?? from-config)`) is invoked before the first
  window — tested by exercising the extracted (platform-attributed) load method
  directly.
- `OnThemeChanged` keeps `_themeSection.Settings` current on `TokensChanged`
  (in-place `CopyFrom`).
- The Run() teardown unsubscribes `TokensChanged`, cancels the debounce CTS, and
  force-saves (final state captured even with no debounced write).

## 17. Build sequence (for the implementation plan)

1. Core: `SettingsOptions` (with `Marshal`), `SettingsStore` (self-marshal +
   self-log), section-view, `SettingsRegistration` + tests.
2. Win32UI: `ThemeState` (+ `CopyFrom`, `FromConfiguration`) +
   `ThemeManager.CaptureState/Apply` (clamps) + tests.
3. Win32UI: `ApplicationConfiguration` flags + `Run()` fields/wiring + extracted
   load helper + `OnThemeChanged` + Run() teardown.
4. Demo: flip `config.PersistTheme = true`; manual verify a theme change
   survives restart.
5. `csharpier format` the touched files (standalone CLI — **not**
   `dotnet csharpier`); `dotnet build` + `dotnet test`.

## 18. Revision history

- **v1 (initial)** — brainstormed design committed.
- **v1.1 (inline self-review)** — effective-theme common-control fix;
  `AddSettings` `IsRegistered` guard (no factory `TryAdd`); `Apply` sets `Style`
  + `[SupportedOSPlatform]`.
- **v1.2 (six-dimension multi-agent review, this revision)** — 22 confirmed
  findings folded in. Material: (a) `IApplicationSettings<T>.Settings` is
  get-only → `ThemeState.CopyFrom` + in-place mutation; (b) the save-failure
  logging promise was unmet (`Debug.WriteLine` compiled out; unguarded `OnExit`)
  → store self-logs via injected `ISimpleLogger`, teardown moved into `Run()`;
  (c) the UI-thread contract was unenforced for consumer sections → store
  self-marshals via `SettingsOptions.Marshal = MessageLoop.Invoke`. Plus:
  instance-field/lifetime wiring; `WindowBorderIntensity` clamp in `Apply`;
  `Surface == Custom` clamp in `CaptureState`; `FilePath` set at registration;
  expanded `AddApplicationSettings`/`AddSettingsSection` collision note;
  `FromConfiguration` explicit `Mode` projection; `ThemeState.Background` →
  `BackgroundStyle`; persisted-vs-editable-axis clarification; `Mode = System`
  startup-only non-goal; `JsonException` catch type named; materialized-section
  normalization + first-exit file-write notes; CA1416 knock-on note; debounce
  CTS cancellation at teardown.
