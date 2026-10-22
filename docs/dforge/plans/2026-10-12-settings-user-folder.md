# Settings User Folder Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let an app opt in to a per-user `settings.json` (`ApplicationData/<name>/settings.json`) that carries over an existing file beside the executable, leaving the default location unchanged.

**Architecture:** `SettingsOptions` gains a validated `UserFolderName`. `SettingsStore.EnsureLoaded` resolves its file in the order `FilePath`, then the per-user file, then `AppContext.BaseDirectory/settings.json`, and on the per-user route reads the old file beside the executable while the per-user file does not exist yet, writing nothing at load. Win32UI's `ApplicationConfiguration.SettingsUserFolderName` reaches the option through `SettingsBootstrap.EnsureStore`.

**Tech Stack:** C# / .NET 10, System.Text.Json, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-10-12-settings-user-folder-design.md

**Execution:** inline — `claude --model sonnet --effort medium` — three sequential tasks, none heavy (highest total 4)

**Plan review:** 2026-10-12 — dr-superpowers:judge-opus — executability 18 / coherence 19 / coverage 17 / assumptions 16 (round 1)

**Parallelism:** sequential — the spec's execution strategy: Task 2 and Task 3 consume Task 1's option

## Global Constraints

- The default file stays `AppContext.BaseDirectory/settings.json`; nothing changes for a store with neither `FilePath` nor `UserFolderName` set.
- Resolution order: `FilePath` when set (no carry-over); else `Path.Combine(<user data root>, UserFolderName, "settings.json")` when `UserFolderName` is set; else `Path.Combine(<base directory>, "settings.json")`.
- The user data root is `Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)`. An empty root logs a warning and resolves to the base-directory file, without carry-over.
- Carry-over never modifies, moves or deletes the old file, and nothing is written at load.
- Tests never touch the real `ApplicationData` folder or the test binary folder: they set `BaseDirectoryForTest` and `UserDataRootForTest` to folders under a fresh `Path.GetTempPath()` directory and delete it in `Dispose`.
- `src/Darkraise` and `src/Darkraise.Win32UI` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; the test projects are strict too. Add no warning.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, printWidth 130). Never `dotnet csharpier`.
- Run tests only through `tools/test.sh`; it shuts the build server down. After `tools/warnings.sh`, run `dotnet build-server shutdown`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters), no push, no attribution lines.

## Contracts

- `Darkraise.Settings.SettingsOptions.UserFolderName` — `public string? UserFolderName { get; set; }`. The setter throws `ArgumentException` with `ParamName == "value"` when a non-null value is empty or whitespace, is `.` or `..`, contains `/` or `\`, or contains any character of `Path.GetInvalidFileNameChars()`; the property keeps its previous value when the setter throws. Null is always accepted. Produced by Task 1, consumed by Tasks 2 and 3.
- `Darkraise.Settings.SettingsStore.UserDataRootForTest` and `BaseDirectoryForTest` — `internal string? … { get; set; }`, read once at the first load; null means the real `ApplicationData` and `AppContext.BaseDirectory`. Produced and consumed by Task 2.
- `Darkraise.Win32UI.Application.ApplicationConfiguration.SettingsUserFolderName` — `public string? SettingsUserFolderName { get; set; }`, copied to `SettingsOptions.UserFolderName` when not null by both branches of `SettingsBootstrap.EnsureStore`. Produced by Task 3.

## Assumptions (evidence)

- `Darkraise.Tests` and `Darkraise.Win32UI.Tests` see core's internals: `src/Darkraise/Darkraise.csproj:21-22` (`InternalsVisibleTo`), read 2026-10-12.
- `ISimpleLogger.Information` and `Warning` are extensions that call `Log(LogLevel, message, exception)`: `src/Darkraise/Logging/ISimpleLogger.cs:51-56`, read 2026-10-12.
- `Darkraise.Tests` suppresses CA1707 and CA1861 (`tests/Darkraise.Tests/Darkraise.Tests.csproj:13`); test names with underscores are the house style.
- `tools/warnings.sh core Settings/` and `tools/warnings.sh win32ui Application/` both print `total: 0` at `43e76b94` (ran 2026-10-12), so any warning they print after a task is new.
- `tools/test.sh --project core Darkraise.Tests.Settings` filters on `FullyQualifiedName~Darkraise.Tests.Settings` (`tools/test.sh:64-65`), which selects exactly the `Darkraise.Tests.Settings` namespace; a bare `Settings` would also match unrelated imaging tests.
- Register rows 8 and 103 are closed by the finishing step (dr-superpowers:finishing-a-development-branch reads the `**Items:**` lines and the rows' acceptance cell, spec §7 item 8); no task edits the register.
- The setter's `nameof(value)` satisfies CA2208 in a property setter: unverified — Task 1 Step 6 verifies it with `tools/warnings.sh core Settings/`.
- No external executor lane: `codex-gate usable=false reason=plugin-not-enabled lane=false` (ran 2026-10-12).

## Task index

1. SettingsOptions.UserFolderName with validation
2. SettingsStore resolves the per-user file and carries the old file over
3. Win32UI SettingsUserFolderName pass-through and CHANGELOG

---

### Task 1: SettingsOptions.UserFolderName with validation

**Files:**
- Modify: `src/Darkraise/Settings/SettingsOptions.cs`
- Test: `tests/Darkraise.Tests/Settings/SettingsUserFolderNameTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: `SettingsOptions.UserFolderName` (Contracts).

