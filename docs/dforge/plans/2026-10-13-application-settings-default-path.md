# ApplicationSettings Default Path Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `ApplicationSettings<T>` with no file path keeps `{AppName}.config` beside the executable, carries an old working-directory file over read-only, keeps an unparsable file aside before it can be overwritten, and is marked obsolete in favour of `SettingsStore`.

**Architecture:** The public constructor delegates to an internal constructor taking the base and working directories (the test seam). `Load` reads the resolved file, else the old working-directory file, else defaults, and on those two latter routes writes the starting settings to the resolved file as today. A `JsonException` on the resolved file copies it to `{path}.corrupt-{UTC yyyyMMdd-HHmmss}` first. `[Obsolete]` with one shared message goes on the class and its four `AddApplicationSettings` overloads.

**Tech Stack:** C# / .NET 10, System.Text.Json, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-10-13-application-settings-default-path-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — two of three tasks are heavy (risk 3, data loss); the controller runs on Sonnet and each task's **Implementer:** line picks its own agent

**Plan review:** 2026-10-13 — dr-superpowers:judge-opus — executability 18 / coherence 18 / coverage 18 / assumptions 17 (round 1)

**Parallelism:** sequential — the spec's execution strategy: Task 2 edits the method Task 1 writes, Task 3 the same class

## Global Constraints

- An explicit `filePath` (non-null) behaves exactly as today: used as given, a relative path resolves against the working directory, no carry-over.
- With a null `filePath` the file is `Path.Combine(AppContext.BaseDirectory, $"{AppDomain.CurrentDomain.FriendlyName}.config")`; the old file is `Path.Combine(Directory.GetCurrentDirectory(), <same name>)`.
- The old file is never written, moved, renamed, deleted or copied, whether it parses or not.
- The constructor keeps writing the starting settings when the resolved file did not exist; exceptions from that write propagate as today.
- Tests never change the process working directory and never write under the real base directory: they use folders under a fresh `Path.GetTempPath()` directory, deleted in `Dispose`, through the internal constructor.
- `src/Darkraise` builds with `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended` and `IsAotCompatible`; the test project is strict too. Add no warning.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, printWidth 130). Never `dotnet csharpier`.
- Run tests only through `tools/test.sh`; it shuts the build server down. After `tools/warnings.sh`, run `dotnet build-server shutdown`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters), no push, no attribution lines.

## Contracts

- `Darkraise.Settings.ApplicationSettings<TSettings>` internal constructor — `internal ApplicationSettings(string? filePath, string baseDirectory, string workingDirectory)`; the public `ApplicationSettings(string? filePath = null)` calls it with `AppContext.BaseDirectory` and `Directory.GetCurrentDirectory()`. Produced by Task 1, consumed by Tasks 2 and 3 (tests).
- `ApplicationSettings<TSettings>.Read` — `private static TSettings Read(string path)` in Task 1; Task 2 changes it to `private static TSettings Read(string path, bool keepCorruptCopy)`. Private to the class.
- Test file `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs` — class `ApplicationSettingsTests` with fields `_root`, `_base`, `_work`, the static `FileName`, the nested `Prefs` class and the helper `WriteJson(string path, string json)` returning the written bytes. Created by Task 1; Tasks 2 and 3 add `[Fact]` methods to it. It opens with `#pragma warning disable CS0618` so Task 3's `[Obsolete]` raises nothing in it.
- `Darkraise.Settings.ApplicationSettingsRegistration.ObsoleteMessage` — `internal const string`, the text of spec §5. Produced and consumed by Task 3.

## Assumptions (evidence)

