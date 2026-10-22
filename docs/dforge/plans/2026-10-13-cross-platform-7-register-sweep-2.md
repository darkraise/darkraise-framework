# Cross-platform spec 7 — register sweep 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Clear the eleven framework rows spec 7 assigns (87, 88, 98, 105, 106, 107, 108, 109, 110, 111, 112) in one branch, then record them in the CHANGELOG and the register.

**Architecture:** Waves 1 to 3 run three tasks each, in their own worktrees, owning disjoint files: the application lifecycle and AOT start-up, automation, imaging and the test hosts. Waves 4 to 6 run one task each, because each holds something the others would disturb: a thread-join change (risk 3), the demo app, the real clipboard. Waves 7 to 9 run serially in the framework checkout on the merged branch: the thread-cap measurement on an idle machine, the CHANGELOG, then the acceptance run and the register.

**Tech Stack:** .NET 10 SDK (`net10.0`, `net10.0-windows`), C# latest, xUnit v3 on Microsoft Testing Platform, Direct2D, Git Bash, PowerShell 7, `rg`, csharpier, git worktrees.

**Spec:** docs/superpowers/specs/2026-10-13-cross-platform-7-register-sweep-2-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the plan runs parallel waves (spec §10), which only the subagent controller can do.

**Plan review:** 2026-10-13 — dr-superpowers:judge-opus — executability 12 / coherence 16 / coverage 14 / assumptions 12 (round 1)

**Parallelism:** waves — 1-3 | 4-6 | 7-9 | 10 | 11 | 12 | 13 | 14 | 15

**Integration check:** `bash tools/build.sh && bash tools/test.sh --project core,win32ui --exclude-trait Category=Corpus`

**Worktree setup:** none

## Global Constraints

- Repository `FW` = `C:/Repositories/Personal/darkraise-framework`. darkfoto and darkraise-modder are not edited by this plan.
- Branch: before wave 1 the controller creates the in-place branch `feat/cross-platform-7-sweep` in `FW` from `master` (at or after `8c8f22a2`). Tasks 1 to 12 work in the worktree their dispatch names; every path below is relative to that worktree's root, and a task edits no file outside its **Files** block. Tasks 13, 14 and 15 work in `FW` itself, on the merged branch.
- Ledger directory `L` = `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2` (git-ignored, absolute, so a worktree task writes to the same place). Shell state does not persist between Bash calls: a call that uses `L` defines it first and runs `mkdir -p "$L"`.
- **Lane commands.** Tasks 1 to 10 never run `tools/test.sh`, `tools/build.sh`, `tools/bench-imaging.sh`, `tools/app.sh` or `dotnet build-server shutdown`: those kill test processes and build servers by name, so in one lane they would kill another lane's run. From the worktree root they use only these:
  - `CBUILD`: `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj --disable-build-servers --nologo -v q 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'`. Expected: prints nothing.
  - `CTEST <text>`: `timeout 1800 tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests.exe --no-ansi --filter "FullyQualifiedName~<text>" 2>&1 | grep -aE '^failed |^\s+(total|failed|succeeded|skipped):|^\s+(Assert\.|Expected|Actual)'`. Read `failed: 0`. Run `CBUILD` first, because `CTEST` does not build.
  - `WBUILD`: the same as `CBUILD` for `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`.
  - `WTEST <text>`: the same as `CTEST` for `tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.exe`.
  - `SBUILD <csproj>`: the same as `CBUILD` for the named project.
  - Task 7 may also run `tools/capture.sh --no-build` (it kills only demo processes it started, and no other task in its wave runs the demo). Tasks 11 and 12 run alone in their waves and may run `tools/capture.sh` and `tools/test.sh` as their steps say.
- **How lane tests stay apart:** each lane builds in its own worktree without build servers; every temporary file or directory a new test creates has a fresh GUID in its name. A test that fails because a machine-wide resource is busy (the clipboard, a global hotkey, the foreground window) is run once more alone; if it passes alone, the report notes a concurrent-run collision and the task continues. A worktree may lack the Git LFS corpus, so no lane runs a `Category=Corpus` class.
- **Serial tasks (13 to 15)** in `FW`: `BUILD` = `bash tools/build.sh` (read the `errors: N  warnings: N` line); `SUITES` = `bash tools/test.sh --project all`, started as a background Bash task with a 5400000 ms timeout and waited for with the Monitor tool. After any `dotnet build` or test outside the `tools/` scripts, run `dotnet build-server shutdown`.
- **Tests never create a real popup or window HWND**; use the existing `*ForTest` seams. Theme tests carry `[Collection("ThemeManager")]`. A test that writes `DataTemplateBinder`'s static registries joins `[Collection("ThemeManager")]` too, as `AppShellRegistrationTests` does.
- **TDD:** every step that says "red first" runs the new test before the fix and pastes the failing line into the task report. A test that pins existing behaviour is checked red by the mutation its task names, applied, run and reverted, with both outputs in the report.
- **Suppressions:** no task adds a `[SuppressMessage]`, `#pragma warning disable`, `NoWarn` entry or `.editorconfig` line. Task 7 removes one `UnconditionalSuppressMessage` attribute.
- **Public API:** only the changes in Contract C4 are made. No other public or protected name, signature or type changes.
- **Formatting:** run `csharpier format` (the standalone CLI, never `dotnet csharpier`; width 130) on every `.cs` file a task created or changed, before its commit. In a worktree csharpier skips git-ignored folders, so pass an empty ignore file: `: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"`. In `FW` drop the `--ignore-path` part.
- **Comments:** only those the plan's code carries. Never name a task, a lane, a register row, a spec or this plan in a comment. Edit `.csproj`, `.md` and `.ps1` files with the Edit tool.
- **Commits** are local and conventional (`<type>(<scope>): <subject>`, 50 characters max, imperative). Never push, never merge by hand. `docs/superpowers/` is git-ignored; only Task 15 adds a file there, with `git add -f`.
- **Register evidence (Contract C2):** the last step of each of Tasks 1 to 13 appends one line to `L/register-notes.md`.
- Line numbers are those of `master` at `8c8f22a2`. They shift as tasks land: find a site by the quoted text, never by the number alone.

## Contracts

- **C1 — Non-root app shell registration** (Task 4 produces; Task 7 consumes): `Darkraise.Win32UI.Mvvm.DataTemplateBinder.RegisterAppShellAot<TShell>() where TShell : AppShellViewModel`, public static, returns `void`. It maps `TShell` to the framework's `AppShellView` in both `_bindings` and `_aotFactories`. `RunAot` calls the same mapping for a root `AppShellViewModel` that has no AOT factory, so an application calls this only for a shell that is not its root.
- **C2 — Register evidence** (Tasks 1 to 13 write; Task 15 reads): `L/register-notes.md`, one line per entry, `<row> | <sha7> | <one-line evidence>`, where `<sha7>` is `git rev-parse --short HEAD` after the task's last commit.
- **C3 — Thread-cap timings** (Task 13 writes; Task 15 reads): `L/thread-cap.md`, four lines `<suite> <setting> <run> <seconds>` per suite (`core` and `win32ui`, setting `default` or `16`, run `1` or `2`), then one line per suite `<suite> kept` or `<suite> not kept`, then `processors <N>`.
- **C4 — Public changes for the CHANGELOG** (Task 14 writes them):
  - `ScreenCapture.CaptureWindow` and the window overloads of `ImageFinder.Find`, `FindAll` and `Wait` name their `CaptureOptions` parameter `options` (was `flags`); `OcrFinder.Find`, `Recognize`, `Wait` and `FindAll` name it `captureOptions` (was `captureFlags`) (Task 2).
  - `DarkraiseApplication` disposes itself when `Run`/`RunAot` returns, including the second-instance early return (Task 1).
  - The JPEG, TIFF and GIF `CodecDescriptor`s take `CanDecode` and `CanEncode` from the registered `IImageCodecBackend`; without one both are false (Task 3).
  - `DataTemplateBinder.RegisterAppShellAot<TShell>()` (new); `RunAot` binds a root `AppShellViewModel` to `AppShellView` and registers `ShellContentPage`; `DataTemplateBinder.CreateViewWithInstance` uses a view's `RegisterAot` factory when one exists (Task 4).
  - A script's logger is not recreated after its teardown (Task 5).
  - `TriggerManager.Stop` called on its own message thread returns without waiting for itself (Task 10).
  - `Image` and `Avatar` draw their picture in offscreen captures (`Window.CaptureClient`, `ControlRasterizer`), which refuse retained bitmaps (Task 11).

## Assumptions (evidence)