**Items:** 103

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Settings/SettingsUserFolderNameTests.cs`:

```csharp
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsUserFolderNameTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    public void UserFolderName_RejectsANameThatIsNotOnePathSegment(string name)
    {
        AssertRejected(name);
    }

    // Not an InlineData row: a NUL inside a serialized theory row is fragile in test discovery.
    [Fact]
    public void UserFolderName_RejectsANulCharacter()
    {
        AssertRejected("a\0b");
    }

    private static void AssertRejected(string name)
    {
        var options = new SettingsOptions { UserFolderName = "Kept" };

        var ex = Assert.Throws<ArgumentException>(() =>
        {
            options.UserFolderName = name;
        });

        Assert.Equal("value", ex.ParamName);
        Assert.Equal("Kept", options.UserFolderName);
    }

    [Fact]
    public void UserFolderName_AcceptsAPlainNameAndNull()
    {
        var options = new SettingsOptions { UserFolderName = "Darkraise.Probe-1" };
        Assert.Equal("Darkraise.Probe-1", options.UserFolderName);

        options.UserFolderName = null;
        Assert.Null(options.UserFolderName);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core SettingsUserFolderName`
Expected: the build fails with CS0117 (`'SettingsOptions' does not contain a definition for 'UserFolderName'`).

- [ ] **Step 3: Write the implementation**

Replace the whole of `src/Darkraise/Settings/SettingsOptions.cs` with:

```csharp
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
    /// </summary>
    public IJsonTypeInfoResolver? TypeInfoResolver { get; set; }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh --project core SettingsUserFolderName`
Expected: 8 passed, 0 failed.

- [ ] **Step 5: Format**

Run: `csharpier format src/Darkraise/Settings/SettingsOptions.cs tests/Darkraise.Tests/Settings/SettingsUserFolderNameTests.cs`
Expected: it reports the two files checked. If it changed either file, rerun Step 4's command once and confirm it still passes.

- [ ] **Step 6: Check warnings**

Run: `tools/warnings.sh core Settings/; dotnet build-server shutdown`
Expected: `total: 0`. If CA2208 fires on `nameof(value)`, stop and report it rather than changing the parameter name: the Contracts entry fixes `ParamName == "value"`.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise/Settings/SettingsOptions.cs tests/Darkraise.Tests/Settings/SettingsUserFolderNameTests.cs
git commit -m "feat(settings): add the UserFolderName option"
```

### Task 2: SettingsStore resolves the per-user file and carries the old file over

**Files:**
- Modify: `src/Darkraise/Settings/SettingsStore.cs` (`EnsureLoaded`, plus two seams and a resolver beside it)
- Test: `tests/Darkraise.Tests/Settings/SettingsStoreUserFolderTests.cs` (create)

**Interfaces:**
- Consumes: `SettingsOptions.UserFolderName` (Contracts).
- Produces: `SettingsStore.UserDataRootForTest`, `SettingsStore.BaseDirectoryForTest` (Contracts).

**Items:** 8, 103

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Settings/SettingsStoreUserFolderTests.cs`:

```csharp
using System.Text;
using Darkraise.Logging;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsStoreUserFolderTests : IDisposable
{
    private const string Folder = "DrSettingsProbe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "drsettings_" + Guid.NewGuid().ToString("N"));
    private readonly string _baseDir;
    private readonly string _userRoot;

    public SettingsStoreUserFolderTests()
    {
        _baseDir = Path.Combine(_root, "app");
        _userRoot = Path.Combine(_root, "user");
        Directory.CreateDirectory(_baseDir);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    private string BaseFile => Path.Combine(_baseDir, "settings.json");

    private string UserFile => Path.Combine(_userRoot, Folder, "settings.json");

    private sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Entries.Add((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    private SettingsStore Store(SettingsOptions options, ISimpleLogger? logger = null) =>
        new(options, logger) { BaseDirectoryForTest = _baseDir, UserDataRootForTest = _userRoot };

    private static void Write(string path, string name, int count)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""{ "prefs": { "name": "{{name}}", "count": {{count}} } }""", Encoding.UTF8);
    }

    [Fact]
    public void NeitherOption_ResolvesBesideTheExecutable()
    {
        Assert.Equal(BaseFile, Store(new SettingsOptions()).ResolvedPath);
    }

    [Fact]
    public void UserFolderName_ResolvesUnderTheUserDataRoot()
    {
        Assert.Equal(UserFile, Store(new SettingsOptions { UserFolderName = Folder }).ResolvedPath);
    }

    [Fact]
    public void FilePath_WinsOverUserFolderName_AndCarriesNothingOver()
    {
        Write(BaseFile, "old", 3);
        string path = Path.Combine(_root, "explicit", "settings.json");

        var store = Store(new SettingsOptions { FilePath = path, UserFolderName = Folder });

        Assert.Equal(path, store.ResolvedPath);
        Assert.Equal("", store.Section<Prefs>().Settings.Name);
    }

    [Fact]
    public void EmptyUserDataRoot_WarnsAndStaysBesideTheExecutable()
    {
        Write(BaseFile, "old", 3);
        var logger = new RecordingLogger();
        var store = new SettingsStore(new SettingsOptions { UserFolderName = Folder }, logger)
        {
            BaseDirectoryForTest = _baseDir,
            UserDataRootForTest = "",
        };

        Assert.Equal(BaseFile, store.ResolvedPath);
        Assert.Equal("old", store.Section<Prefs>().Settings.Name);
        Assert.Contains(
            logger.Entries,
            e => e.Level == LogLevel.Warning && e.Message.Contains(BaseFile, StringComparison.Ordinal)
        );
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public void CarryOver_ReadsTheOldFile_SaveWritesThePerUserFile_OldFileUnchanged()
    {
        Write(BaseFile, "old", 3);
        byte[] before = File.ReadAllBytes(BaseFile);
        var logger = new RecordingLogger();
        var store = Store(new SettingsOptions { UserFolderName = Folder }, logger);

        var prefs = store.Section<Prefs>().Settings;

        Assert.Equal(("old", 3), (prefs.Name, prefs.Count));
        Assert.True(store.Contains("prefs"));
        Assert.Equal(UserFile, store.ResolvedPath);
        Assert.False(File.Exists(UserFile));
        Assert.Single(
            logger.Entries,
            e =>
                e.Level == LogLevel.Information
                && e.Message.Contains(BaseFile, StringComparison.Ordinal)
                && e.Message.Contains(UserFile, StringComparison.Ordinal)
        );

        prefs.Count = 4;
        store.Save();

        var reloaded = new SettingsStore(new SettingsOptions { FilePath = UserFile }).Section<Prefs>().Settings;
        Assert.Equal(("old", 4), (reloaded.Name, reloaded.Count));
        Assert.Equal(before, File.ReadAllBytes(BaseFile));
    }

    [Fact]
    public void PerUserFile_WinsOverTheOldFile()
    {
        Write(BaseFile, "old", 3);
        Write(UserFile, "new", 7);
        var logger = new RecordingLogger();

        var prefs = Store(new SettingsOptions { UserFolderName = Folder }, logger).Section<Prefs>().Settings;

        Assert.Equal(("new", 7), (prefs.Name, prefs.Count));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public void UnreadableOldFile_GivesDefaults_AndWarnsWithItsPath()
    {
        File.WriteAllText(BaseFile, "{ not json", Encoding.UTF8);
        var logger = new RecordingLogger();
        var store = Store(new SettingsOptions { UserFolderName = Folder }, logger);

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        Assert.Equal(UserFile, store.ResolvedPath);
        Assert.Contains(
            logger.Entries,
            e => e.Level == LogLevel.Warning && e.Message.Contains(BaseFile, StringComparison.Ordinal)
        );
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project core SettingsStoreUserFolder`
Expected: the build fails with CS0117 for `BaseDirectoryForTest` and `UserDataRootForTest`.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Settings/SettingsStore.cs`, replace the whole `EnsureLoaded` method with the block below. It keeps the double-checked lock, the `_json` initialisation and the catch filter of the current method; what changes is that the path comes from `ResolvePaths`, that a missing resolved file falls back to the carry-over file, and that the log lines name the file actually read.

```csharp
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

            if (!string.Equals(source, _resolvedPath, StringComparison.Ordinal))
            {
                _logger?.Information($"Settings carried over from {source}; saves go to {_resolvedPath}.");
            }

            try
            {
                var text = File.ReadAllText(source, Encoding.UTF8);
                _document = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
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
```

Leave `ResolvedPath`, `SaveCore` and every other member unchanged: `SaveCore` already writes `_resolvedPath` and creates its directory.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core Darkraise.Tests.Settings`
Expected: every test in the `Darkraise.Tests.Settings` namespace passes, including the 7 new ones and the unchanged `SettingsStoreTests`; 0 failed.

- [ ] **Step 5: Format and check warnings**

Run: `csharpier format src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Tests/Settings/SettingsStoreUserFolderTests.cs`
Then: `tools/warnings.sh core Settings/; dotnet build-server shutdown`
Expected: `total: 0`. If csharpier changed either file, rerun Step 4's command once and confirm it still passes.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Tests/Settings/SettingsStoreUserFolderTests.cs
git commit -m "feat(settings): resolve and carry over a user folder"
```

### Task 3: Win32UI SettingsUserFolderName pass-through and CHANGELOG

**Files:**
- Modify: `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs` (the `SettingsFilePath` property)
- Modify: `src/Darkraise.Win32UI/Application/SettingsBootstrap.cs` (`EnsureStore`)
- Test: `tests/Darkraise.Win32UI.Tests/SettingsBootstrapTests.cs`
- Modify: `CHANGELOG.md` (`## [Unreleased]` → `### Added`)

**Interfaces:**
- Consumes: `SettingsOptions.UserFolderName` (Contracts).
- Produces: `ApplicationConfiguration.SettingsUserFolderName` (Contracts).

**Items:** 103

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Append these two tests inside the `SettingsBootstrapTests` class in `tests/Darkraise.Win32UI.Tests/SettingsBootstrapTests.cs`, after `EnsureStore_ConfigPathOverridesARegisteredPath`. Neither loads the store, so neither touches the disk.

```csharp
    [Fact]
    public void EnsureStore_PassesTheUserFolderNameToANewStore()
    {
        var container = new ServiceContainer();

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration { SettingsUserFolderName = "DrSettingsProbe" },
            ZoomStateJsonContext.Default
        );

        Assert.Equal("DrSettingsProbe", container.GetRequiredService<SettingsOptions>().UserFolderName);
    }

    [Fact]
    public void EnsureStore_PassesTheUserFolderNameToARegisteredStore()
    {
        var container = new ServiceContainer();
        container.AddSettings();

        SettingsBootstrap.EnsureStore(
            container,
            new ApplicationConfiguration { SettingsUserFolderName = "DrSettingsProbe" },
            ZoomStateJsonContext.Default
        );

        Assert.Equal("DrSettingsProbe", container.GetRequiredService<SettingsOptions>().UserFolderName);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui SettingsBootstrap`
Expected: the build fails with CS0117 (`'ApplicationConfiguration' does not contain a definition for 'SettingsUserFolderName'`).

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs`, replace

```csharp
    /// <summary>Optional settings file path. Null = next to the executable (AppContext.BaseDirectory/settings.json).</summary>
    public string? SettingsFilePath { get; set; }
```

with

```csharp
    /// <summary>Optional settings file path, which wins over <see cref="SettingsUserFolderName"/>. Null = the per-user file
    /// when <see cref="SettingsUserFolderName"/> is set, otherwise next to the executable
    /// (AppContext.BaseDirectory/settings.json).</summary>
    public string? SettingsFilePath { get; set; }

    /// <summary>Opts in to a per-user settings file, <c>ApplicationData/&lt;name&gt;/settings.json</c>
    /// (<see cref="Darkraise.Settings.SettingsOptions.UserFolderName"/>): while it does not exist, the settings file
    /// next to the executable is loaded as its starting point and left unchanged. Null keeps the file next to the
    /// executable.</summary>
    public string? SettingsUserFolderName { get; set; }
```

In `src/Darkraise.Win32UI/Application/SettingsBootstrap.cs`, in `EnsureStore`, add the user-folder copy right after each `SettingsFilePath` copy. The new-store branch becomes:

```csharp
            container.AddSettings(o =>
            {
                if (config.SettingsFilePath is not null)
                    o.FilePath = config.SettingsFilePath;
                if (config.SettingsUserFolderName is not null)
                    o.UserFolderName = config.SettingsUserFolderName;
                o.Marshal = MessageLoop.Invoke;
                o.TypeInfoResolver = Combine(resolvers, null);
            });
```

and the registered-store branch becomes:

```csharp
            var options = container.GetRequiredService<SettingsOptions>();
            if (config.SettingsFilePath is not null)
                options.FilePath = config.SettingsFilePath;
            if (config.SettingsUserFolderName is not null)
                options.UserFolderName = config.SettingsUserFolderName;
            options.Marshal ??= MessageLoop.Invoke;
            options.TypeInfoResolver = Combine(resolvers, options.TypeInfoResolver);
```

In `CHANGELOG.md`, add this bullet as the first entry under `## [Unreleased]` → `### Added`:

```markdown
- `SettingsOptions.UserFolderName` and `ApplicationConfiguration.SettingsUserFolderName`: opt in to a per-user
  settings file, `ApplicationData/<name>/settings.json`, which starts from an existing `settings.json` beside the
  executable and leaves that file unchanged. The default stays beside the executable.
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui Bootstrap`
Expected: every test whose name contains `Bootstrap` passes (`SettingsBootstrapTests` with the 2 new ones, `ThemeBootstrapTests`, `ZoomBootstrapTests`, `ApplicationBootstrapperScanTests`); 0 failed. Theme and zoom bootstrap tests are included on purpose: they go through `SettingsBootstrap.EnsureStore` too.

- [ ] **Step 5: Format and check warnings**

Run: `csharpier format src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs src/Darkraise.Win32UI/Application/SettingsBootstrap.cs tests/Darkraise.Win32UI.Tests/SettingsBootstrapTests.cs`
Then: `tools/warnings.sh win32ui Application/; dotnet build-server shutdown`
Expected: `total: 0`. If csharpier changed a file, rerun Step 4's command once and confirm it still passes.

- [ ] **Step 6: Run the core settings tests once more**

Run: `tools/test.sh --project core Darkraise.Tests.Settings`
Expected: 0 failed (Task 3 touched no core file; this confirms the branch end state).

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Application/ApplicationConfiguration.cs src/Darkraise.Win32UI/Application/SettingsBootstrap.cs tests/Darkraise.Win32UI.Tests/SettingsBootstrapTests.cs CHANGELOG.md
git commit -m "feat(win32ui): pass the settings user folder through"
```