- `Darkraise.Tests` sees core's internals: `src/Darkraise/Darkraise.csproj:21` (`InternalsVisibleTo Include="Darkraise.Tests"`), read 2026-10-13.
- `Assert.SkipUnless(bool, string)` is the xUnit v3 skip used in this suite: `tests/Darkraise.Tests/Imaging/Formats/AtomicFileTests.cs:92`, read 2026-10-13.
- `tools/warnings.sh core Settings/` printed `total: 0` at `61533e6e` (ran 2026-10-13), so any warning it prints after a task is new.
- `tools/test.sh --project core Darkraise.Tests.Settings` filters on `FullyQualifiedName~Darkraise.Tests.Settings` (the settings user-folder plan's evidence, `tools/test.sh:64-65`).
- No code in `src`, `samples` or `tests` constructs `ApplicationSettings<T>` or calls `AddApplicationSettings` (rg over the framework, darkfoto and darkraise-modder, 2026-10-13), so Task 3's `[Obsolete]` raises CS0618 nowhere but the new test file, which suppresses it.
- Deliberate deviation from spec §2: its "different file" comparison is redundant by construction and is not coded. When the old path is the resolved file, step 1 of `Load` already read it if it exists, and if it does not exist step 2's `File.Exists` is false too. The two acceptance 4 tests (Task 1) only show that the resolved file wins when the paths coincide (including a case-only difference on Windows); they cannot fail for want of a comparison, because none is needed.
- A `<see cref>` to an obsolete type raises no CS0618 (`SettingsStore.cs` crefs only `IApplicationSettings{T}`, read 2026-10-13); unverified for the registration's own crefs — Task 3 Step 5 verifies it with `tools/build.sh`.
- `DateTime.ToString` with `CultureInfo.InvariantCulture` keeps the Gregorian calendar and ASCII digits in the corrupt-copy name under any current culture.
- Register row 137 is closed by the finishing step (spec §8 item 11, `**Items:**` lines); no task edits the register.
- No external executor lane: `codex-gate usable=false reason=plugin-not-enabled lane=false` (ran 2026-10-13).

## Task index

1. Default beside the executable with read-only carry-over
2. Keep an unparsable settings file aside
3. Deprecate ApplicationSettings for SettingsStore

---

### Task 1: Default beside the executable with read-only carry-over

**Files:**
- Modify: `src/Darkraise/Settings/ApplicationSettings.cs` (constructor and `Load`)
- Test: `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: the internal constructor, `Read(string path)` and the test file (Contracts).

**Items:** 137

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`:

```csharp
#pragma warning disable CS0618 // ApplicationSettings<T> is obsolete; these tests pin its behaviour until it is removed.
using System.Text;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class ApplicationSettingsTests : IDisposable
{
    private static readonly string FileName = $"{AppDomain.CurrentDomain.FriendlyName}.config";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "drappsettings_" + Guid.NewGuid().ToString("N"));
    private readonly string _base;
    private readonly string _work;

    public ApplicationSettingsTests()
    {
        _base = Directory.CreateDirectory(Path.Combine(_root, "base")).FullName;
        _work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    private sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    private static byte[] WriteJson(string path, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    [Fact]
    public void NoFiles_CreatesTheFileBesideTheExecutable_AndNothingInTheWorkingDirectory()
    {
        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(Path.Combine(_base, FileName)));
        Assert.Empty(Directory.GetFiles(_work));
    }

    [Fact]
    public void OnlyTheOldFile_IsCarriedOver_AndNeverChanged()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old","count":3}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("old", settings.Settings.Name);
        Assert.Equal(3, settings.Settings.Count);
        Assert.Contains("\"old\"", File.ReadAllText(Path.Combine(_base, FileName)), StringComparison.Ordinal);

        settings.Settings.Name = "changed";
        settings.Save();

        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
        Assert.Equal("changed", new ApplicationSettings<Prefs>(null, _base, _work).Settings.Name);
    }

    [Fact]
    public void BothFiles_TheFileBesideTheExecutableWins()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old"}""");
        WriteJson(Path.Combine(_base, FileName), """{"name":"new"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("new", settings.Settings.Name);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
    }

    [Fact]
    public void WorkingDirectoryIsTheBaseDirectory_LoadsTheOneFile()
    {
        WriteJson(Path.Combine(_base, FileName), """{"name":"same"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _base);

        Assert.Equal("same", settings.Settings.Name);
        Assert.Single(Directory.GetFiles(_base));
    }

    [Fact]
    public void WorkingDirectoryDiffersOnlyInCase_OnWindows_LoadsTheOneFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows paths ignore letter case");
        WriteJson(Path.Combine(_base, FileName), """{"name":"same"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _base.ToUpperInvariant());

        Assert.Equal("same", settings.Settings.Name);
        Assert.Single(Directory.GetFiles(_base));
    }

    [Fact]
    public void ExplicitPath_IgnoresAndNeverTouchesTheOldFile()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old"}""");
        var explicitPath = Path.Combine(_root, "explicit.json");

        var settings = new ApplicationSettings<Prefs>(explicitPath, _base, _work);
        settings.Save();

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(explicitPath));
        Assert.False(File.Exists(Path.Combine(_base, FileName)));
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
    }

    [Fact]
    public void UnparsableOldFile_IsLeftAlone_AndNotCopied()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name": "half""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(Path.Combine(_base, FileName)));
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
        Assert.Empty(Directory.GetFiles(_work, "*.corrupt-*"));
        Assert.Empty(Directory.GetFiles(_base, "*.corrupt-*"));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project core Darkraise.Tests.Settings.ApplicationSettingsTests --timeout 600`
Expected: the build fails with CS1729 (no constructor of `ApplicationSettings<Prefs>` takes 3 arguments). Paste the error lines in the report.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Settings/ApplicationSettings.cs`:

(a) Below `private readonly string _filePath;` add:

```csharp
    private readonly string? _oldFilePath;
```

(b) Replace the whole public constructor, from its `/// <summary>` (`Creates a new ApplicationSettings instance.`) to its closing brace, with:

```csharp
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
```

(c) Replace the whole `Load` method, including the two `[UnconditionalSuppressMessage]` attributes above it, with:

```csharp
    // Until the file beside the executable exists, the file the old default wrote in the working directory is the
    // starting point. It is only read: the first write goes to _filePath, so the carry-over happens once.
    private TSettings Load()
    {
        if (File.Exists(_filePath))
        {
            return Read(_filePath);
        }

        var settings = _oldFilePath is not null && File.Exists(_oldFilePath) ? Read(_oldFilePath) : new TSettings();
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
    private static TSettings Read(string path)
    {
        try
        {
            var content = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<TSettings>(content, JsonOptions) ?? new TSettings();
        }
        catch (JsonException)
        {
            // If deserialization fails, return default settings
            return new TSettings();
        }
    }
```

Leave `Save`, `SaveAsync`, `SaveInternal` and the atomic-write helpers unchanged.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise/Settings/ApplicationSettings.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`
Run: `tools/test.sh --project core Darkraise.Tests.Settings --timeout 600`
Expected: 0 failed; the seven `ApplicationSettingsTests` pass (on Windows none is skipped). Paste the totals line.
Run: `tools/warnings.sh core Settings/` then `dotnet build-server shutdown`
Expected: `total: 0`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Settings/ApplicationSettings.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs
git commit -m "fix(settings): keep ApplicationSettings by the exe" -m "With no file path, ApplicationSettings<T> resolved {AppName}.config
against the working directory, so an app launched from another folder
read and wrote a different file. Resolve it beside the executable and
read an old working-directory file once as the starting settings,
never changing it."
```

### Task 2: Keep an unparsable settings file aside

**Files:**
- Modify: `src/Darkraise/Settings/ApplicationSettings.cs` (`Load`, `Read`, class `<remarks>`, one `using`)
- Test: `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs` (add one test)

**Interfaces:**
- Consumes: the internal constructor, `Read(string path)` and the test file (Contracts).
- Produces: `Read(string path, bool keepCorruptCopy)` (Contracts).

**Items:** 137

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`, add this method after `UnparsableOldFile_IsLeftAlone_AndNotCopied`:

```csharp
    [Fact]
    public void UnparsableFile_IsCopiedAside_AndTheCopySurvivesASave()
    {
        var path = Path.Combine(_base, FileName);
        var corrupt = WriteJson(path, """{"name": "half""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);
        Assert.Equal("", settings.Settings.Name);
        settings.Settings.Name = "fresh";
        settings.Save();

        var copy = Assert.Single(Directory.GetFiles(_base, FileName + ".corrupt-*"));
        Assert.Equal(corrupt, File.ReadAllBytes(copy));
        Assert.Contains("\"fresh\"", File.ReadAllText(path), StringComparison.Ordinal);
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core Darkraise.Tests.Settings.ApplicationSettingsTests --timeout 600`
Expected: `UnparsableFile_IsCopiedAside_AndTheCopySurvivesASave` fails at `Assert.Single` (no `.corrupt-*` file); the other seven pass. Paste the failure lines.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise/Settings/ApplicationSettings.cs`:

(a) Add `using System.Globalization;` to the usings, keeping them sorted (`System.Diagnostics.CodeAnalysis`, `System.Globalization`, `System.Text`, `System.Text.Json`).

(b) In the class `<remarks>`, after the sentence ending `the reflection here is suppressed locally instead.`, add before `</remarks>`:

```csharp
/// <para>
/// A settings file that fails to parse is copied to <c>{path}.corrupt-{UTC yyyyMMdd-HHmmss}</c> before defaults are used,
/// so the next save cannot destroy the only copy. A failed copy is ignored silently.
/// </para>
```

(c) In `Load`, change `return Read(_filePath);` to `return Read(_filePath, keepCorruptCopy: true);` and change `Read(_oldFilePath)` to `Read(_oldFilePath, keepCorruptCopy: false)`.

(d) Replace the `Read` method body and signature (keep its two attributes) with:

```csharp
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
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise/Settings/ApplicationSettings.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`
Run: `tools/test.sh --project core Darkraise.Tests.Settings --timeout 600`
Expected: 0 failed; all eight `ApplicationSettingsTests` pass, including `UnparsableOldFile_IsLeftAlone_AndNotCopied`. Paste the totals line.
Mutation check: change `keepCorruptCopy: false` in `Load` to `true`, rerun the same command, expect `UnparsableOldFile_IsLeftAlone_AndNotCopied` to fail at the `_work` `Assert.Empty`, paste the failure line, then revert the mutation and rerun to green.
Run: `tools/warnings.sh core Settings/` then `dotnet build-server shutdown`
Expected: `total: 0`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Settings/ApplicationSettings.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs
git commit -m "fix(settings): keep an unparsable settings file" -m "ApplicationSettings<T> loaded defaults for a file that failed to parse,
and the next save replaced it, destroying the user's settings. Copy it
to {path}.corrupt-{UTC timestamp} first."
```

### Task 3: Deprecate ApplicationSettings for SettingsStore

**Files:**
- Modify: `src/Darkraise/Settings/ApplicationSettingsRegistration.cs`
- Modify: `src/Darkraise/Settings/ApplicationSettings.cs` (one attribute)
- Modify: `CHANGELOG.md`
- Modify: `CLAUDE.md`
- Test: `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs` (add one test)

**Interfaces:**
- Consumes: the test file (Contracts).
- Produces: `ApplicationSettingsRegistration.ObsoleteMessage` (Contracts).

**Items:** 137

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`, add `using System.Reflection;` above `using System.Text;`, and add this method at the end of the class:

```csharp
    [Fact]
    public void TheClassAndItsRegistration_AreObsolete_PointingAtSettingsStore()
    {
        var members = new List<MemberInfo> { typeof(ApplicationSettings<>) };
        members.AddRange(
            typeof(ApplicationSettingsRegistration)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == nameof(ApplicationSettingsRegistration.AddApplicationSettings))
        );

        Assert.Equal(5, members.Count);
        Assert.All(
            members,
            m =>
                Assert.Contains(
                    "AddSettingsSection<T>()",
                    m.GetCustomAttribute<ObsoleteAttribute>()?.Message ?? "",
                    StringComparison.Ordinal
                )
        );
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core Darkraise.Tests.Settings.ApplicationSettingsTests --timeout 600`
Expected: `TheClassAndItsRegistration_AreObsolete_PointingAtSettingsStore` fails in `Assert.All` (no `ObsoleteAttribute`); the other eight pass. Paste the failure lines.

- [ ] **Step 3: Write the implementation**

(a) In `src/Darkraise/Settings/ApplicationSettingsRegistration.cs`, add as the first member of the class:

```csharp
    internal const string ObsoleteMessage =
        "ApplicationSettings<T> is superseded by SettingsStore: register AddSettings() and AddSettingsSection<T>(), which "
        + "default beside the executable, support a per-user folder and are NativeAOT safe. The file format differs (one "
        + "sectioned settings.json), so moving an existing file is a manual step.";
```

Put `[Obsolete(ObsoleteMessage)]` on its own line directly above each of the four `public static IServiceRegistry AddApplicationSettings` declarations (above the `[RequiresUnreferencedCode(...)]` attribute on the one that has it).

Replace each of the three occurrences of `Optional file path for the settings file. Defaults to "{AppName}.config".` with `Optional file path for the settings file. Defaults to <c>{AppName}.config</c> beside the executable (<c>AppContext.BaseDirectory</c>).`

(b) In `src/Darkraise/Settings/ApplicationSettings.cs`, add `[Obsolete(ApplicationSettingsRegistration.ObsoleteMessage)]` on its own line directly above the existing `[SuppressMessage(` attribute of the class.

(c) In `CHANGELOG.md`, replace these lines (the end of the `### Changed` section under `[Unreleased]`):

```markdown
- `TriggerManager.Stop` called from an action running on the manager's own message thread
  (`TriggerOptions.UseThreadPool = false`) returns at once instead of waiting 5 s for itself.

### Removed
```

with:

```markdown
- `TriggerManager.Stop` called from an action running on the manager's own message thread
  (`TriggerOptions.UseThreadPool = false`) returns at once instead of waiting 5 s for itself.
- `ApplicationSettings<T>` with no file path keeps `{AppName}.config` beside the executable
  (`AppContext.BaseDirectory`) instead of the current working directory. While that file does not exist, an existing
  `{AppName}.config` in the working directory is read as the starting settings and never changed; pass
  `filePath: $"{AppDomain.CurrentDomain.FriendlyName}.config"` to keep the old location. A file that fails to parse is
  copied to `{path}.corrupt-<UTC timestamp>` before defaults replace it.

### Deprecated

- `ApplicationSettings<T>` and `AddApplicationSettings`: use `AddSettings()` and `AddSettingsSection<T>()`
  (`SettingsStore`), which default beside the executable, support a per-user folder and are NativeAOT safe. The file
  format differs (one sectioned `settings.json`), so moving an existing file is a manual step.

### Removed
```

(d) In `CLAUDE.md`, replace the line

```markdown
- **Settings/** - `IApplicationSettings<T>`, `ApplicationSettings<T>` (JSON persistence). DI: `AddApplicationSettings<T>()`.
```

with

```markdown
- **Settings/** - `SettingsStore` (one sectioned `settings.json`, AOT-safe), `IApplicationSettings<T>`. DI: `AddSettings()`, `AddSettingsSection<T>()`. `ApplicationSettings<T>` / `AddApplicationSettings<T>()` are obsolete.
```

and in its `### Application Settings` example replace

```csharp
container.AddApplicationSettings<MySettings>();  // or with custom path
```

with

```csharp
container.AddSettings(o => o.UserFolderName = "MyApp");  // omit for settings.json beside the executable
container.AddSettingsSection<MySettings>();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise/Settings/ApplicationSettings.cs src/Darkraise/Settings/ApplicationSettingsRegistration.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs`
Run: `tools/test.sh --project core Darkraise.Tests.Settings --timeout 600`
Expected: 0 failed; all nine `ApplicationSettingsTests` pass. Paste the totals line.

- [ ] **Step 5: Verify the whole build and the core suite**

Run: `tools/build.sh`
Expected: `errors: 0  warnings: 0` (no CS0618 anywhere: nothing outside the new test file uses the obsolete members). Paste the summary line.
Run: `tools/test.sh --project core --timeout 1500` in the background, waited on with the Monitor tool.
Expected: 0 failed. Paste the totals line.
Run: `tools/warnings.sh core Settings/` then `dotnet build-server shutdown`
Expected: `total: 0`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Settings/ApplicationSettings.cs src/Darkraise/Settings/ApplicationSettingsRegistration.cs tests/Darkraise.Tests/Settings/ApplicationSettingsTests.cs CHANGELOG.md CLAUDE.md
git commit -m "refactor(settings): deprecate ApplicationSettings" -m "SettingsStore (AddSettings, AddSettingsSection<T>) covers the same job
beside the executable, with a per-user folder and NativeAOT safety.
Mark ApplicationSettings<T> and AddApplicationSettings obsolete and
record the default-path change in the CHANGELOG."
```