- The 13 IL2026/IL3050 warnings come from three sites, measured on 2026-10-13 with `dotnet build <sample> --no-incremental` of each sample: `Program.cs` `new App().Run()` in all four samples (two each), `ShowcaseWindows.cs` `DataTemplateBinder.CreateViewWithInstance(vm)` in both showcases (two each), and `MvvmDemos.cs:195` `DataTemplateBinder.CreateViewForModel(vm)` in the demo (one).
- Every view model the four samples create has a public parameterless constructor and no constructor parameters (`rg "public \w+ViewModel\("`, 2026-10-13), and every view they register has no explicit constructor, so `RegisterAot`'s `new()` constraint holds.
- `DialogService.ShowCustomAsync` is the only framework path besides `NavigationHost` that creates a view from a view model (`rg CreateViewForModel|CreateViewWithInstance src/Darkraise.Win32UI`, 2026-10-13); the demo calls it only inside sample code text (`MvvmDemos.cs:44`).
- `D2DFactoryManager.Shutdown` releases process-wide factories (`D2DFactoryManager.cs:98-109`), so Task 1's test seam excludes it; `StopForwardListener` returns at once when no listener started (`DarkraiseApplication.cs:288-289`).
- `ScriptBase`'s trigger actions run on the thread pool (`TriggerOptions.UseThreadPool` defaults to `true`, `TriggerOptions.cs:21`; `TriggerManager.ExecuteAction`), so its Ctrl+X never self-joins; the spec's one-off timing of that path (§4 item 3) is replaced by this code evidence, recorded in row 108's note.
- `TileBufferPool.Dispose` is empty (`TileBufferPool.cs:222`: "arrays are GC-collected; scratch owned by EngineRuntime") and `TileStore` is not `IDisposable`, so the export tests' undisposed stores leak nothing; Task 9 records row 112's item as closed without a change instead of adding dispose calls (a deviation from spec §5 item 3, recorded in spec §14).
- Row 107's test calls `Logger` after `Dispose` from the test thread instead of from a body that outlives the 5 s wait (spec §4 item 5): both reach the same `Logger` getter after `Teardown` has run, and the direct form needs no 5 s wait (recorded in spec §14).
- The core suite's skips: 17 static `[Fact(Skip = "Skipped upstream")]` in `UpstreamPlayer10Tests.cs` and one dynamic `Assert.SkipUnless(File.Exists("/dev/full"), ...)` in `IoErrorsTests.cs:80`, which skips on Windows (`rg Skip tests/Darkraise.Tests`, 2026-10-13). unverified that the latter is the 18th — Task 9 verifies it.
- `PngFixture.EveryTypeDepthAndInterlace()` and `TransparencyVariants()` already return tuple enumerables whose element order matches the theory parameters (`PngFixture.cs:37`, `:48`); xUnit v3's `MemberData` accepts tuple rows. unverified on this suite — Task 8 verifies it by comparing case counts before and after.
- The capture contexts are built with `renderTargetManager: null` on purpose (`Window.cs:2379-2382`, `ControlRasterizer.cs:76-79`: a retained bitmap cached against a render target released on return would outlive its device), and `Direct2DDrawingContext.CreateRetainedBitmap` throws `NotSupportedException` there (`Direct2DDrawingContext.cs:1781-1782`). Task 11 therefore keeps refusing retained bitmaps and draws the CPU pixels per frame (spec §6 item 2's second option).
- Spec §11 item 2's `tools/warnings.sh core|win32ui adds nothing` is checked by Task 15's build: `Darkraise` and `Darkraise.Win32UI` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` (CLAUDE.md, Project Configuration), so a new warning there is a build error, and Task 15 also greps the build output for any warning in a file this branch changed.
- Task 1's tests call `ReleaseApplication` directly; that `RunCore` calls it (and `Dispose` on the second-instance return) is checked by the task review. The process-wide `D2DFactoryManager.Shutdown` now runs after the forward listener stops and the guard is released, which no other teardown step depends on.
- Task 7 assumes Git Bash `timeout` ends a Windows GUI process with exit 124, and that a start-up exception exits the sample at once; `DruiDemoViewModel` is created nowhere, so its view is not registered.
- Plan review round 1 scored executability 12 and assumptions 12 (borderline): every Important finding was fixed (Tasks 2, 3, 5, 12, 15), and no Critical finding was raised, so no further round runs.
- No external executor is available (`codex-gate usable=false reason=plugin-not-enabled lane=false`, 2026-10-13).

## Task index

1. Application disposes itself when its run ends
2. CaptureOptions parameters named for their type
3. JPEG, TIFF and GIF descriptors follow the backend
4. RunAot binds app shells and uses AOT factories
5. Script logger stays released after teardown
6. Fault isolation tests scoped to the other writer
7. The four AOT samples start through RunAot
8. PNG test data and PSD test imports
9. The 18th core skip and orphans.ps1
10. TriggerManager.Stop from its own thread
11. Offscreen captures draw images
12. Clipboard contention test flake
13. Thread cap, measured
14. CHANGELOG
15. Acceptance run and register

---

### Task 1: Application disposes itself when its run ends

**Files:**
- Modify: `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`
- Create: `tests/Darkraise.Win32UI.Tests/DarkraiseApplicationTeardownTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (dispose on exit); C2 line for row 88

**Items:** 88

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/DarkraiseApplicationTeardownTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;

[Collection("MessageLoop")]
public class DarkraiseApplicationTeardownTests
{
    private sealed class CountingApp : DarkraiseApplication
    {
        public int DisposeCalls;

        protected override void ConfigureServices(IServiceRegistry services) { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCalls++;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public void ReleaseApplication_DisposesTheApplicationOnce()
    {
        var app = new CountingApp();

        app.ReleaseApplication(instanceGuard: null);

        Assert.Equal(1, app.DisposeCalls);
    }

    [Fact]
    public void Dispose_AfterTheRunReleasedTheApplication_IsHarmless()
    {
        var app = new CountingApp();
        app.ReleaseApplication(instanceGuard: null);

        var thrown = Record.Exception(app.Dispose);

        Assert.Null(thrown);
        Assert.Equal(2, app.DisposeCalls);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail (red first)**

Run: `WBUILD`
Expected: a CS1061 error naming `ReleaseApplication`. Paste it into the report.

- [ ] **Step 3: Move the teardown into `ReleaseApplication` and dispose at the end of every run**

In `DarkraiseApplication.cs`, replace the whole `finally` block at the end of `RunCore`, from `        finally` through its closing brace and the method's closing brace:

```csharp
        finally
        {
            // Persistence teardown — framework-controlled (NOT in the overridable OnExit, which a
            // subclass could override without calling base).
            if (_settingsStore is not null)
            {
                ThemeManager.TokensChanged -= OnThemeChanged;
                _detachZoomPersistence?.Invoke();
                _settingsSaveCts?.Cancel();
                _settingsStore.Save();
            }

            // Cleanup
            OnExit();
            UnwireExceptionHandling();
            Container.Dispose();

            D2DFactoryManager.Shutdown();
            // Before the guard is released, so a new primary never finds a pipe a dying one still owns.
            StopForwardListener();
            instanceGuard?.Dispose();
        }
    }
```

with:

```csharp
        finally
        {
            ReleaseApplication(instanceGuard);
            D2DFactoryManager.Shutdown();
        }
    }

    // Everything the application owns, released in teardown order. The process-wide Direct2D shutdown stays in
    // RunCore, after this, so a test can run it without releasing factories other tests are drawing with.
    internal void ReleaseApplication(SingleInstanceGuard? instanceGuard)
    {
        // Persistence teardown — framework-controlled (NOT in the overridable OnExit, which a
        // subclass could override without calling base).
        if (_settingsStore is not null)
        {
            ThemeManager.TokensChanged -= OnThemeChanged;
            _detachZoomPersistence?.Invoke();
            _settingsSaveCts?.Cancel();
            _settingsStore.Save();
        }

        OnExit();
        UnwireExceptionHandling();
        // Null until RunCore has created it.
        Container?.Dispose();

        // Before the guard is released, so a new primary never finds a pipe a dying one still owns.
        StopForwardListener();
        instanceGuard?.Dispose();
        Dispose();
    }
```

In the single-instance early return of `RunCore`, replace:

```csharp
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                return; // another instance is already running
```

with:

```csharp
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                Dispose();
                return; // another instance is already running
```

Replace the public `Dispose()` summary line:

```csharp
    /// <summary>Releases the cancellation source of the debounced settings save.</summary>
```

with:

```csharp
    /// <summary>
    /// Releases what the application owns. <see cref="Run()"/> and <see cref="RunAot()"/> call it when the run ends,
    /// so a later call is harmless; an override of <see cref="Dispose(bool)"/> must tolerate a second call.
    /// </summary>
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `WBUILD`, then `WTEST DarkraiseApplicationTeardownTests`, then `WTEST ApplicationExceptionHandlingTests`, then `WTEST ForwardedArgumentsTests`.
Expected: `WBUILD` prints nothing; each `WTEST` reads `failed: 0`, the first with `total: 2`.

- [ ] **Step 5: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Win32UI.Tests/DarkraiseApplicationTeardownTests.cs
git commit -m "fix(win32ui): dispose the application after a run"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "88 | $(git rev-parse --short HEAD) | RunCore and the second-instance return dispose the application; DarkraiseApplicationTeardownTests (2). ContextMenu: see Task 1 report" >> "$L/register-notes.md"
```

- [ ] **Step 6: Trace an open context menu at exit (spec §3 item 3)**

Read how an open `MenuPopup` is closed when its owner window is destroyed: start from `MenuPopup` (its `Owner*` handling, `CloseAll`, light dismiss on deactivation) and `Window`'s `WM_DESTROY` and `WM_ACTIVATE` handling (`rg -n "WM_DESTROY|WM_ACTIVATE|CloseAll|LightDismiss" src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/Window.cs`). Write the answer, with the `file:line` that closes it or the statement that nothing does, as one more line:

```bash
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2
echo "88 | - | open menu at exit: <closed by FILE:LINE (mechanism) | not closed: one popup per process exit, recorded not fixed>" >> "$L/register-notes.md"
```

Write exactly one of the two alternatives, filled from what the code shows. No code changes in this step.

---

### Task 2: CaptureOptions parameters named for their type

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Screen/ScreenCapture.cs`
- Modify: `src/Darkraise.Win32UI/Automation/Screen/ImageFinder.cs`
- Modify: `src/Darkraise.Win32UI/Automation/Ocr/OcrFinder.cs`
- Modify: `samples/Darkraise.AutomationHelper/Models/ImageSearchConfig.cs`
- Modify: `samples/Darkraise.AutomationHelper/ViewModels/ImageFinderViewModel.cs`
- Modify: `samples/Darkraise.AutomationHelper/Views/ImageFinderView.xaml`
- Create: `tests/Darkraise.Win32UI.Tests/Automation/CaptureOptionsParameterTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (parameter renames); C2 line for row 87

**Items:** 87

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/Automation/CaptureOptionsParameterTests.cs`:

```csharp
using System.Reflection;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;

namespace Darkraise.Win32UI.Tests.Automation;

public class CaptureOptionsParameterTests
{
    [Fact]
    public void EveryPublicCaptureOptionsParameter_IsNamedForItsType()
    {
        var names = new[] { typeof(ScreenCapture), typeof(ImageFinder), typeof(OcrFinder) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .SelectMany(m => m.GetParameters())
            .Where(p => p.ParameterType == typeof(CaptureOptions))
            .Select(p => p.Name!)
            .Distinct()
            .Order()
            .ToArray();

        Assert.Equal(new[] { "captureOptions", "options" }, names);
    }
}
```

- [ ] **Step 2: Run it to verify it fails (red first)**

Run: `WBUILD`, then `WTEST CaptureOptionsParameterTests`
Expected: FAIL; the actual value lists `captureFlags` and `flags`. Paste the `Actual` line.

- [ ] **Step 3: Rename the parameters**

`ScreenCapture.cs`, in `CaptureWindow`:
- `/// <param name="flags">Capture method.</param>` → `/// <param name="options">Capture method.</param>`
- `CaptureOptions flags = CaptureOptions.Default` → `CaptureOptions options = CaptureOptions.Default`
- `return flags switch` → `return options switch`

`ImageFinder.cs`:
- the three lines `CaptureOptions flags = CaptureOptions.Default,` (in `Find`, `FindAll` and `Wait` window overloads) → `CaptureOptions options = CaptureOptions.Default,`
- both `ScreenCapture.CaptureWindow(window, subRect, flags)` → `ScreenCapture.CaptureWindow(window, subRect, options)`
- `() => Find(window, image, subRect, tolerance, flags, cancellationToken),` → `() => Find(window, image, subRect, tolerance, options, cancellationToken),`

`OcrFinder.cs`: replace every `captureFlags` with `captureOptions` (the four parameters of `Find`, `Recognize`, `Wait` and `FindAll`, their uses, and the named argument `captureFlags: captureFlags` in `Wait`, which becomes `captureOptions: captureOptions`), and change `/// <param name="captureFlags">Screen capture flags.</param>` to `/// <param name="captureOptions">Screen capture method.</param>`. Check with `rg -n "captureFlags|CaptureOptions flags" src/Darkraise.Win32UI` — expected: no output.

`samples/Darkraise.AutomationHelper/Models/ImageSearchConfig.cs`:
- `CaptureOptions _captureFlags = CaptureOptions.Default;` → `CaptureOptions _captureOptions = CaptureOptions.Default;`
- replace the `CaptureFlags` property with:

```csharp
    public CaptureOptions CaptureOptions
    {
        get => _captureOptions;
        set
        {
            if (Set(ref _captureOptions, value))
                Changed?.Invoke();
        }
    }
```

`samples/Darkraise.AutomationHelper/ViewModels/ImageFinderViewModel.cs`:
- `var flags = SearchConfig.CaptureFlags;` → `var options = SearchConfig.CaptureOptions;`
- `match = ImageFinder.Find(_targetWindow, _template.ImageData, subRect, tolerance, flags);` → `match = ImageFinder.Find(_targetWindow, _template.ImageData, subRect, tolerance, options);`
- replace

```csharp
        var flagsPart =
            SearchConfig.CaptureFlags != CaptureOptions.Default ? $", flags: CaptureOptions.{SearchConfig.CaptureFlags}" : "";
```

with

```csharp
        var optionsPart =
            SearchConfig.CaptureOptions != CaptureOptions.Default ? $", options: CaptureOptions.{SearchConfig.CaptureOptions}" : "";
```

- replace every `{flagsPart}` with `{optionsPart}` (seven generated lines), and in the comment `// Full-screen overloads — subRect/flags not supported on area overload` change `subRect/flags` to `subRect/options`.

`samples/Darkraise.AutomationHelper/Views/ImageFinderView.xaml` (WPF; a stale binding fails silently at run time): `SelectedItem="{Binding SearchConfig.CaptureFlags}"` → `SelectedItem="{Binding SearchConfig.CaptureOptions}"`.

Check with `rg -n "CaptureFlags|flagsPart" samples/Darkraise.AutomationHelper` — expected: no output. (Other `flags` names in the helper, such as `WindowFinderViewModel` and `Services/CodeGenerator.cs`, are `FindWindowOptions` and stay.)

- [ ] **Step 4: Run the test and build the helper**

Run: `WBUILD`, then `WTEST CaptureOptionsParameterTests`, then `WTEST ImageFinderTests`, then `SBUILD samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj`
Expected: builds print nothing; both `WTEST` read `failed: 0`.

- [ ] **Step 5: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/Automation samples/Darkraise.AutomationHelper tests/Darkraise.Win32UI.Tests/Automation/CaptureOptionsParameterTests.cs
git commit -m "refactor(automation): name CaptureOptions parameters"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "87 | $(git rev-parse --short HEAD) | flags -> options (ScreenCapture, ImageFinder), captureFlags -> captureOptions (OcrFinder), helper emits options:; CaptureOptionsParameterTests" >> "$L/register-notes.md"
```

---

### Task 3: JPEG, TIFF and GIF descriptors follow the backend

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/CodecRegistry.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Formats/OpenAsyncTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Formats/CodecRegistrySystemRowsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (descriptor flags); C2 line for row 105

**Items:** 105

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Imaging/Formats/CodecRegistrySystemRowsTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class CodecRegistrySystemRowsTests
{
    [Fact]
    public void WithoutABackend_JpegTiffAndGif_NeitherDecodeNorEncode()
    {
        var codecs = new CodecRegistry();

        Assert.Equal((false, false), Flags(codecs, FileFormat.Jpeg));
        Assert.Equal((false, false), Flags(codecs, FileFormat.Tiff));
        Assert.Equal((false, false), Flags(codecs, FileFormat.Gif));
    }

    // The stub's sets differ from every row of the old fixed table, so only flags read from the backend pass.
    [Fact]
    public void WithABackend_JpegTiffAndGif_FollowItsFormatSets()
    {
        var codecs = new CodecRegistry([], new StubBackend());

        Assert.Equal((true, false), Flags(codecs, FileFormat.Jpeg));
        Assert.Equal((false, true), Flags(codecs, FileFormat.Tiff));
        Assert.Equal((true, true), Flags(codecs, FileFormat.Gif));
        Assert.Equal((true, true), Flags(codecs, FileFormat.Png)); // a built-in row ignores the backend
    }

    private static (bool Decode, bool Encode) Flags(CodecRegistry codecs, FileFormat format)
    {
        var row = codecs.All.Single(d => d.Format == format);
        return (row.CanDecode, row.CanEncode);
    }

    private sealed class StubBackend : IImageCodecBackend
    {
        public IReadOnlySet<FileFormat> DecodeFormats { get; } = new HashSet<FileFormat> { FileFormat.Jpeg, FileFormat.Gif };

        public IReadOnlySet<FileFormat> EncodeFormats { get; } = new HashSet<FileFormat> { FileFormat.Tiff, FileFormat.Gif };

        public SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct) =>
            throw new NotSupportedException();

        public byte[] EncodeJpeg(
            ReadOnlySpan<byte> pixels,
            SizeI size,
            int quality,
            ChromaSubsampling subsampling,
            MetadataCarry metadata
        ) => throw new NotSupportedException();

        public byte[] EncodeTiff(
            ReadOnlySpan<byte> pixels,
            SizeI size,
            TileFormat format,
            TiffCompression compression,
            MetadataCarry metadata
        ) => throw new NotSupportedException();

        public bool IsHeifDecoderInstalled() => false;
    }
}
```

- [ ] **Step 2: Run them to verify they fail (red first)**

Run: `CBUILD`, then `CTEST CodecRegistrySystemRowsTests`
Expected: both FAIL. `WithoutABackend_…` reads `(True, True)` for JPEG; `WithABackend_…` reads `(True, True)` for JPEG where it expects `(True, False)`. Paste both failing lines.

- [ ] **Step 3: Derive the system rows from the backend**

In `CodecRegistry.cs`, in the three-argument constructor, replace `var builtIn = BuildDescriptors();` with `var builtIn = BuildDescriptors(systemCodecs);`. Leave `Validate(IReadOnlyList<IImageCodecPlugin> plugins) => Validate(plugins, BuildDescriptors())` unchanged.

Replace the whole `BuildDescriptors` method at the end of the file:

```csharp
    private static ImmutableArray<CodecDescriptor> BuildDescriptors() =>
        [
            new(FileFormat.Dfp, [".dfp"], true, true, CodecSource.BuiltIn),
            new(FileFormat.Jpeg, [".jpg", ".jpeg"], true, true, CodecSource.WicInbox),
            new(FileFormat.Png, [".png"], true, true, CodecSource.BuiltIn),
            new(FileFormat.Tiff, [".tif", ".tiff"], true, true, CodecSource.WicInbox),
            new(FileFormat.Bmp, [".bmp"], true, false, CodecSource.BuiltIn), // decode only: nothing in the engine writes a BMP
            new(FileFormat.Gif, [".gif"], true, false, CodecSource.WicInbox), // animated GIF write is Stage 9
            // Decode only — nothing in this build writes a PSD. Advertising the extension claims every
            // .psd, including the colour modes the decoder refuses; a named refusal a user can act on
            // beats a drop the shell silently ignores.
            new(FileFormat.Psd, [".psd"], true, false, CodecSource.BuiltIn),
        ];
```

with:

```csharp
    private static ImmutableArray<CodecDescriptor> BuildDescriptors(IImageCodecBackend? systemCodecs = null) =>
        [
            new(FileFormat.Dfp, [".dfp"], true, true, CodecSource.BuiltIn),
            SystemRow(FileFormat.Jpeg, [".jpg", ".jpeg"], systemCodecs),
            new(FileFormat.Png, [".png"], true, true, CodecSource.BuiltIn),
            SystemRow(FileFormat.Tiff, [".tif", ".tiff"], systemCodecs),
            new(FileFormat.Bmp, [".bmp"], true, false, CodecSource.BuiltIn), // decode only: nothing in the engine writes a BMP
            SystemRow(FileFormat.Gif, [".gif"], systemCodecs), // animated GIF write is Stage 9
            // Decode only — nothing in this build writes a PSD. Advertising the extension claims every
            // .psd, including the colour modes the decoder refuses; a named refusal a user can act on
            // beats a drop the shell silently ignores.
            new(FileFormat.Psd, [".psd"], true, false, CodecSource.BuiltIn),
        ];

    // JPEG, TIFF and GIF decode and encode only through the host's system codec backend, so a host without one
    // lists them as neither. The probe still recognises their bytes, so opening one is refused by name.
    private static CodecDescriptor SystemRow(
        FileFormat format,
        ImmutableArray<string> extensions,
        IImageCodecBackend? systemCodecs
    ) =>
        new(
            format,
            extensions,
            systemCodecs?.DecodeFormats.Contains(format) ?? false,
            systemCodecs?.EncodeFormats.Contains(format) ?? false,
            CodecSource.WicInbox
        );
```

- [ ] **Step 4: Update the portable capability test**

In `OpenAsyncTests.cs`, `CodecRegistry_All_ExposesExpectedCapabilities` builds `new CodecRegistry()` with no backend. Replace:

```csharp
        var gif = Single(codecs, FileFormat.Gif);
        Assert.True(gif.CanDecode);
        Assert.False(gif.CanEncode); // animated GIF write is Stage 9
        Assert.Contains(".gif", gif.Extensions);
```

with:

```csharp
        var gif = Single(codecs, FileFormat.Gif);
        Assert.False(gif.CanDecode); // GIF comes only from a system codec backend, and this registry has none
        Assert.False(gif.CanEncode);
        Assert.Contains(".gif", gif.Extensions);
```

and replace:

```csharp
        foreach (var fmt in new[] { FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Bmp })
            Assert.True(Single(codecs, fmt).CanDecode);
```

with:

```csharp
        Assert.True(Single(codecs, FileFormat.Bmp).CanDecode);
```

- [ ] **Step 5: Run the codec tests**

Run: `CBUILD`, then `CTEST CodecRegistrySystemRowsTests`, then `CTEST OpenAsyncTests`, then `CTEST CodecPluginRegistryTests`, then `CTEST PluginProbeTests`, then `CTEST WebPOpenTests`
Expected: `CBUILD` prints nothing; every `CTEST` reads `failed: 0`. Then `rg -n "CanDecode|CanEncode" tests/Darkraise.Win32UI.Tests` — expected: no output (no Windows test asserts these flags).

- [ ] **Step 6: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise/Imaging/Formats/CodecRegistry.cs tests/Darkraise.Tests/Imaging/Formats/OpenAsyncTests.cs tests/Darkraise.Tests/Imaging/Formats/CodecRegistrySystemRowsTests.cs
git commit -m "fix(imaging): derive system codec rows from the backend"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "105 | $(git rev-parse --short HEAD) | JPEG/TIFF/GIF CanDecode and CanEncode from IImageCodecBackend.DecodeFormats/EncodeFormats; CodecRegistrySystemRowsTests (2)" >> "$L/register-notes.md"
```

---

### Task 4: RunAot binds app shells and uses AOT factories

**Files:**
- Modify: `src/Darkraise.Win32UI/Mvvm/DataTemplateBinder.cs`
- Modify: `src/Darkraise.Win32UI/Application/ApplicationBootstrapper.cs`
- Modify: `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs` (the `RunAot()` doc comment only)
- Create: `tests/Darkraise.Win32UI.Tests/AotShellBindingTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C1; C4 (RunAot shell binding, `RegisterAppShellAot`, `CreateViewWithInstance`); C2 line for row 106

**Items:** 106

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

`DarkraiseApplication.cs` is also in Task 1's Files, but Task 1 runs in wave 1 and this task in wave 2, and this task edits only the `RunAot()` summary, which Task 1 does not touch.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/AotShellBindingTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

// Shares the ThemeManager collection with the other tests that write DataTemplateBinder's static registries.
[Collection("ThemeManager")]
public class AotShellBindingTests
{
    public AotShellBindingTests() => ThemeManager.Initialize();

    private sealed class RootShell : AppShellViewModel
    {
        public RootShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private sealed class SecondShell : AppShellViewModel
    {
        public SecondShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private sealed class OwnViewShell : AppShellViewModel { }

    private sealed class OwnShellView : ViewBase<OwnViewShell>
    {
        protected override Control BuildView(OwnViewShell vm) => new Panel();
    }

    private sealed class UnmappedPageViewModel : DarkraiseScreen { }

    [Fact]
    public void BindAotShell_BindsARootShellToAppShellView()
    {
        var shell = new RootShell();

        ApplicationBootstrapper.BindAotShell(shell);

        Assert.IsType<AppShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(shell).View);
    }

    [Fact]
    public void BindAotShell_KeepsAViewTheApplicationRegistered()
    {
        DataTemplateBinder.RegisterAot<OwnViewShell, OwnShellView>();
        var shell = new OwnViewShell();

        ApplicationBootstrapper.BindAotShell(shell);

        Assert.IsType<OwnShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(shell).View);
    }

    [Fact]
    public void RegisterAppShellAot_BindsANonRootShell()
    {
        DataTemplateBinder.RegisterAppShellAot<SecondShell>();

        Assert.IsType<AppShellView>(DataTemplateBinder.CreateRegisteredViewWithInstance(new SecondShell()).View);
    }

    [Fact]
    public void ConfigureAot_RegistersTheShellContentPageFactory()
    {
        var config = new ApplicationConfiguration { UseReflectionBootstrap = false, RootViewModelFactory = _ => new RootShell() };
        using var container = new ServiceContainer();

        new ApplicationBootstrapper().ConfigureAot(config, container);

        Assert.True(DataTemplateBinder.HasAotFactory(typeof(ShellContentPage)));
    }

    [Fact]
    public void CreateViewWithInstance_UsesARegisteredAotFactory()
    {
        var root = new Panel();
        var view = new object();
        DataTemplateBinder.SetAotFactoryForTest(typeof(UnmappedPageViewModel), _ => (root, view));

        var created = DataTemplateBinder.CreateViewWithInstance(new UnmappedPageViewModel());

        Assert.Same(root, created.Root);
        Assert.Same(view, created.View);
    }
}
```

- [ ] **Step 2: Run them to verify they fail (red first)**

Run: `WBUILD`
Expected: CS0117/CS1061 errors naming `BindAotShell`, `RegisterAppShellAot`, `HasAotFactory` and `SetAotFactoryForTest`. Paste them.

- [ ] **Step 3: Add the binder members**

In `DataTemplateBinder.cs`, insert after the `RegisterAot<TViewModel, TView>()` method:

```csharp
    /// <summary>
    /// Binds an <see cref="AppShellViewModel"/> subclass to the framework's <see cref="AppShellView"/> for a NativeAOT
    /// application. <see cref="RegisterAot{TViewModel,TView}"/> cannot express this, because <see cref="AppShellView"/>
    /// is a view of the base class. <c>RunAot</c> binds the root shell itself; call this for a shell that is not the root.
    /// </summary>
    public static void RegisterAppShellAot<TShell>()
        where TShell : AppShellViewModel => RegisterAppShellAot(typeof(TShell));

    internal static void RegisterAppShellAot(Type shellType)
    {
        _bindings[shellType] = typeof(AppShellView);
        _aotFactories[shellType] = viewModel =>
        {
            var view = new AppShellView();
            view.Initialize((AppShellViewModel)viewModel);
            return (view.Root, view);
        };
    }

    internal static bool HasAotFactory(Type viewModelType) => _aotFactories.ContainsKey(viewModelType);

    internal static void SetAotFactoryForTest(Type viewModelType, Func<DarkraiseScreen, (Control Root, object View)> factory) =>
        _aotFactories[viewModelType] = factory;
```

In `CreateViewWithInstance(DarkraiseScreen viewModel)`, replace:

```csharp
        ArgumentNullException.ThrowIfNull(viewModel);

        var vmType = viewModel.GetType();
        var viewType = GetViewType(vmType) ?? ViewLocator.ResolveViewType(vmType);
```

with:

```csharp
        ArgumentNullException.ThrowIfNull(viewModel);

        // A view registered for NativeAOT is created by its factory on every path, so the pages and dialogs of an
        // AOT application never reach the reflection below.
        if (_aotFactories.TryGetValue(viewModel.GetType(), out var aotFactory))
            return aotFactory(viewModel);

        var vmType = viewModel.GetType();
        var viewType = GetViewType(vmType) ?? ViewLocator.ResolveViewType(vmType);
```

- [ ] **Step 4: Bind the shell in the AOT bootstrap**

In `ApplicationBootstrapper.cs`, `ConfigureAot`, after the `_rootViewModelFactory = …;` statement, add:

```csharp

        // The shell's content pages are a framework view no application registers itself.
        DataTemplateBinder.RegisterAot<ShellContentPage, ShellContentPageView>();
```

Replace `ShowRootViewAot`:

```csharp
    public Window ShowRootViewAot()
    {
        var rootVm =
            _rootViewModelFactory?.Invoke(_container)
            ?? throw new InvalidOperationException("NativeAOT bootstrap did not produce a root ViewModel.");
        return ShowRootViewCore(rootVm, () => DataTemplateBinder.CreateRegisteredViewWithInstance(rootVm));
    }
```

with:

```csharp
    public Window ShowRootViewAot()
    {
        var rootVm =
            _rootViewModelFactory?.Invoke(_container)
            ?? throw new InvalidOperationException("NativeAOT bootstrap did not produce a root ViewModel.");
        BindAotShell(rootVm);
        return ShowRootViewCore(rootVm, () => DataTemplateBinder.CreateRegisteredViewWithInstance(rootVm));
    }

    // A root AppShellViewModel subclass shows the framework's AppShellView unless the application registered its
    // own view for it.
    internal static void BindAotShell(DarkraiseScreen rootVm)
    {
        if (rootVm is AppShellViewModel && !DataTemplateBinder.HasAotFactory(rootVm.GetType()))
            DataTemplateBinder.RegisterAppShellAot(rootVm.GetType());
    }
```

- [ ] **Step 5: Document it on RunAot**

In `DarkraiseApplication.cs`, replace the `RunAot()` summary:

```csharp
    /// <summary>
    /// Starts an application that has supplied an explicit root factory and explicit
    /// <c>DataTemplateBinder.RegisterAot</c> mappings. This avoids the assembly scanning that
    /// <see cref="Run()"/> retains for convention-based applications.
    /// </summary>
```

with:

```csharp
    /// <summary>
    /// Starts an application that has supplied an explicit root factory and explicit
    /// <c>DataTemplateBinder.RegisterAot</c> mappings. This avoids the assembly scanning that
    /// <see cref="Run()"/> retains for convention-based applications. A root <c>AppShellViewModel</c> binds to the
    /// framework's <c>AppShellView</c> by itself; register any other shell with
    /// <c>DataTemplateBinder.RegisterAppShellAot</c>.
    /// </summary>
```

- [ ] **Step 6: Run the tests**

Run: `WBUILD`, then `WTEST AotShellBindingTests`, then `WTEST AppShellRegistrationTests`, then `WTEST AppShellViewTests`, then `WTEST NavigationHostTests`, then `WTEST DialogService`
Expected: `WBUILD` prints nothing; every `WTEST` reads `failed: 0`, the first with `total: 5`.

- [ ] **Step 7: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/Mvvm/DataTemplateBinder.cs src/Darkraise.Win32UI/Application/ApplicationBootstrapper.cs src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Win32UI.Tests/AotShellBindingTests.cs
git commit -m "feat(win32ui): bind app shells under RunAot"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "106 | $(git rev-parse --short HEAD) | RunAot binds a root shell and ShellContentPage; RegisterAppShellAot<TShell>; CreateViewWithInstance prefers AOT factories; AotShellBindingTests (5)" >> "$L/register-notes.md"
```

---

### Task 5: Script logger stays released after teardown

**Files:**
- Modify: `src/Darkraise.Win32UI/AutomationApp/Script/ScriptBase.cs`
- Modify: `src/Darkraise.Win32UI/AutomationApp/Logging/ScriptLogger.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (logger after teardown); C2 line for row 107

**Items:** 107

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the failing tests**

In `ScriptBaseDisposeTests.cs`, add these two facts at the end of the class, after `Dispose_ReleasesTheLogger`:

```csharp
    [Fact]
    public void Logger_AfterTeardown_IsNotRecreated()
    {
        using var script = new WaitingScript();
        script.Dispose();

        script.TouchLogger();

        Assert.False(script.HasLoggerForTest);
    }

    [Fact]
    public void BodyThreadId_IsResetWhenTheBodyEnds()
    {
        var script = new WaitingScript();
        try
        {
            script.Start();
            Assert.True(script.BodyEntered.Wait(Patience));

            script.Dispose();

            Assert.Equal(-1, script.BodyThreadIdForTest);
        }
        finally
        {
            script.Dispose();
        }
    }
```

In `ScriptBase.cs`, below `internal bool HasLoggerForTest => _logger is not null;`, add the seam the second test reads:

```csharp
    internal int BodyThreadIdForTest => _bodyThreadId;
```

- [ ] **Step 2: Run them to verify they fail (red first)**

Run: `WBUILD`, then `WTEST ScriptBaseDisposeTests`
Expected: `Logger_AfterTeardown_IsNotRecreated` FAILS (`HasLoggerForTest` is true); `BodyThreadId_IsResetWhenTheBodyEnds` FAILS (a thread id, not -1). Paste both.

- [ ] **Step 3: Add a silent logger**

In `ScriptLogger.cs`, change `private readonly ScriptFileSink _fileSink;` to `private readonly ScriptFileSink? _fileSink;`, add after the public constructor:

```csharp
    private ScriptLogger(ISimpleLogger logger, string scriptName)
    {
        _scriptName = scriptName;
        _logger = logger;
    }

    // Writes nothing and opens no file: what a script logs after its teardown has released the real logger.
    internal static ScriptLogger CreateSilent(string scriptName) => new(new SimpleLogger(scriptName), scriptName);
```

and in `Dispose()` change `_fileSink.Dispose();` to `_fileSink?.Dispose();`.

- [ ] **Step 4: Use it after teardown and reset the body thread**

In `ScriptBase.cs`, below `private ScriptLogger? _logger;` add:

```csharp
    private bool _loggerReleased;
```

Replace:

```csharp
    protected ScriptLogger Logger
    {
        get { return _logger ??= new ScriptLogger(GetScriptName()); }
    }
```

with:

```csharp
    protected ScriptLogger Logger
    {
        // After teardown has released the logger, a body that outlived TeardownWait, or the stop continuation, may
        // still log; a new real logger would hold a file handle nothing releases.
        get
        {
            return _loggerReleased ? ScriptLogger.CreateSilent(GetScriptName()) : (_logger ??= new ScriptLogger(GetScriptName()));
        }
    }
```

In `Teardown`, set the flag where the logger is released, after the teardown wait, so what the body and the stop continuation log while teardown waits still reaches the real log. Replace:

```csharp
        _logger?.Dispose();
        _logger = null;
    }

    private void WaitForBody()
```

with:

```csharp
        _loggerReleased = true;
        _logger?.Dispose();
        _logger = null;
    }

    private void WaitForBody()
```

In `StartInnerTask`, inside the `Task.Run` delegate, the body's `try` has three `catch` clauses ending with `catch (Exception ex) { … return new ScriptRunResult { StopReason = StopReason.Failed, … }; }`. Add a `finally` after that last `catch`:

```csharp
                finally
                {
                    _bodyThreadId = -1;
                }
```

- [ ] **Step 5: Run the script tests**

Run: `WBUILD`, then `WTEST ScriptBase`
Expected: `WBUILD` prints nothing; `failed: 0`. The suite includes `Dispose_WhenTheBodyIgnoresCancellation_ReturnsAfterTheBound`, which takes about 5 s.

- [ ] **Step 6: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/AutomationApp tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs
git commit -m "fix(automation): keep a script logger released"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "107 | $(git rev-parse --short HEAD) | once Teardown releases the logger, Logger is a silent ScriptLogger (no file); _bodyThreadId reset in the body's finally; ScriptBaseDisposeTests +2" >> "$L/register-notes.md"
```

---

### Task 6: Fault isolation tests scoped to the other writer

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2 line for row 110

**Items:** 110

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The engine's save writes with scope `engine.SessionId` (a 12-character prefix, `EngineRuntime.cs:71`); a `RecoveryStore` writes with scope `docGuid.ToString("N")` (`RecoveryStore.cs:50`); `VerificationHooks.FaultPoint` matches scope by ordinal equality. `AFaultScopedToOneEngine_IsInvisibleToAnother` stays as it is: it is the positive control for a save fault scoped to an engine.

- [ ] **Step 1: Replace the two unscoped tests**

Delete the methods `ARecoverySnapshot_DoesNotConsume_AnArmedDocumentSaveFault` and `ADocumentSave_DoesNotConsume_AnArmedRecoveryFault`, with the comment lines directly above each (`// The exact theft that produced …` above the first; `// The mirror: the recovery channel …` above the second). Keep the comment that sits above `AFaultScopedToOneEngine_IsInvisibleToAnother`. Add these three tests before `private static async Task<Document> NewDoc`:

```csharp
    // The exact theft that produced the intermittent "Assert.Throws() Failure: No exception was thrown" in
    // AtomicSaveTests: a recovery snapshot ran while a document-save fault was armed and ate the hit. The fault is
    // scoped to the store's own identity, so only a recovery writer that moved onto the save channel can take it.
    [Fact]
    public void ARecoverySnapshot_DoesNotTake_ASaveFaultScopedToItsStore()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 256);
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        var docGuid = Guid.NewGuid();

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{docGuid:N}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            new RecoveryStore(recDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            Directory.Delete(recDir, recursive: true);
        }
    }

    // The mirror: the fault is scoped to the saving engine, so only a document save that moved onto the recovery
    // channel can take it.
    [Fact]
    public async Task ADocumentSave_DoesNotTake_ARecoveryFaultScopedToItsEngine()
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(engine);

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(dfp);
        }
    }

    // The positive control for the first test: a recovery fault scoped to a store fails that store's snapshot.
    [Fact]
    public void ARecoveryFaultScopedToAStore_FailsThatStoresSnapshot()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 256);
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        var docGuid = Guid.NewGuid();

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{docGuid:N}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            Assert.Throws<DiskFullException>(() =>
                new RecoveryStore(recDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null)
            );
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            Directory.Delete(recDir, recursive: true);
        }
    }
```

- [ ] **Step 2: Run them**

Run: `CBUILD`, then `CTEST FaultChannelIsolationTests`
Expected: `CBUILD` prints nothing; `total: 4`, `failed: 0`.

- [ ] **Step 3: Check each cross-channel test red against its mutation**

a. In `src/Darkraise/Imaging/Recovery/RecoveryStore.cs`, change the `AtomicWriteChannel.Recovery` argument of the `current.json` pointer write (the line ending `// live only from here (NFR-07)`) to `AtomicWriteChannel.Save`. Run `CBUILD`, then `CTEST FaultChannelIsolationTests`. Expected: `ARecoverySnapshot_DoesNotTake_ASaveFaultScopedToItsStore` FAILS with `DiskFullException`. Paste it. Revert with `git checkout src/Darkraise/Imaging/Recovery/RecoveryStore.cs`.

b. In `src/Darkraise/Imaging/Formats/DocumentManager.Save.cs`, change `AtomicWriteChannel.Save,` (line ~61) to `AtomicWriteChannel.Recovery,`. Run `CBUILD`, then `CTEST FaultChannelIsolationTests`. Expected: `ADocumentSave_DoesNotTake_ARecoveryFaultScopedToItsEngine` FAILS with `DiskFullException`. Paste it. Revert with `git checkout src/Darkraise/Imaging/Formats/DocumentManager.Save.cs`.

c. Run `git status --short`. Expected: only the test file is modified. Run `CBUILD`, then `CTEST FaultChannelIsolationTests` once more: `failed: 0`.

If a mutation does not turn its test red, stop and report `BLOCKED` with the output: the scope reasoning above is then wrong.

- [ ] **Step 4: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs
git commit -m "test(imaging): scope the fault isolation tests"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "110 | $(git rev-parse --short HEAD) | every arm scoped, cross-channel arms scoped to the writer that must not take them; both red against the channel mutation" >> "$L/register-notes.md"
```

---

### Task 7: The four AOT samples start through RunAot

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Program.cs`
- Modify: `samples/Darkraise.Win32UIDemo/App.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/MvvmDemos.cs`
- Modify: `samples/Darkraise.Win32UIDramlDemo/Program.cs`
- Modify: `samples/Darkraise.Win32UIDramlDemo/App.cs`
- Modify: `samples/Darkraise.Win32UIShowcase/Program.cs`
- Modify: `samples/Darkraise.Win32UIShowcase/App.cs`
- Modify: `samples/Darkraise.Win32UIShowcase/Shared/ShowcaseWindows.cs`
- Modify: `samples/Darkraise.Win32UIDramlShowcase/Program.cs`
- Modify: `samples/Darkraise.Win32UIDramlShowcase/App.cs`
- Modify: `samples/Darkraise.Win32UIDramlShowcase/Shared/ShowcaseWindows.cs`

**Interfaces:**
- Consumes: C1
- Produces: C2 line for row 106

**Items:** 106

**Depends on:** Task 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Record the warnings to remove (red first)**

Run `SBUILD` with `--no-incremental` added, for each of the four sample projects:

```bash
for s in Win32UIDemo Win32UIDramlDemo Win32UIShowcase Win32UIDramlShowcase; do
  timeout 900 dotnet build samples/Darkraise.$s/Darkraise.$s.csproj --no-incremental --disable-build-servers --nologo -v q 2>&1 | grep -E "warning IL(2026|3050)" | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'
done
```

Expected: 13 lines, at `Program.cs` (four samples), `ShowcaseWindows.cs` (two showcases) and `MvvmDemos.cs` (the demo). Paste the count.

- [ ] **Step 2: Every Program.cs calls RunAot**

In each of the four `Program.cs` files, replace `public static void Main() => new App().Run();` with `public static void Main() => new App().RunAot();`.

- [ ] **Step 3: The Win32UI Demo registers its root and its one view**

In `samples/Darkraise.Win32UIDemo/App.cs`, add `using Darkraise.Win32UI.Mvvm;` and `using Darkraise.Win32UIDemo.Views;` to the usings, replace the line `        config.Assemblies = [typeof(App).Assembly];` with:

```csharp
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<ShellViewModel>();
        DataTemplateBinder.RegisterAot<DemoFormViewModel, DemoFormView>();
```

and replace `    protected override void ConfigureServices(IServiceRegistry services) { }` with:

```csharp
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton(_ => new ShellViewModel());
    }
```

In `samples/Darkraise.Win32UIDemo/Demos/MvvmDemos.cs`, delete the attribute above `private static Control HostDemoForm()`:

```csharp
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "DemoFormView ships in this assembly and is registered by the bootstrapper's startup scan."
    )]
```

and in that method replace `var form = DataTemplateBinder.CreateViewForModel(vm)!;` with `var form = DataTemplateBinder.CreateRegisteredViewForModel(vm);`. Leave the sample code text inside the `"""` string unchanged.

- [ ] **Step 4: The Draml Demo registers its root**

In `samples/Darkraise.Win32UIDramlDemo/App.cs`, add `using Darkraise.Win32UIDramlDemo.ViewModels;`, replace `        config.Assemblies = [typeof(App).Assembly];` with:

```csharp
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<ShellViewModel>();
```

and replace `    protected override void ConfigureServices(IServiceRegistry services) { }` with:

```csharp
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton(_ => new ShellViewModel());
    }
```

- [ ] **Step 5: The Win32UI Showcase registers its screens**

In `samples/Darkraise.Win32UIShowcase/App.cs`, add these usings:

```csharp
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.Dashboard.Views;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.Views;
using Darkraise.Win32UIShowcase.Launcher;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Settings.Views;
```

replace `        config.Assemblies = [typeof(App).Assembly];` with:

```csharp
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<LauncherViewModel>();
        DataTemplateBinder.RegisterAot<LauncherViewModel, LauncherView>();
        DataTemplateBinder.RegisterAot<SettingsViewModel, SettingsView>();
        DataTemplateBinder.RegisterAot<OverviewViewModel, OverviewView>();
        DataTemplateBinder.RegisterAot<DataManagerViewModel, DataManagerView>();
        // The dashboard is an app shell in a second window, not the root.
        DataTemplateBinder.RegisterAppShellAot<DashboardShellViewModel>();
```

and replace `    protected override void ConfigureServices(IServiceRegistry services) { }` with:

```csharp
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton(_ => new LauncherViewModel());
        services.AddSingleton(_ => new SettingsViewModel());
        services.AddTransient(_ => new DashboardShellViewModel());
        services.AddTransient(_ => new OverviewViewModel());
        services.AddTransient(_ => new DataManagerViewModel());
    }
```

The lifetimes are those of the view models' `[ViewModel]` attributes (`RootViewModel` and `SettingsViewModel` singleton, the other three transient).

In `samples/Darkraise.Win32UIShowcase/Shared/ShowcaseWindows.cs`, replace `var (root, view) = DataTemplateBinder.CreateViewWithInstance(vm);` with `var (root, view) = DataTemplateBinder.CreateRegisteredViewWithInstance(vm);`.

- [ ] **Step 6: The Draml Showcase registers its screens**

In `samples/Darkraise.Win32UIDramlShowcase/App.cs`, add these usings (the file already has `using Darkraise.Win32UIShowcase.Settings.ViewModels;`):

```csharp
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIDramlShowcase.Dashboard;
using Darkraise.Win32UIDramlShowcase.DataManager;
using Darkraise.Win32UIDramlShowcase.Launcher;
using Darkraise.Win32UIDramlShowcase.Settings;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
```

replace these three lines:

```csharp
        // The reused ViewModels live in .Core (typeof(SettingsViewModel).Assembly), so scan it too —
        // that registers them for DI and lets the ViewLocator resolve the app's shim views.
        config.Assemblies = [typeof(App).Assembly, typeof(SettingsViewModel).Assembly];
```

with:

```csharp
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<LauncherViewModel>();
        DataTemplateBinder.RegisterAot<LauncherViewModel, LauncherView>();
        DataTemplateBinder.RegisterAot<SettingsViewModel, SettingsView>();
        DataTemplateBinder.RegisterAot<DashboardShellViewModel, DashboardShellView>();
        DataTemplateBinder.RegisterAot<DataManagerViewModel, DataManagerView>();
```

and add the registrations to `ConfigureServices`, after `CustomElements.Register();`:

```csharp
        // The view models in .Core, which RunAot does not scan.
        services.AddSingleton(_ => new LauncherViewModel());
        services.AddSingleton(_ => new SettingsViewModel());
        services.AddTransient(_ => new DashboardShellViewModel());
        services.AddTransient(_ => new OverviewViewModel());
        services.AddTransient(_ => new DataManagerViewModel());
```

In `samples/Darkraise.Win32UIDramlShowcase/Shared/ShowcaseWindows.cs`, replace `var (root, view) = DataTemplateBinder.CreateViewWithInstance(vm);` with `var (root, view) = DataTemplateBinder.CreateRegisteredViewWithInstance(vm);`.

- [ ] **Step 7: The warnings are gone**

Run the Step 1 loop again. Expected: no output. Then `SBUILD` each of the four sample projects (without `--no-incremental`). Expected: no output.

- [ ] **Step 8: Every sample starts**

a. The Win32UI Showcase walks its launcher and every app window in both themes, then exits:

```bash
OUT="$TEMP/showcase-$(date +%s)-$RANDOM"; mkdir -p "$OUT"
DRUI_CAPTURE_DIR="$(cygpath -w "$OUT")" timeout 300 samples/Darkraise.Win32UIShowcase/bin/Debug/net10.0-windows/Darkraise.Win32UIShowcase.exe; echo "exit $?"
ls "$OUT"
```

Expected: `exit 0` and a manifest plus PNGs for the launcher and each app in dark and light. Open the Dashboard and Settings PNGs (Read tool) and confirm each shows its screen, not a blank window.

b. The demo: `bash tools/capture.sh --no-build --mode dark,light "MVVM"`. Expected: two PNG paths. Open them; the live `DemoFormView` box shows a form.

c. The Draml samples must stay up until killed (a missing registration throws at start-up and exits at once):

```bash
timeout 20 samples/Darkraise.Win32UIDramlDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDramlDemo.exe; echo "exit $?"
timeout 20 samples/Darkraise.Win32UIDramlShowcase/bin/Debug/net10.0-windows/Darkraise.Win32UIDramlShowcase.exe; echo "exit $?"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: `exit 124` twice (still running when `timeout` stopped it), and no sample process left in the orphan list. Any other exit code: read the crash (`Darkraise.Win32UIDramlDemo.exe` writes its exception to stderr), add the missing registration, and repeat.

- [ ] **Step 9: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add samples/Darkraise.Win32UIDemo samples/Darkraise.Win32UIDramlDemo samples/Darkraise.Win32UIShowcase samples/Darkraise.Win32UIDramlShowcase
git commit -m "refactor(samples): start the AOT samples with RunAot"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "106 | $(git rev-parse --short HEAD) | four samples on RunAot with explicit registrations; 13 IL2026/IL3050 gone; showcase capture walk, demo MVVM capture, Draml samples start" >> "$L/register-notes.md"
```

---

### Task 8: PNG test data and PSD test imports

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Formats/PsdReaderTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2 line for row 112

**Items:** 112

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Record the case counts before**

Run: `CBUILD`, then `CTEST PngDecoderTests`; `WBUILD`, then `WTEST PngWicParityTests`. Write down both `total:` values in the report.

- [ ] **Step 2: Use PngFixture's rows directly**

In `PngDecoderTests.cs` and in `PngWicParityTests.cs`, delete the two wrapper methods `public static TheoryData<int, int, bool> EveryTypeDepthAndInterlace()` and `public static TheoryData<int, int, bool, string> TransparencyVariants()` (each is six lines plus its closing brace), and change the attributes that named them:

- `[MemberData(nameof(EveryTypeDepthAndInterlace))]` → `[MemberData(nameof(PngFixture.EveryTypeDepthAndInterlace), MemberType = typeof(PngFixture))]`
- `[MemberData(nameof(TransparencyVariants))]` → `[MemberData(nameof(PngFixture.TransparencyVariants), MemberType = typeof(PngFixture))]`

`PngFixture`'s methods return `IEnumerable<(int ColorType, int Depth, bool Interlaced)>` and `IEnumerable<(int ColorType, int Depth, bool Interlaced, string Kind)>`, in the theory parameters' order.

- [ ] **Step 3: Import the testing namespace in PsdReaderTests**

In `PsdReaderTests.cs`, add `using Darkraise.Imaging.Testing;` after `using Darkraise.Imaging.Primitives;`, and replace `Testing.VerificationAssets.Path(` with `VerificationAssets.Path(`.

- [ ] **Step 4: The counts are unchanged**

Run: `CBUILD`, then `CTEST PngDecoderTests`, then `CTEST PsdReaderTests`; `WBUILD`, then `WTEST PngWicParityTests`.
Expected: builds print nothing; `failed: 0` everywhere; the two `total:` values equal Step 1's. If either count dropped, or a build prints an xUnit analyzer warning about the `MemberData` member, xUnit is not taking the tuple rows: restore the wrappers in that file, keep the PSD change, and say so in the report.

- [ ] **Step 5: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add tests/Darkraise.Tests/Imaging/Formats/PsdReaderTests.cs tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs
git commit -m "test(imaging): share PNG theory rows from PngFixture"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "112 | $(git rev-parse --short HEAD) | PNG TheoryData wrappers removed (MemberData on PngFixture, counts unchanged); PsdReaderTests imports Darkraise.Imaging.Testing" >> "$L/register-notes.md"
```

---

### Task 9: The 18th core skip and orphans.ps1

**Files:**
- Modify: `tools/orphans.ps1`

**Interfaces:**
- Consumes: none
- Produces: C2 lines for row 112

**Items:** 112

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Identify the 18th skip**

Run: `CBUILD`, then `CTEST IoErrorsTests`, then `CTEST UpstreamPlayer10Tests`.
Expected: `IoErrorsTests` reads `skipped: 1` (its `/dev/full` case, `Assert.SkipUnless(File.Exists("/dev/full"), …)`, skips on Windows); `UpstreamPlayer10Tests` reads `skipped: 17`. Then:

```bash
rg -n "Skip\s*=|Assert\.Skip|SkipWhen|SkipUnless" tests/Darkraise.Tests -g "*.cs" | rg -v "UpstreamPlayer10Tests|IoErrorsTests"
```

Each remaining line is a Windows-only or Unix-only guard; confirm by reading each that none skips on Windows. If both expectations hold, record:

```bash
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "112 | - | 18 core skips on Windows = 17 [Fact(Skip = \"Skipped upstream\")] in UpstreamPlayer10Tests + IoErrorsTests /dev/full (no /dev/full on Windows); not stale" >> "$L/register-notes.md"
echo "112 | - | closed without change: TileBufferPool.Dispose is empty and TileStore is not IDisposable (export tests leak nothing); VerificationAssets.s_root race is benign (same path)" >> "$L/register-notes.md"
```

If the counts differ, record the skipped test names the output shows instead, in the same line format.

- [ ] **Step 2: Show the bug (red first)**

Run: `pwsh -NoProfile -File tools/orphans.ps1`
Expected: a line whose command contains `orphans.ps1` or `pwsh` (the script listing its own host, since `pwsh` runs here as a `dotnet` tool). Paste it.

- [ ] **Step 3: Exclude the script's own process and its parent**

In `tools/orphans.ps1`, replace:

```powershell
$procs = Get-CimInstance Win32_Process |
  Where-Object { $_.Name -match $names -and $_.CommandLine -like '*darkraise*' } |
  Sort-Object CreationDate
```

with:

```powershell
# pwsh installed as a dotnet tool runs as dotnet.exe with this repository's path on its command line: skip this
# script's own process and the one that launched it.
$self = @($PID, (Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId)
$procs = Get-CimInstance Win32_Process |
  Where-Object { $_.Name -match $names -and $_.CommandLine -like '*darkraise*' -and $_.ProcessId -notin $self } |
  Sort-Object CreationDate
```

- [ ] **Step 4: Run it again**

Run: `pwsh -NoProfile -File tools/orphans.ps1`
Expected: no line for the script's own host (`no darkraise processes`, unless something else is genuinely running; list it in the report if so).

- [ ] **Step 5: Commit, record**

```bash
git add tools/orphans.ps1
git commit -m "fix(tools): leave orphans.ps1 out of its own list"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "112 | $(git rev-parse --short HEAD) | orphans.ps1 skips its own process and parent" >> "$L/register-notes.md"
```

---

### Task 10: TriggerManager.Stop from its own thread

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs`
- Create: `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerStopTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (Stop on its own thread); C2 line for row 108

**Items:** 108

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 3 = 4

`ScriptBase` builds `new TriggerManager()`, whose actions run on the thread pool (`TriggerOptions.UseThreadPool` defaults to `true`), so its Ctrl+X never stops the manager from the message thread. A manager built with `UseThreadPool = false` runs actions on its message thread, where `Stop` would wait 5 s for the thread it is running on.

- [ ] **Step 1: Add the test seam and write the failing test**

In `TriggerManager.cs`, after `public void Stop()` and its body, add:

```csharp
    internal void EnqueueForTest(Action action) => _actionQueue.Enqueue(action);
```

Create `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerStopTests.cs`:

```csharp
using System.Diagnostics;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[CollectionDefinition("TriggerManagerThread", DisableParallelization = true)]
public class TriggerManagerThreadCollectionDefinition;

[Collection("TriggerManagerThread")]
public class TriggerManagerStopTests
{
    [Fact]
    public void Stop_FromAnActionOnTheMessageThread_DoesNotWaitForItself()
    {
        using var manager = new TriggerManager(new TriggerOptions { UseThreadPool = false });
        using var done = new ManualResetEventSlim();
        var elapsed = TimeSpan.MaxValue;
        manager.RunAsync();

        manager.EnqueueForTest(() =>
        {
            var clock = Stopwatch.StartNew();
            manager.Stop();
            elapsed = clock.Elapsed;
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "the action never ran");
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"Stop took {elapsed}");
    }
}
```

A manager with no triggers installs no hooks (`InstallHooks` installs only the kinds it has).

- [ ] **Step 2: Run it to verify it fails (red first)**

Run: `WBUILD`, then `WTEST TriggerManagerStopTests`
Expected: FAIL with `Stop took 00:00:05…`. Paste it.

- [ ] **Step 3: Skip the join on the message thread**

In `TriggerManager.cs`, replace `Stop`:

```csharp
    public void Stop()
    {
        Interlocked.Exchange(ref _running, 0);
        var tid = _messageThreadId;
        if (tid != 0)
            NativeMethods.PostThreadMessageW(tid, NativeConstants.WM_QUIT, 0, 0);
        _messageThread?.Join(5000);
        _messageThread = null;
        _messageThreadId = 0;
    }
```

with:

```csharp
    public void Stop()
    {
        Interlocked.Exchange(ref _running, 0);
        var tid = _messageThreadId;
        if (tid != 0)
            NativeMethods.PostThreadMessageW(tid, NativeConstants.WM_QUIT, 0, 0);
        // An action on the message thread (UseThreadPool = false) that stops its own manager cannot wait for that
        // thread: the loop ends, and uninstalls its hooks, once the action returns.
        if (_messageThread is { } thread && thread != Thread.CurrentThread)
            thread.Join(5000);
        _messageThread = null;
        _messageThreadId = 0;
    }
```

- [ ] **Step 4: Run the trigger and script tests**

Run: `WBUILD`, then `WTEST TriggerManagerStopTests`, then `WTEST Triggers`, then `WTEST ScriptBase`
Expected: `WBUILD` prints nothing; every `WTEST` reads `failed: 0`.

- [ ] **Step 5: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerStopTests.cs
git commit -m "fix(automation): stop triggers without a self-join"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "108 | $(git rev-parse --short HEAD) | Stop skips Join on its own message thread (UseThreadPool=false); TriggerManagerStopTests; ScriptBase Ctrl+X runs on the pool (UseThreadPool defaults true), so it never self-joined" >> "$L/register-notes.md"
```

---

### Task 11: Offscreen captures draw images

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/ImageSource.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Image.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Avatar.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/ControlRasterizerTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4 (images in captures); C2 line for row 111

**Items:** 111

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

The capture contexts (`Window.CaptureClient`, `ControlRasterizer`) are created with `renderTargetManager: null` on purpose: a retained bitmap cached against a render target released on return would outlive its device. On them `CreateRetainedBitmap` throws `NotSupportedException`, `Image` and `Avatar` swallow it, and the picture is missing. The fix keeps refusing retained bitmaps there and draws the source's CPU pixels for that frame.

- [ ] **Step 1: Confirm the cause (systematic-debugging, evidence first)**

Run: `bash tools/capture.sh --mode dark "Image"`. Open the PNG it prints (Read tool): the File, Clipboard and Embedded resource boxes are blank or flat. Then pin the cause with a test that stays: in `ControlRasterizerTests.cs`, add `using Darkraise.Win32UI.Graphics.Direct2D;` and this fact at the end of the class:

```csharp
    [Fact]
    public void Render_RefusesRetainedBitmaps()
    {
        D2DFactoryManager.Initialize();
        using var source = ImageSource.FromBytes(PngEncoder.EncodeRgb(new byte[4 * 4 * 3], 4, 4))!;
        Exception? seen = null;

        var result = ControlRasterizer.Render(8, 8, (ctx, _, _) => seen = Record.Exception(() => source.GetBitmap(ctx)));

        Assert.NotNull(result);
        Assert.IsType<NotSupportedException>(seen);
    }
```

Run: `WBUILD`, then `WTEST ControlRasterizerTests.Render_RefusesRetainedBitmaps`. Expected: PASS, which shows the capture context refuses the bitmap with `NotSupportedException`, the exception `Image.OnPaintContent` swallows. If it fails because a different exception (or none) was seen, stop and report `BLOCKED` with it.

- [ ] **Step 2: Write the failing test**

In `ControlRasterizerTests.cs`, add this fact at the end of the class:

```csharp
    [Fact]
    public void Render_AnImageWithASource_DrawsItsPixels()
    {
        var rgb = new byte[16 * 16 * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 200;
            rgb[i + 1] = 100;
            rgb[i + 2] = 50;
        }
        using var source = ImageSource.FromBytes(PngEncoder.EncodeRgb(rgb, 16, 16))!;

        byte[]? px = DesktopWindowHarness.RenderControl<Image>(
            32,
            image =>
            {
                image.Source = source;
                image.SizeMode = ImageSizeMode.Fill;
            }
        );

        Assert.NotNull(px);
        DesktopWindowHarness.AssertPixel(px!, 32, 16, 16, b: 50, g: 100, r: 200);
    }
```

Run: `WBUILD`, then `WTEST ControlRasterizerTests`
Expected: `Render_AnImageWithASource_DrawsItsPixels` FAILS (the pixel is transparent). Paste it.

- [ ] **Step 3: Add the per-frame draw to ImageSource**

In `ImageSource.cs`, after the `GetBitmap` method, add:

```csharp
    /// <summary>
    /// Draws the source rectangle into the destination for this frame only, from the decoded pixels. For a context
    /// that refuses retained bitmaps (<see cref="IDrawingContext.CreateRetainedBitmap"/> throws
    /// <see cref="NotSupportedException"/>), such as the offscreen capture paths.
    /// </summary>
    internal void DrawUnretained(
        IDrawingContext context,
        float dx,
        float dy,
        float dw,
        float dh,
        float sx,
        float sy,
        float sw,
        float sh,
        BitmapInterpolation interpolation
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        if (_shadow is not { } shadow || sw <= 0 || sh <= 0)
            return;

        // DrawImageData has no source rectangle: scale the whole image so the source rectangle lands on the
        // destination, and clip to the destination.
        float scaleX = dw / sw;
        float scaleY = dh / sh;
        uint state = context.SaveState();
        try
        {
            context.SetClip(dx, dy, dw, dh);
            context.DrawImageData(shadow, Width, Height, dx - sx * scaleX, dy - sy * scaleY, Width * scaleX, Height * scaleY, interpolation);
        }
        finally
        {
            context.RestoreState(state);
        }
    }
```

In the class summary's **Drawing** paragraph, replace:

```csharp
/// re-uploads every image every frame as soon as two images are alive.</para>
```

with:

```csharp
/// re-uploads every image every frame as soon as two images are alive. The exception is a context that refuses
/// retained bitmaps (the offscreen captures), where <c>Image</c> and <c>Avatar</c> draw one frame's upload.</para>
```

- [ ] **Step 4: Fall back in Image and Avatar**

In `Image.cs`, `OnPaintContent`, replace:

```csharp
        RetainedBitmap bitmap;
        try
        {
            bitmap = _source.GetBitmap(ctx);
        }
        catch
        {
```

with:

```csharp
        RetainedBitmap bitmap;
        try
        {
            bitmap = _source.GetBitmap(ctx);
        }
        catch (NotSupportedException)
        {
            // The offscreen capture contexts refuse retained bitmaps by design; draw this frame from the CPU pixels.
            try
            {
                _source.DrawUnretained(
                    ctx,
                    dest.X + contentArea.X,
                    dest.Y + contentArea.Y,
                    dest.Width,
                    dest.Height,
                    src.X,
                    src.Y,
                    src.Width,
                    src.Height,
                    Interpolation
                );
            }
            catch
            {
                // Same guard as below: a throw must not escape into the paint handler.
            }
            return;
        }
        catch
        {
```

In `Avatar.cs`, `PaintImage`, replace:

```csharp
        catch
        {
            return false;
        }
        finally
        {
            // Balances the clip on every path, including the throw above.
```

with:

```csharp
        catch (NotSupportedException)
        {
            // The offscreen capture contexts refuse retained bitmaps by design; draw this frame from the CPU pixels.
            try
            {
                source.DrawUnretained(
                    ctx,
                    dest.X + contentArea.X,
                    dest.Y + contentArea.Y,
                    dest.Width,
                    dest.Height,
                    src.X,
                    src.Y,
                    src.Width,
                    src.Height,
                    BitmapInterpolation.Linear
                );
            }
            catch
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            // Balances the clip on every path, including the throw above.
```

- [ ] **Step 5: Run the image tests**

Run: `WBUILD`, then `WTEST ControlRasterizerTests`, then `WTEST ImageControlTests`, then `WTEST ImageSourceTests`, then `WTEST AvatarTests`
Expected: `WBUILD` prints nothing; every `WTEST` reads `failed: 0`.

- [ ] **Step 6: Look at the capture (spec §6 item 4)**

Run: `bash tools/capture.sh --mode dark,light "Image"`. Open both PNGs (Read tool). Expected: the File, Clipboard and Embedded resource boxes show their pictures in both modes (the Clipboard box shows whatever the clipboard holds as an image, or its empty state if it holds none). Describe what each box shows in the report.

- [ ] **Step 7: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add src/Darkraise.Win32UI/Graphics/ImageSource.cs src/Darkraise.Win32UI/Controls/Image.cs src/Darkraise.Win32UI/Controls/Avatar.cs tests/Darkraise.Win32UI.Tests/ControlRasterizerTests.cs
git commit -m "fix(win32ui): draw images in offscreen captures"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "111 | $(git rev-parse --short HEAD) | capture contexts refuse retained bitmaps (NotSupportedException); Image/Avatar draw the CPU pixels per frame via ImageSource.DrawUnretained; ControlRasterizerTests; Image page captured in both modes" >> "$L/register-notes.md"
```

---

### Task 12: Clipboard contention test flake

**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/Automation/Input/ClipboardTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2 line for row 109

**Items:** 109

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 2 - coupling 0 - risk 0 = 2

Use dr-superpowers:systematic-debugging. The test's contender thread calls `OpenClipboard` exactly once; if anything else holds the clipboard at that moment, it returns without setting `contenderReady`, and the test fails with "contender thread never acquired the clipboard". This task finds who holds it, then fixes the test accordingly. This task runs alone in its wave and may run `tools/test.sh`.

- [ ] **Step 1: Make the failure name the holder**

In `ClipboardTests.cs`, add these declarations next to `RawOpenClipboard` and `RawCloseClipboard`:

```csharp
    [DllImport("user32.dll")]
    private static extern nint GetOpenClipboardWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    private static string DescribeClipboardHolder()
    {
        nint window = GetOpenClipboardWindow();
        if (window == 0)
            return "an owner with no window (OpenClipboard(NULL)), process unknown";
        _ = GetWindowThreadProcessId(window, out uint pid);
        string name;
        try
        {
            name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
        }
        catch (ArgumentException)
        {
            name = "exited";
        }
        return pid == (uint)Environment.ProcessId ? $"this test process ({name}, {pid})" : $"{name} ({pid})";
    }
```

In `SetText_UnderTransientContention_RetriesAndSucceeds`, declare `string holder = "nobody seen";` before `var contender`, change the contender's first lines from:

```csharp
            if (!RawOpenClipboard(0))
                return;
```

to:

```csharp
            if (!RawOpenClipboard(0))
            {
                holder = DescribeClipboardHolder();
                return;
            }
```

and change the assertion message `"contender thread never acquired the clipboard"` to `$"contender thread never acquired the clipboard (held by {holder})"`.

Run: `WBUILD`, then `WTEST ClipboardTests`. Expected: `failed: 0`.

- [ ] **Step 2: Reproduce in full runs**

Run up to five full Win32UI runs, stopping at the first failure of this test:

```bash
for i in 1 2 3 4 5; do bash tools/test.sh --project win32ui --timeout 3600 > "$TEMP/w32-run-$i.txt" 2>&1; if grep -q "never acquired the clipboard" "$TEMP/w32-run-$i.txt"; then grep -a "never acquired" "$TEMP/w32-run-$i.txt"; break; fi; echo "run $i: no clipboard failure"; done
```

Start it as a background Bash task with a 21600000 ms timeout and wait with the Monitor tool. Paste the outcome: the holder line, or five "no clipboard failure" lines. Note any other failing test in the report without fixing it.

- [ ] **Step 3: Fix according to the holder**

- **An owner with no window is ambiguous:** the framework's own `Clipboard.TryOpenClipboard` opens with `OpenClipboard(0)` (`Clipboard.cs:526-530`), and `ImageSource.FromClipboard` uses it, so a test in this process looks the same. First run `rg -ln "Automation.Input.Clipboard|Clipboard\.(Text|SetText|GetText)|FromClipboard" tests/Darkraise.Win32UI.Tests -g "*.cs"` and check each file's `[Collection(...)]`; a class outside `RealClipboard` makes it the in-process case below.
- **The holder is another process, an owner with no window and no in-process user found, or the failure did not reproduce in five runs** (owner ruling 2026-10-13: apply the fix and record the evidence, instead of spec §4 item 4's stop): the contender must wait for the clipboard as a real contending process would. Replace the contender's first lines (from Step 1) with:

```csharp
            // Another clipboard user can hold the clipboard for a moment; wait for it as a contending process
            // would, then hold it ourselves.
            long deadline = Environment.TickCount64 + 2000;
            while (!RawOpenClipboard(0))
            {
                if (Environment.TickCount64 > deadline)
                {
                    holder = DescribeClipboardHolder();
                    return;
                }
                Thread.Sleep(5);
            }
```

  and, in the same test, raise the main thread's wait so it outlasts the contender's: `contenderReady.Wait(TimeSpan.FromSeconds(2))` → `contenderReady.Wait(TimeSpan.FromSeconds(5))`.

- **The holder is this test process:** a test class outside the `RealClipboard` collection is writing the clipboard. Find it with `rg -n "Clipboard|Copy\(|Cut\(|Paste" tests/Darkraise.Win32UI.Tests -g "*.cs" -l` and, for each file found, check its `[Collection(...)]`. Report the class and stop with `BLOCKED: <class> uses the real clipboard outside RealClipboard` — moving it is outside this task's files.

- [ ] **Step 4: Ten consecutive full runs**

```bash
fails=0; for i in $(seq 1 10); do bash tools/test.sh --project win32ui --timeout 3600 > "$TEMP/w32-ok-$i.txt" 2>&1; if grep -qa "never acquired the clipboard" "$TEMP/w32-ok-$i.txt"; then fails=$((fails+1)); fi; grep -a "win32ui:" "$TEMP/w32-ok-$i.txt" | tail -1; done; echo "contention failures: $fails"
```

Start it as a background Bash task with a 43200000 ms timeout and wait with the Monitor tool. Expected: `contention failures: 0`. Paste the ten summary lines and the count.

- [ ] **Step 5: Format, commit, record**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add tests/Darkraise.Win32UI.Tests/Automation/Input/ClipboardTests.cs
git commit -m "test(automation): wait out a busy clipboard"
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"
echo "109 | $(git rev-parse --short HEAD) | holder: <the Step 2 holder, or 'not reproduced in 5 runs'>; contender retries OpenClipboard for 2 s; 10 consecutive full win32ui runs, 0 contention failures" >> "$L/register-notes.md"
```

Fill the angle-bracket field from Step 2's output before running the `echo`.

---

### Task 13: Thread cap, measured

**Files:**
- Create (only if kept): `tests/Darkraise.Tests/Parallelism.cs`
- Create (only if kept): `tests/Darkraise.Win32UI.Tests/Parallelism.cs`

**Interfaces:**
- Consumes: none
- Produces: C3; C2 line for row 98

**Items:** 98

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11, Task 12

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

Works in `FW` on the merged `feat/cross-platform-7-sweep`, with nothing else running. The deleted `ParallelismCap.cs` (`git show b31e7fda^:tests/Darkraise.Win32UI.Tests/Imaging/ParallelismCap.cs`) set `[assembly: Parallelization(MaxThreads = 16)]` because it was faster, not for correctness.

- [ ] **Step 1: Confirm the machine is idle**

Run: `pwsh -NoProfile -File tools/orphans.ps1` and `git status --short`. Expected: `no darkraise processes` and a clean tree. If a process is listed, report it and wait; do not kill what this task did not start.

- [ ] **Step 2: Two runs of each suite at the default**

Build once, so no timed run includes a build:

```bash
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2; mkdir -p "$L"; : > "$L/thread-cap.md"
bash tools/build.sh | tail -1
for suite in core win32ui; do for run in 1 2; do s=$(date +%s); bash tools/test.sh --project $suite --no-build --timeout 3600 > "$TEMP/cap-$suite-default-$run.txt" 2>&1; echo "$suite default $run $(( $(date +%s) - s ))" >> "$L/thread-cap.md"; grep -a "$suite:" "$TEMP/cap-$suite-default-$run.txt" | tail -1; done; done
```

Start it as a background Bash task with a 14400000 ms timeout and wait with the Monitor tool. Every run must pass; a failing run is rerun once and the report says so.

- [ ] **Step 3: Add the attribute to both suites and run twice more each**

Create `tests/Darkraise.Tests/Parallelism.cs` and `tests/Darkraise.Win32UI.Tests/Parallelism.cs`, each with exactly:

```csharp
using Xunit.v3;

[assembly: Parallelization(MaxThreads = 16)]
```

Then:

```bash
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2
bash tools/build.sh | tail -1
for suite in core win32ui; do for run in 1 2; do s=$(date +%s); bash tools/test.sh --project $suite --no-build --timeout 3600 > "$TEMP/cap-$suite-16-$run.txt" 2>&1; echo "$suite 16 $run $(( $(date +%s) - s ))" >> "$L/thread-cap.md"; grep -a "$suite:" "$TEMP/cap-$suite-16-$run.txt" | tail -1; done; done
```

Same background, timeout and Monitor as Step 2.

- [ ] **Step 4: Keep the attribute only where it is at least 10% faster**

For each suite, compute the mean of its two `default` and its two `16` lines. Keep the suite's `Parallelism.cs` only if `mean16 <= 0.9 * meanDefault`; otherwise delete that file. Append `<suite> kept` or `<suite> not kept` for each suite, then `processors <N>` from `pwsh -NoProfile -Command "[Environment]::ProcessorCount"`, to `L/thread-cap.md`.

For each kept file, replace its contents with the measured comment, filling every angle-bracket field from `L/thread-cap.md`:

```csharp
using Xunit.v3;

// Up to 16 test threads, for wall clock rather than correctness: on a <N>-processor machine on <YYYY-MM-DD>, two
// full Debug runs took <a> s and <b> s at xUnit's default and <c> s and <d> s at 16. The Win32UI suite measured
// 7 m 46 s against 10 m 05 s at 6 threads on 2026-08-27; the flakes this value was once credited with were
// deadline defects fixed in their tests, so a time-boxed wait here must only catch a genuine hang.
[assembly: Parallelization(MaxThreads = 16)]
```

- [ ] **Step 5: Format, commit, record**

If at least one file was kept:

```bash
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add tests/Darkraise.Tests tests/Darkraise.Win32UI.Tests
git status --short
git commit -m "test: cap test parallelism at 16 threads"
```

`git status --short` must list only the kept `Parallelism.cs` file(s) as added.

If neither was kept, there is nothing to commit. In both cases:

```bash
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-13-cross-platform-7-register-sweep-2
echo "98 | $(git rev-parse --short HEAD) | MaxThreads=16 measured (L/thread-cap.md): $(grep -E 'kept' "$L/thread-cap.md" | paste -sd ', ')" >> "$L/register-notes.md"
```

---

### Task 14: CHANGELOG

**Files:**
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: C4
- Produces: none

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 10, Task 11

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

Works in `FW`. Every bullet goes under `## [Unreleased]`, at the end of the named `###` section, in the file's existing style (a breaking change is a `### Changed` bullet that starts with `**Breaking:**`).

- [ ] **Step 1: Add the entries**

At the end of `### Added`:

```markdown
- `DataTemplateBinder.RegisterAppShellAot<TShell>()` binds an `AppShellViewModel` subclass to the framework's
  `AppShellView` in a NativeAOT application. `RunAot` does this for a root shell by itself and registers
  `ShellContentPage`, and `DataTemplateBinder.CreateViewWithInstance` uses a view's `RegisterAot` factory when it has
  one, so the pages and dialogs of an AOT application are created without reflection.
```

At the end of `### Changed`:

```markdown
- **Breaking:** the `CaptureOptions` parameter of `ScreenCapture.CaptureWindow` and of the window overloads of
  `ImageFinder.Find`, `FindAll` and `Wait` is named `options` (was `flags`), and that of `OcrFinder.Find`,
  `Recognize`, `Wait` and `FindAll` is named `captureOptions` (was `captureFlags`). Only a call that names the
  argument changes.
- `DarkraiseApplication` disposes itself when `Run` or `RunAot` returns, and when a second instance hands its
  arguments to the first. A later `Dispose` is harmless; an override of `Dispose(bool)` must tolerate a second call.
- The JPEG, TIFF and GIF `CodecDescriptor`s take `CanDecode` and `CanEncode` from the registered
  `IImageCodecBackend` (`DecodeFormats`, `EncodeFormats`); an engine without one lists them as neither. A Windows
  host using `UseWindowsImaging()` sees no change.
- `TriggerManager.Stop` called from an action running on the manager's own message thread
  (`TriggerOptions.UseThreadPool = false`) returns at once instead of waiting 5 s for itself.
```

At the end of `### Fixed`:

```markdown
- A script's logger is not recreated after the script's teardown, so a body that outlives the teardown wait no longer
  holds a log file open until the process exits.
- `Image` and `Avatar` draw their picture in offscreen captures (`Window.CaptureClient`, `ControlRasterizer`),
  which refuse retained bitmaps; the picture was missing there.
```

- [ ] **Step 2: Check and commit**

Run: `git diff --stat`. Expected: only `CHANGELOG.md`, 26 insertions or so.

```bash
git add CHANGELOG.md
git commit -m "docs(changelog): record register sweep 2"
```

---

### Task 15: Acceptance run and register

**Files:**
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md`

**Interfaces:**
- Consumes: C2, C3
- Produces: none

**Items:** 87, 88, 98, 105, 106, 107, 108, 109, 110, 111, 112

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11, Task 12, Task 13, Task 14

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

Works in `FW` on the merged branch. `R` = `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register`; `REG` = `docs/superpowers/registers/2026-10-09-cross-platform.md`.

- [ ] **Step 1: Build**

Run once, keeping the output:

```bash
bash tools/build.sh > "$TEMP/accept-build.txt" 2>&1; tail -1 "$TEMP/accept-build.txt"
grep -E "warning (IL2026|IL3050)" "$TEMP/accept-build.txt"
for f in $(git diff --name-only master...HEAD -- '*.cs'); do grep -F "$(cygpath -w "$PWD/$f")" "$TEMP/accept-build.txt"; done | sort -u
```

Expected: the last line reads `errors: 0`, and the two `grep` steps print nothing (no AOT warning left, and no warning in a file this branch changed). Paste the `errors: N  warnings: N` line.

- [ ] **Step 2: All three suites**

Run: `SUITES` (background, 5400000 ms timeout, Monitor). Expected: three `passed` lines (`core`, `win32ui`, `editor`). Paste them with their counts.

- [ ] **Step 3: Nothing left running**

Run: `pwsh -NoProfile -File tools/orphans.ps1`. Expected: `no darkraise processes`.

- [ ] **Step 4: Update the register**

For each row 87, 88, 98, 105, 106, 107, 108, 109, 110, 111, 112: read its lines in `L/register-notes.md`, then:

```bash
$R set $REG <row> done --note "<the row's register-notes lines joined with '; '>"
```

For row 108 also correct the Item, since its premise was ScriptBase:

```bash
$R set $REG 108 done --note "<as above>"
```

and edit the row's Item cell with the Edit tool to: `TriggerManager.Stop from an action on its own message thread (a manager with UseThreadPool = false) self-joins for 5 s; ScriptBase's Ctrl+X runs on the thread pool and never did`.

If row 109's or row 111's notes say the cause lay outside the framework (`BLOCKED` in Task 12 or 11), leave that row `open` with the note instead.

If `L/thread-cap.md` says `core kept`, append to row 93's Note: `; core now runs with MaxThreads=16 (Darkraise.Tests/Parallelism.cs): watch the 3 to 4 core runners' load-sensitive waits`, using `$R set $REG 93 open --note "<existing note><that text>"`.

Add the new row (the darkfoto `DarkfotoApplication.cs` comment row that spec §9 names was added when the spec was amended; confirm with `rg -n "DarkfotoApplication.cs line 17" $REG`):

```bash
$R add $REG "AutomationHelper ImageFinderViewModel generates ImageFinder.WaitDisappear(timeout, wnd, template, ...), but WaitDisappear has no window overload (only AutoRect area), so the generated snippet does not compile (found 2026-10-13 planning spec 7)" --note "pre-existing, not changed by spec 7"
$R check $REG
```

Expected: `register: 0 errors`.

- [ ] **Step 5: Commit**

```bash
git add -f docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(register): close the spec 7 sweep rows"
```
