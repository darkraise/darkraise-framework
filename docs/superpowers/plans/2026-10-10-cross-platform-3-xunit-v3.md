# Cross-platform spec 3 — one test stack (xUnit v3 on Microsoft Testing Platform) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Put the four test suites (`Darkraise.Tests`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Tests`, `Darkraise.Imaging.Editor.Tests`) on `xunit.v3` 4.0.2 and Microsoft Testing Platform 2.5.1, drive all of them from one `tools/test.sh`, and move CI and the docs to it, with every suite's test count unchanged.

**Architecture:** A test-only seam first makes the one order-dependent fact hold in any order. `tests/Directory.Build.props` then declares the two versions once, core and Win32UI move off xUnit 2 and VSTest together with a root `global.json` that selects the Microsoft Testing Platform runner, and the two imaging suites move from `xunit.v3` 1.0.0. `tools/test.sh` is rewritten to run each suite's own executable (whole for core and Win32UI, one process per namespace for imaging and the editor) and `tools/test-imaging.sh` is deleted; CI, then the docs, follow, and the last task runs the spec's acceptance.

**Tech Stack:** .NET 10 SDK 10.0.401, `xunit.v3` 4.0.2, `Microsoft.Testing.Extensions.TrxReport` 2.5.1 (Microsoft Testing Platform 2.5.1), Git Bash and PowerShell 7 on Windows, GitHub Actions.

**Spec:** docs/superpowers/specs/2026-10-10-cross-platform-3-xunit-v3-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the project's standing rule (CLAUDE.md: plans are executed subagent-driven); one of 8 tasks is heavy (Task 5, total 5).

**Plan review:** 2026-10-11 — dr-superpowers:judge-opus — executability 16 / coherence 18 / coverage 19 / assumptions 15 (round 1)

**Parallelism:** sequential — one chain of dependent changes: the suites move onto the shared version line, then the runner that drives them, then CI and docs; the runner cannot be verified until every suite has moved.

## Global Constraints

- Repository `FW` = `C:/Repositories/Personal/darkraise-framework`, branch `feat/cross-platform-3`, worked in place. Never a git worktree: darkfoto and the modder consume this repository by relative path. Every Bash call starts with `cd /c/Repositories/Personal/darkraise-framework`.
- Ledger directory `L` = `FW/.superpowers/sdd/2026-10-10-cross-platform-3-xunit-v3` (git-ignored).
- **Versions (spec ruling 3 and §3.5):** `xunit.v3` **4.0.2** and `Microsoft.Testing.Extensions.TrxReport` **2.5.1**, written once in `tests/Directory.Build.props` (Contract C2). 4.0.2 is the floor: never 4.0.1 or lower, which runs non-parallel collections in parallel. No project file names either version.
- **Test counts never change.** No task adds, removes, renames or skips a test; the one exception is the temporary file of Task 5 Step 7, which that step deletes before the commit. Contract C1 holds the baseline every run is compared with.
- **A failure, a count that differs from C1, or any step whose output differs from its `Expected:`** run the same command once more. If it repeats, stop and report BLOCKED with the output. Never skip or delete a test, never add a test-order attribute, an orderer or a `[Collection]` to make it pass (spec §3.3: a test is fixed so it holds in any order).
- **Analyzers (spec §3.4):** `xUnit1051` is the only xUnit suppression this plan adds, and it lives only in `tests/Directory.Build.props`. Four imaging test files already carry `#pragma warning disable xUnit1031` or `xUnit1051` with a comment that says why (`Documents/DocumentRevisionTests.cs`, `Kernels/TileJobsTests.cs`, `Scheduling/CancellableParallelTests.cs`, `Scheduling/WorkerPoolTests.cs`); they predate this plan and stay as they are. No task adds another `NoWarn` entry, `#pragma warning disable`, `[SuppressMessage]` or `.editorconfig` line. Warnings that the new xUnit analyzers print for core and Win32UI (`xUnit2031`, `xUnit1031` and the like) stay warnings and are not fixed.
- **Which runner works when.** In Tasks 1 and 2 the existing `tools/test.sh` (VSTest) works. After Task 3 it cannot run until Task 5 rewrites it: Tasks 3 and 4 use only the commands they give. `tools/test-imaging.sh` works until Task 6 deletes it. From Task 5 on, use the new `tools/test.sh` (Contract C4).
- **Searching:** `rg` is not on Git Bash's PATH on this machine. Use `git grep` or the Grep tool. Never `grep -r` over `tests/`: its `bin`, `obj` and asset folders make it run for minutes.
- **Line endings:** `.cs` and `.sh` files are LF; `.csproj`, `.props`, `.yml`, `.md`, `.ps1` and `.json` files are CRLF in `FW`. Change an existing file with the Edit tool and create a file with the Write tool. Never `sed -i`.
- **Formatting:** run `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`) on every `.cs` file a task changed, before its commit; the commit hook refuses unformatted C#.
- **Processes:** end every task that built or tested with `dotnet build-server shutdown`. A command expected to run longer than two minutes is started as a background Bash task with the timeout the step gives (a background Bash task accepts up to 7200000 ms; the bound that matters is the command's own `timeout` or `--timeout`), and its completion notice is awaited; never a `sleep` loop. `taskkill /F` is unusable from Git Bash: stop a process you started with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`, and never one you did not start.
- **Tests create no window.** Task 1's fact calls `MessageLoop.Initialize()`, which creates the message-only dispatcher window the existing facts of that class already create; no task creates any other HWND.
- Comments: only those the plan's code carries; never name a task, a register row or this plan in a comment.
- Commits are local and conventional (`<type>(<scope>): <subject>`, at most 50 characters, imperative, type one of feat, fix, docs, style, refactor, test, chore, perf). Never push, never merge.
- `docs/superpowers/` is git-ignored: no task adds a file there. `CHANGELOG.md` is not touched (spec §5: no shipped package changes).

## Contracts

- **C1 — Baseline** (measured 2026-10-10 on `798833f4`, whose `src`, `tests`, `tools` and `.github` equal `master`), which every task compares against:

  | Suite | Configuration | total | failed | succeeded | skipped | Shards |
  |---|---|---|---|---|---|---|
  | core | Debug and Release | 2155 | 0 | 2138 | 17 | whole |
  | win32ui | Debug | 11964 | 0 | 11963 | 1 | whole |
  | imaging | Release | 3476 | 0 | 3475 | 1 | 32 |
  | editor | Release | 2015 | 0 | 2015 | 0 | 11 |

  Win32UI: 1380 tests have `NodeGraph` in their fully qualified name; 5 carry `Category=Timing` (so 11959 without them); 452 have `Layout` in their name, 3 of them `Timing` (so 449); `MessageLoopTests` has 10. Win32UI in Release has one more skip (a Debug-only trace-listener fact): 11964 total, 0 failed, 11962 succeeded, 2 skipped, and 11959 / 11957 / 2 without `Timing`. Imaging: 10 tests carry `Category=SystemFontDependent` (so 3466 without them, still 32 shards); the namespace `Darkraise.Imaging.Tests.Text` runs 47 tests, 43 without `SystemFontDependent`; 46 tests directly in `Darkraise.Imaging.Tests.Color` have `Icc` in their name; `--list-tests --filter-trait "Category=Portable"` lists 380 tests.
- **C2 — Shared version line** (Task 2 creates it; Tasks 3 and 4 consume it): `tests/Directory.Build.props` defines the MSBuild properties `XunitV3Version` = `4.0.2` and `TestingPlatformVersion` = `2.5.1`, and appends `xUnit1051` to `NoWarn`. A test project references `xunit.v3` with `Version="$(XunitV3Version)"` and `Microsoft.Testing.Extensions.TrxReport` with `Version="$(TestingPlatformVersion)"`.
- **C3 — Test executables** (Tasks 3 and 4 produce them; every later task runs them). A suite builds to `tests/<Assembly>/bin/<Configuration>/<tfm>/<Assembly>.exe`:

  | Suite | Assembly | tfm | Default configuration | Mode |
  |---|---|---|---|---|
  | core | `Darkraise.Tests` | `net10.0` | Debug | whole |
  | win32ui | `Darkraise.Win32UI.Tests` | `net10.0-windows` | Debug | whole |
  | imaging | `Darkraise.Imaging.Tests` | `net10.0` | Release | sharded |
  | editor | `Darkraise.Imaging.Editor.Tests` | `net10.0-windows` | Release | sharded |

  Run with `--no-ansi`, an executable ends its output with this block, which is what "the summary" means in every task:

  ```text
  Test run summary: Passed! - <path to the suite's dll> (net10.0|x64)
    total: 2155
    failed: 0
    succeeded: 2138
    skipped: 17
    duration: 4s 896ms
  ```

  Its exit code is 0 when every test passed, 2 when a test failed, 8 when no test ran. A failed test prints a line `failed <fully qualified name> (<duration>)`.
- **C4 — The runner** (Task 5 produces it; Tasks 6, 7 and 8 consume it):

  ```text
  tools/test.sh [--project <suite>[,<suite>...]|all] [text] [--shard <namespace>]... [--exclude-trait Name=Value]...
                [-c Debug|Release] [--no-build] [--timeout <seconds>] [--trx <dir>] [--raw]
  ```

  - Suites are `core`, `win32ui`, `imaging`, `editor`. Without `--project` it runs `core,win32ui`; `all` is the four.
  - `text` keeps tests whose fully qualified name contains it. `--exclude-trait` leaves out tests carrying that trait. `--shard` (imaging and editor only) limits the run to the named namespaces, exact.
  - `-c` sets the configuration for every selected suite (default per C3). `--no-build` skips `dotnet build`. `--timeout` is the budget per test process (default 1800). `--trx <dir>` writes `<suite>.trx` for a whole suite and `<suite>-<namespace>.trx` per shard into `<dir>`. `--raw` also prints the untouched test output.
  - Output, per suite: a line starting `=== <suite>: `; one line per test process, `<label> total <n>  failed <n>  succeeded <n>  skipped <n>`, where the label is the suite's name (whole) or the namespace (sharded), followed by that process's `failed <name>` lines if any; in sharded mode a line `<suite>: <n> tests in <k> shards`; then `<suite>: passed` or `<suite>: FAILED`. The last line of a run is `exit <code>`.
  - A suite where no test ran prints `<suite>: the filter matched nothing in this suite` and passes when `text` was given, and prints `<suite>: no tests ran` and fails when it was not.
  - A filter expression longer than 30,000 characters fails that suite with a message asking for a narrower filter text.
  - Exit code: 0 when every selected suite passed, 1 otherwise, 2 for bad arguments.
- **C5 — Suite table** (Task 5 creates it in `tools/lib.sh`; `tools/test.sh` reads it): `suite_info <suite>` sets `SUITE_ASM`, `SUITE_TFM`, `SUITE_CONFIG` and `SUITE_MODE` to the row of C3 and returns 1 for any other name.

## Assumptions (evidence)

- **Baseline (C1):** `tools/test.sh --project core`, `--project win32ui`, `--project win32ui --no-build NodeGraph`, `dotnet test … --no-build --filter "Category=Timing"`, `--filter "FullyQualifiedName~Layout"`, `--filter "FullyQualifiedName~Layout&Category=Timing"`, `tools/test-imaging.sh`, `tools/test-imaging.sh --project editor` and the imaging executable with `--filter-trait "Category=SystemFontDependent"` (run and `--list-tests`), all run 2026-10-10 on `798833f4`. `git diff --stat master HEAD -- src tests tools .github samples` printed nothing the same day. The numbers and the per-shard totals are in `docs/superpowers/notes/2026-10-10-cross-platform-3-plan-inputs.md`.
- **The whole migration was trialled on the night of 2026-10-10** in a throwaway worktree of `798833f4` (deleted afterwards), with exactly the edits of Tasks 1 to 5:
  - Core on 4.0.2 builds with no error (4 `xUnit2031` and 2 `CS8602` warnings) and runs 2155 / 0 failed / 17 skipped, in Debug and in Release. `dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj` runs 2155 under the root `global.json`, and `-- --filter "FullyQualifiedName~Html"` after it runs 655.
  - Win32UI on 4.0.2 builds with no error and ran 11964 / 0 failed / 1 skipped twice in a row (64 s and 62 s, against 53 s on xUnit 2, so collections still run in parallel), with Task 1's fact in place; `--filter-trait "Category=Timing"` ran 5, all passing (the `LayoutTiming` collection), and `--filter-not-trait "Category=Timing"` ran 11959.
  - The imaging suite's only compile error on 4.0.2 is `ParallelismCap.cs`: `CS0619` for `CollectionBehavior(MaxParallelThreads = 16)`. `[assembly: Parallelization(MaxThreads = 16)]` does not compile under `using Xunit;` (`CS0246`): the type is `Xunit.v3.ParallelizationAttribute` (`xunit.v3.core.xml` in the `xunit.v3.extensibility.core` 4.0.2 package). With `using Xunit.v3;` both imaging projects build in Release with 0 errors and 0 warnings under `TreatWarningsAsErrors`, so `EngineFixture`, the two `ITraitAttribute` attributes, `Assert.SkipUnless`/`SkipWhen` and `TestContext.Current.AddWarning` compile unchanged and no analyzer rule other than `xUnit1051` fires there. The spec's §3.3 was amended with the namespace.
  - `tools/test.sh` as Task 5 gives it ran every command of Task 5 Step 6 with the results that step expects, and `--project all` ran core 2155, win32ui 11964, imaging 3476 in 32 shards (1 skipped), editor 2015 in 11 shards, 0 failed, `exit 0`, in 745 s; Win32UI in Release ran 11964 with 2 skipped.
  - `tools/build.sh` on `Darkraise Framework.slnx` ended `errors: 0` with the trial's tree.
  - `--list-tests --filter-trait "Category=Portable"` lists 380 tests on the old stack (the Release executable in `FW`) and 380 on 4.0.2; `--filter-trait "Category=SystemFontDependent"` lists 10 on both.
  - `dotnet msbuild … -getProperty:` printed the two JSON blocks of Task 2 (before: with `tests/Directory.Build.props` moved away), and `-getProperty:NoWarn` on the imaging project printed `;xUnit1051;CA1707;CA1861`.
- **Filter behaviour on 4.0.2** (core executable, 2026-10-10): a listing or a run that matches nothing exits 8 (`Test discovery summary: found 0 test(s)`, `Zero tests ran`); `--filter "FullyQualifiedName~Html&x"` runs 650 tests while `--filter 'FullyQualifiedName~Html\&x'` runs none, which is why the runner escapes the filter text; `--report-trx --report-trx-filename core.trx --results-directory <dir>` writes `<dir>/core.trx` on 2.5.1.
- **`MessageLoop`** (`src/Darkraise.Win32UI/Core/MessageLoop.cs`): `IsInitialized` is `_uiThreadId != 0` (line 255), `Initialize()` returns early when `IsInitialized && !_stopped` (line 68) and nothing clears `_uiThreadId`, so the lifecycle fact's first assertion fails whenever a sibling fact ran first. Only `MessageLoopTests` calls `Initialize()` in the test projects. The spec says the fact calls the reset first; the plan's fact first puts the loop into the initialised-and-stopped state and then resets, so the reset is exercised in every order and a reset that does nothing fails the fact. The fact cannot tell whether the reset also clears `_stopped`, because `Initialize()` clears it too; the seam's code is given in full, so that half rests on the code and its review.
- **Execution line:** `plan-lint` may warn that one heavy task out of eight argues for inline. The project's standing rule (CLAUDE.md, and the `next-phase` skill) is subagent execution for plans in this repository.
- **Spec §6 item 8 says `xUnit1051` is the only xUnit suppression.** Four imaging test files already disable `xUnit1031` or `xUnit1051` by pragma, each with its reason (`git grep -n "pragma warning disable xUnit" -- tests`, 2026-10-10). The plan reads item 8 as "the branch adds no suppression other than `xUnit1051` in `tests/Directory.Build.props`", which Task 8 Step 8 checks; removing the old pragmas is not in the spec.
- **The parallelism cap:** the old comment in `ParallelismCap.cs` said the 16-thread cap was verified as honoured; that check was made for `CollectionBehavior`. The trial shows the imaging suite green with `Parallelization(MaxThreads = 16)` (3476 tests, 0 failed), not that 16 threads are in effect, so the new comment claims no verification.
- **The 30,000-character guard** was never reached by a real command (the longest expression of the trial is a few thousand characters); it was exercised on 2026-10-10 by a copy of the runner with the limit lowered to 300.
- **Task 4 runs `tools/test-imaging.sh` on the new stack:** it reads only `--list-tests`, `--filter-namespace`, `--no-ansi` and the `total:`/`failed:` summary lines, which 4.0.2 prints unchanged (C3); in the trial it ran `Darkraise.Imaging.Tests.Primitives` (3 tests) and the whole editor suite (2015 in 11 shards) on 4.0.2.
- **Spec §6 item 7 says `rg`:** it is not on Git Bash's PATH here (`which rg`, 2026-10-10), so Tasks 6 to 8 run the same pattern through `git grep`.
- **Spec §3.1** was amended on 2026-10-10: `global.json` lands with the core and Win32UI move (Task 3), not with all four; the imaging suites are never run through `dotnet test` in between (`tools/test-imaging.sh` runs their executables).
- `tools/test.sh` is `100644` in the git index while `tools/test-imaging.sh` is `100755` (`git ls-files -s`, 2026-10-10); Git Bash on Windows runs either, and Task 5 sets the bit so the index matches the script CI used to call.
- `npx --yes js-yaml@4 .github/workflows/ci.yml` exits 0 on this machine (2026-10-10); no `actionlint` or Python YAML module is installed.
- Hosted CI (spec §6 item 11) cannot be run from this machine: it closes as `verify` on the owner's `feat/**` push.

## Task index

1. MessageLoop reset seam and an order-independent lifecycle fact
2. Declare the test stack versions once
3. Move core and Win32UI to xunit.v3 4.0.2
4. Move the imaging and editor suites to xunit.v3 4.0.2
5. One runner for the four suites
6. CI through the runner
7. Docs
8. Acceptance

---

### Task 1: MessageLoop reset seam and an order-independent lifecycle fact

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/MessageLoop.cs` (between the end of `Initialize()` and the doc comment of `Run()`, near line 106)
- Modify: `tests/Darkraise.Win32UI.Tests/MessageLoopTests.cs:65-96` (the fact `Lifecycle_InitializeInstallsContext_StopRejectsMarshaling_ReinitializeRecovers`)

**Interfaces:**
- Consumes: nothing.
- Produces: `internal static void MessageLoop.ResetForTest()`, used only by this fact.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Rewrite the fact so it starts from a known state**

In `tests/Darkraise.Win32UI.Tests/MessageLoopTests.cs`, replace the whole body of `Lifecycle_InitializeInstallsContext_StopRejectsMarshaling_ReinitializeRecovers` (keep the two comment lines above its `[Fact]` and the method's signature) with:

```csharp
    {
        // A sibling fact may already have initialized or stopped the static loop. Start from that
        // state on purpose, then reset, so the sequence below holds in any test order.
        MessageLoop.Initialize();
        MessageLoop.NotifyStopped();
        MessageLoop.ResetForTest();
        try
        {
            // Before Initialize: cross-thread marshaling has nobody to pump it — must throw, not deadlock.
            Assert.False(MessageLoop.IsInitialized);
            Assert.IsType<InvalidOperationException>(InvokeFromBackgroundThread());

            // Initialize marks this thread as the UI thread and installs the SynchronizationContext.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.IsInitialized);
            Assert.True(MessageLoop.CheckAccess());
            Assert.IsType<Win32UISynchronizationContext>(SynchronizationContext.Current);

            // Idempotent: a second Initialize must not throw or steal thread affinity.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.CheckAccess());

            // Send on the UI thread runs inline.
            var sent = false;
            SynchronizationContext.Current!.Send(_ => sent = true, null);
            Assert.True(sent);

            // After the pump stops, cross-thread marshaling must throw, not deadlock.
            MessageLoop.NotifyStopped();
            Assert.IsType<InvalidOperationException>(InvokeFromBackgroundThread());

            // Re-initialize recovers.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.CheckAccess());
        }
        finally
        {
            // Leaves the loop usable for any later test, whichever assertion failed.
            MessageLoop.Initialize();
        }
    }
```

Every assertion of the old body is still there, in the same order. No other fact in the file changes.

- [ ] **Step 2: Run it to see it fail**

Run: `cd /c/Repositories/Personal/darkraise-framework && bash tools/test.sh --project win32ui MessageLoopTests`
Expected: under `--- win32ui: build errors`, a line with `error CS0117: 'MessageLoop' does not contain a definition for 'ResetForTest'`, and `exit 1`.

- [ ] **Step 3: Add the seam**

In `src/Darkraise.Win32UI/Core/MessageLoop.cs`, insert between the closing brace of `Initialize()` and the `/// <summary>` line that starts the doc comment of `public static int Run()`:

```csharp
    // Test seam: returns the static loop to its never-initialized state, which nothing in production
    // can do, so a test of the Initialize lifecycle holds whichever test ran before it.
    internal static void ResetForTest()
    {
        _uiThreadId = 0;
        _stopped = false;
    }

```

`Darkraise.Win32UI.Tests` already sees the assembly's internals.

- [ ] **Step 4: Run it to see it pass**

Run: `bash tools/test.sh --project win32ui MessageLoopTests`
Expected: `Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10` and `exit 0`.

- [ ] **Step 5: Run the whole Win32UI suite**

Run (about two minutes; Bash timeout 600000 ms): `bash tools/test.sh --project win32ui --no-build`
Expected: `Passed!  - Failed:     0, Passed: 11963, Skipped:     1, Total: 11964` and `exit 0`.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Core/MessageLoop.cs tests/Darkraise.Win32UI.Tests/MessageLoopTests.cs
git add src/Darkraise.Win32UI/Core/MessageLoop.cs tests/Darkraise.Win32UI.Tests/MessageLoopTests.cs
git commit -m "test(win32ui): reset MessageLoop in lifecycle fact"
```

### Task 2: Declare the test stack versions once

**Files:**
- Create: `tests/Directory.Build.props`

**Interfaces:**
- Consumes: the root `Directory.Build.props` (`VersionPrefix` 2.0.0), which this file imports.
- Produces: C2.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 2 = 4

- [ ] **Step 1: See that the properties do not exist yet**

Run: `cd /c/Repositories/Personal/darkraise-framework && dotnet msbuild tests/Darkraise.Tests/Darkraise.Tests.csproj -getProperty:XunitV3Version -getProperty:TestingPlatformVersion -getProperty:VersionPrefix`
Expected: the two new properties are empty and the root version is there:

```json
{
  "Properties": {
    "XunitV3Version": "",
    "TestingPlatformVersion": "",
    "VersionPrefix": "2.0.0"
  }
}
```

- [ ] **Step 2: Create the file**

Create `tests/Directory.Build.props` with the Write tool:

```xml
<Project>
  <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />

  <PropertyGroup>
    <XunitV3Version>4.0.2</XunitV3Version>
    <TestingPlatformVersion>2.5.1</TestingPlatformVersion>
    <!-- xUnit1051 asks every call to take TestContext.Current.CancellationToken; these tests finish in milliseconds. -->
    <NoWarn>$(NoWarn);xUnit1051</NoWarn>
  </PropertyGroup>
</Project>
```

MSBuild stops at the nearest `Directory.Build.props`, so without the `Import` line all eight projects under `tests/` would lose the root file's properties (the version, `IsPackable`, the package metadata).

- [ ] **Step 3: See the properties and the root version**

Run: `dotnet msbuild tests/Darkraise.Tests/Darkraise.Tests.csproj -getProperty:XunitV3Version -getProperty:TestingPlatformVersion -getProperty:VersionPrefix`
Expected:

```json
{
  "Properties": {
    "XunitV3Version": "4.0.2",
    "TestingPlatformVersion": "2.5.1",
    "VersionPrefix": "2.0.0"
  }
}
```

A `VersionPrefix` that is empty means the `Import` line is wrong.

Run: `dotnet msbuild tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -getProperty:NoWarn`
Expected: `;xUnit1051;CA1707;CA1861`.

- [ ] **Step 4: Check a built assembly still carries the root version**

```bash
timeout 900 dotnet build tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj -c Release --no-incremental -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'; echo "exit ${PIPESTATUS[0]}"
pwsh -NoProfile -Command "(Get-Item tests/Darkraise.Imaging.Testing/bin/Release/net10.0/Darkraise.Imaging.Testing.dll).VersionInfo.FileVersion"
```

Expected: `exit 0` with no error line, then `2.0.0.0`. A `1.0.0.0` means the `Import` line is wrong.

- [ ] **Step 5: Check the suites are untouched**

Run: `bash tools/test.sh --project core`
Expected: `Passed!  - Failed:     0, Passed:  2138, Skipped:    17, Total:  2155` and `exit 0` (the file changes nothing for a project that reads neither property).

- [ ] **Step 6: Commit**

```bash
dotnet build-server shutdown
git add tests/Directory.Build.props
git commit -m "chore(tests): declare test stack versions once"
```

### Task 3: Move core and Win32UI to xunit.v3 4.0.2

**Files:**
- Create: `global.json`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Modify: `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`
- Modify (delete one `using` line each): `tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs`, `tests/Darkraise.Win32UI.Tests/Layout/StressLayoutTimingTests.cs`, `tests/Darkraise.Win32UI.Tests/Layout/OrganicIslandPackerTests.cs`, `tests/Darkraise.Win32UI.Tests/Layout/LayoutPropertyTests.cs`, `tests/Darkraise.Win32UI.Tests/NodeGraphScaleTests.cs`, `tests/Darkraise.Win32UI.Tests/NodeGraphRoutingTimingTests.cs`

**Interfaces:**
- Consumes: C2 (`$(XunitV3Version)`, `$(TestingPlatformVersion)`); Task 1's fact, without which the Win32UI suite fails under xUnit 4's test order.
- Produces: the core and Win32UI executables of C3; the root `global.json` that makes `dotnet test` use the Microsoft Testing Platform runner.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Select the runner**

Create `global.json` in `FW` with the Write tool. It pins no SDK:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

- [ ] **Step 2: Move the core project**

In `tests/Darkraise.Tests/Darkraise.Tests.csproj`, replace

```xml
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
  </ItemGroup>
```

with

```xml
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="xunit.v3" Version="$(XunitV3Version)" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$(TestingPlatformVersion)" />
  </ItemGroup>
```

Nothing else in the file changes.

- [ ] **Step 3: Move the Win32UI project**

In `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`, replace

```xml
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
  </ItemGroup>
```

with

```xml
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" />
    <PackageReference Include="xunit.v3" Version="$(XunitV3Version)" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$(TestingPlatformVersion)" />
  </ItemGroup>
```

Nothing else in the file changes.

- [ ] **Step 4: Build core to see what the move breaks**

Run: `cd /c/Repositories/Personal/darkraise-framework && bash tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: `--- errors (1)`, the line `tests\Darkraise.Tests\Games\SpaceRanger\ScriptSchemaCorpusTests.cs(13,13): error CS0234: The type or namespace name 'Abstractions' does not exist in the namespace 'Xunit' (are you missing an assembly reference?)`, and `errors: 1  warnings: 0  exit: 1`. Any other error: stop and report BLOCKED with the output.

- [ ] **Step 5: Delete the six stale usings**

`ITestOutputHelper` lives in the `Xunit` namespace in xUnit v3, which both projects already import globally. In each of the six `.cs` files of the Files block, delete the line `using Xunit.Abstractions;` and nothing else (in `ScriptSchemaCorpusTests.cs` the `using Xunit;` line above it stays).

Check: `git grep -n "Xunit.Abstractions" -- tests` prints nothing.

- [ ] **Step 6: Build both projects**

```bash
bash tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj
bash tools/build.sh tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj
```

Expected: each ends `errors: 0  warnings: <a number>  exit: 0` (core prints `warnings: 6`; warnings are allowed; `tools/build.sh` shuts the build server down itself). The second build takes a few minutes: run it as a background Bash task with a 1200000 ms timeout.

- [ ] **Step 7: Run core**

Run: `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests.exe --no-ansi | tail -6`
Expected: the summary (C3) with `total: 2155`, `failed: 0`, `succeeded: 2138`, `skipped: 17`.

Run: `timeout 900 dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj 2>&1 | tail -6`
Expected: `Test run summary: Passed!` with `total: 2155`: `dotnet test` now drives the suite through the root `global.json`.

- [ ] **Step 8: Run Win32UI twice**

Run, twice, each about 70 seconds (Bash timeout 600000 ms): `timeout 500 tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.exe --no-ansi | tail -6`
Expected, both times: `total: 11964`, `failed: 0`, `succeeded: 11963`, `skipped: 1`, and a `duration` under three minutes (collections still run in parallel; a serial run takes many times longer).

Run: `timeout 300 tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.exe --no-ansi --filter-trait "Category=Timing" | tail -6`
Expected: `total: 5`, `failed: 0` (the facts of the non-parallel `LayoutTiming` collection). The whole-suite runs above, with `failed: 0`, cover the facts of the non-parallel `AutomationWindows` collection.

- [ ] **Step 9: Format and commit**

```bash
dotnet build-server shutdown
csharpier format tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs tests/Darkraise.Win32UI.Tests/Layout/StressLayoutTimingTests.cs tests/Darkraise.Win32UI.Tests/Layout/OrganicIslandPackerTests.cs tests/Darkraise.Win32UI.Tests/Layout/LayoutPropertyTests.cs tests/Darkraise.Win32UI.Tests/NodeGraphScaleTests.cs tests/Darkraise.Win32UI.Tests/NodeGraphRoutingTimingTests.cs
git add global.json tests/Darkraise.Tests/Darkraise.Tests.csproj tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj tests/Darkraise.Tests/Games/SpaceRanger/ScriptSchemaCorpusTests.cs tests/Darkraise.Win32UI.Tests/Layout/StressLayoutTimingTests.cs tests/Darkraise.Win32UI.Tests/Layout/OrganicIslandPackerTests.cs tests/Darkraise.Win32UI.Tests/Layout/LayoutPropertyTests.cs tests/Darkraise.Win32UI.Tests/NodeGraphScaleTests.cs tests/Darkraise.Win32UI.Tests/NodeGraphRoutingTimingTests.cs
git commit -m "test(tests): move core, Win32UI to xunit.v3 4.0.2"
```

### Task 4: Move the imaging and editor suites to xunit.v3 4.0.2

**Files:**
- Modify: `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj`
- Modify: `tests/Darkraise.Imaging.Tests/ParallelismCap.cs` (lines 1, 3-4 and 41)

**Interfaces:**
- Consumes: C2.
- Produces: the imaging and editor executables of C3.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Move the imaging project**

In `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`, delete the line

```xml
    <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
```

and replace

```xml
    <PackageReference Include="xunit.v3" Version="1.0.0" />
    <PackageReference Include="Microsoft.Testing.Platform" Version="1.9.1" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="1.9.1" />
```

with

```xml
    <PackageReference Include="xunit.v3" Version="$(XunitV3Version)" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$(TestingPlatformVersion)" />
```

(`xunit.v3` 4.0.2 brings `Microsoft.Testing.Platform` 2.5.1 itself.) Nothing else in the file changes: `TreatWarningsAsErrors`, `AnalysisLevel`, the `NoWarn` line and `UseMicrosoftTestingPlatformRunner` stay.

- [ ] **Step 2: Move the editor project**

Make the same two edits in `tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj`: delete its `<TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>` line, and replace its three `PackageReference` lines (`xunit.v3` 1.0.0, `Microsoft.Testing.Platform` 1.9.1, `Microsoft.Testing.Extensions.TrxReport` 1.9.1) with:

```xml
    <PackageReference Include="xunit.v3" Version="$(XunitV3Version)" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$(TestingPlatformVersion)" />
```

- [ ] **Step 3: Build the imaging suite to see what the move breaks**

```bash
cd /c/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; echo "exit ${PIPESTATUS[0]}"
```

Expected: one error, `ParallelismCap.cs(41,31): error CS0619: 'CollectionBehaviorAttribute.MaxParallelThreads' is obsolete: 'Please set ParallelizationAttribute.MaxThreads instead. This property will be removed in the next major version.'`, and `exit 1`. Any other error: stop and report BLOCKED with the output.

- [ ] **Step 4: Port the parallelism cap**

In `tests/Darkraise.Imaging.Tests/ParallelismCap.cs` make three edits and leave the rest of the comment as it is:

Line 1, `using Xunit;`, becomes:

```csharp
using Xunit.v3;
```

Lines 3 and 4,

```csharp
// Fixes collection parallelism at 16 threads. Verified empirically that xUnit v3's
// CollectionBehaviorAttribute IS honored by the Microsoft.Testing.Platform runner this project uses.
```

become:

```csharp
// Fixes test parallelism at 16 threads. xUnit 4 made CollectionBehaviorAttribute.MaxParallelThreads obsolete;
// ParallelizationAttribute.MaxThreads (namespace Xunit.v3) is its replacement.
```

Line 41, `[assembly: CollectionBehavior(MaxParallelThreads = 16)]`, becomes:

```csharp
[assembly: Parallelization(MaxThreads = 16)]
```

The attribute is `Xunit.v3.ParallelizationAttribute`: under `using Xunit;` it does not compile.

- [ ] **Step 5: Build both suites strict**

```bash
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; echo "exit ${PIPESTATUS[0]}"
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; echo "exit ${PIPESTATUS[0]}"
dotnet build-server shutdown
```

Expected: no error or warning line and `exit 0`, twice. Both projects are warnings-as-errors, so this also shows that `EngineFixture`, `PortableAttribute`, `SystemFontDependentAttribute`, `Assert.SkipUnless`/`SkipWhen` and `TestContext.Current.AddWarning` compile unchanged and that no xUnit analyzer rule other than the suppressed `xUnit1051` fires. An error here: stop and report BLOCKED with the output; do not suppress it.

- [ ] **Step 6: Check the two trait attributes still tag tests**

```bash
E=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
"$E" --list-tests --no-ansi --filter-trait "Category=SystemFontDependent" | grep "Test discovery summary" | cut -c1-45
"$E" --list-tests --no-ansi --filter-trait "Category=Portable" | grep "Test discovery summary" | cut -c1-45
```

Expected: `Test discovery summary: found 10 test(s)` and `Test discovery summary: found 380 test(s)`, the same two counts as before the move.

- [ ] **Step 7: Run both suites**

Start as a background Bash task with a 3600000 ms timeout (about ten minutes): `bash tools/test-imaging.sh --no-build --timeout 3600`
Expected: 32 shard lines, each ending `failed 0`, then `--- summary: 3476 tests in 32 shards` and `exit 0`.

Then (about a minute): `bash tools/test-imaging.sh --project editor --no-build`
Expected: 11 shard lines, each ending `failed 0`, then `--- summary: 2015 tests in 11 shards` and `exit 0`.

- [ ] **Step 8: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Tests/ParallelismCap.cs
git add tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj tests/Darkraise.Imaging.Tests/ParallelismCap.cs
git commit -m "test(imaging): move suites to xunit.v3 4.0.2"
```

### Task 5: One runner for the four suites

**Files:**
- Modify: `tools/lib.sh`
- Modify: `tools/test.sh` (replace the whole file)
- Modify: `tools/orphans.ps1:5`

**Interfaces:**
- Consumes: C3 (the four executables, their summary block and exit codes).
- Produces: C4 and C5.

**Items:** 25, 16
**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: See the old runner refuse the new interface**

Run: `cd /c/Repositories/Personal/darkraise-framework && bash tools/test.sh --project imaging --no-build --shard Darkraise.Imaging.Tests.Primitives; echo "exit $?"`
Expected: `unknown --project 'imaging' (core|win32ui|all)` and `exit 2`.

- [ ] **Step 2: Add the suite table to the shared helpers**

In `tools/lib.sh`, delete these two lines (only `tools/test.sh` read them):

```bash
CORE_TESTS_PROJ="$ROOT/tests/Darkraise.Tests/Darkraise.Tests.csproj"
WIN32UI_TESTS_PROJ="$ROOT/tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj"
```

and append at the end of the file, after `build_server_shutdown`, one empty line and then:

```bash
# The test suites tools/test.sh drives. Sets SUITE_ASM (assembly, project and executable name), SUITE_TFM,
# SUITE_CONFIG (the default configuration) and SUITE_MODE: "whole" is one process, "sharded" one process per
# namespace. Returns 1 for a name that is not a suite.
suite_info() {
  case "$1" in
    core) SUITE_ASM=Darkraise.Tests; SUITE_TFM=net10.0; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    win32ui) SUITE_ASM=Darkraise.Win32UI.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    imaging) SUITE_ASM=Darkraise.Imaging.Tests; SUITE_TFM=net10.0; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    editor) SUITE_ASM=Darkraise.Imaging.Editor.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    *) return 1 ;;
  esac
}
```

- [ ] **Step 3: Replace the runner**

Replace the whole of `tools/test.sh` with the Write tool:

```bash
#!/usr/bin/env bash
# Run the test suites the safe way: each suite's own executable (Microsoft Testing Platform), every test
# process bounded by a timeout, failures printed once, leftover test processes from this run killed, the
# build server shut down afterwards. A Windows tool: Git Bash on a developer machine and the Windows CI jobs.
#
#   tools/test.sh                                  core, then win32ui
#   tools/test.sh --project all                    core, win32ui, imaging, editor (or a comma list of them)
#   tools/test.sh --project win32ui NodeGraph      only tests whose fully qualified name contains NodeGraph
#   tools/test.sh --exclude-trait Category=Timing  leave out the tests carrying that trait (repeatable)
#   tools/test.sh --project imaging --shard Darkraise.Imaging.Tests.Color   one namespace (exact; repeatable)
#   tools/test.sh -c Release --no-build            one configuration for every selected suite; skip the build
#   tools/test.sh --timeout 3600                   budget per test process in seconds (default 1800)
#   tools/test.sh --trx <dir>                      also write one TRX file per test process into <dir>
#   tools/test.sh --raw                            also print the untouched test output
#
# core and win32ui run whole, in Debug, so Debug-only facts keep running. imaging and editor run in Release,
# one process per namespace: the corpus namespaces need gigabytes each and never share a process.
# Exit: 0 when every selected suite passed, 1 otherwise, 2 for bad arguments.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; TEXT=""; NOBUILD=""; RAW=""; PROJECT="core,win32ui"; CONFIG=""; TRX_DIR=""
SHARDS=(); EXCLUDES=()
bad_arguments() { echo "$1" >&2; exit 2; }
needs_value() { [ $# -ge 2 ] || bad_arguments "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) needs_value "$@"; TIMEOUT="$2"; shift 2 ;;
    --project) needs_value "$@"; PROJECT="$2"; shift 2 ;;
    --shard) needs_value "$@"; SHARDS+=("$2"); shift 2 ;;
    --exclude-trait) needs_value "$@"; EXCLUDES+=("$2"); shift 2 ;;
    -c) needs_value "$@"; CONFIG="$2"; shift 2 ;;
    --trx) needs_value "$@"; TRX_DIR="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    --raw) RAW=1; shift ;;
    -h|--help) sed -n '2,18p' "$0"; exit 0 ;;
    -*) bad_arguments "unknown option '$1'" ;;
    *) [ -z "$TEXT" ] || bad_arguments "one filter text at most: '$TEXT' and '$1'"; TEXT="$1"; shift ;;
  esac
done

[[ "$TIMEOUT" =~ ^[0-9]+$ ]] || bad_arguments "--timeout takes seconds, not '$TIMEOUT'"
case "$CONFIG" in ""|Debug|Release) ;; *) bad_arguments "-c takes Debug or Release, not '$CONFIG'" ;; esac
for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do
  [[ "$trait" =~ ^[^=]+=.+$ ]] || bad_arguments "--exclude-trait takes Name=Value, not '$trait'"
done
[ "$PROJECT" = all ] && PROJECT="core,win32ui,imaging,editor"
IFS=',' read -r -a SUITES <<<"$PROJECT"
for suite in "${SUITES[@]}"; do
  suite_info "$suite" || bad_arguments "unknown suite '$suite' (core, win32ui, imaging, editor or all)"
  if [ ${#SHARDS[@]} -gt 0 ] && [ "$SUITE_MODE" != sharded ]; then
    bad_arguments "--shard applies to imaging and editor only, not to $suite"
  fi
done

# xUnit refuses its VSTest-syntax --filter next to any other filter option. So without filter text the
# simple options are used (--filter-not-trait, --filter-namespace), and with text everything goes into one
# expression. Its syntax needs a backslash before each of \ ( ) & | = ! ~
escape_filter() { printf '%s' "$1" | sed -E 's/[\\()&|=!~]/\\&/g'; }
SIMPLE=(); EXPRESSION=""
if [ -n "$TEXT" ]; then
  EXPRESSION="FullyQualifiedName~$(escape_filter "$TEXT")"
  for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do
    EXPRESSION+="&${trait%%=*}!=$(escape_filter "${trait#*=}")"
  done
else
  for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do SIMPLE+=(--filter-not-trait "$trait"); done
fi

# Sets FILTER_ARGS for one test process. $1: the namespace, empty for a whole suite. $2: with filter text,
# the classes the listing found directly in that namespace, space separated.
build_filter() {
  local ns=$1 classes=$2 expression=$EXPRESSION group="" class
  FILTER_ARGS=()
  if [ -z "$TEXT" ]; then
    FILTER_ARGS=(${SIMPLE[@]+"${SIMPLE[@]}"})
    [ -n "$ns" ] && FILTER_ARGS+=(--filter-namespace "$ns")
    return 0
  fi
  if [ -n "$ns" ]; then
    # "Ns.Class." is the class's own tests, "Ns.Class+" those of its nested classes.
    for class in $classes; do
      group+="${group:+|}FullyQualifiedName~$ns.$class.|FullyQualifiedName~$ns.$class+"
    done
    expression+="&($group)"
  fi
  if [ ${#expression} -gt 30000 ]; then
    echo "the filter expression is ${#expression} characters long (limit 30000): give a narrower filter text"
    return 1
  fi
  FILTER_ARGS=(--filter "$expression")
}

field() { printf '%s\n' "$2" | sed -nE "s/^[[:space:]]+$1: ([0-9]+).*/\\1/p" | tail -1; }

# Runs one test process and prints its totals. $1: label; $2: TRX file name; $3: executable; the rest: its
# filter arguments. Sets RAN (tests run) and returns 0 passed, 1 failed, 8 no test matched.
run_process() {
  local label=$1 trx=$2 exe=$3 out rc total failed succeeded skipped; shift 3
  local args=(--no-ansi "$@")
  [ -n "$TRX_DIR" ] && args+=(--report-trx --report-trx-filename "$trx" --results-directory "$TRX_DIR")
  out=$(timeout "$TIMEOUT" "$exe" "${args[@]}" 2>&1); rc=$?
  printf '%s\n' "$out" >>"$LOG"
  [ -n "$RAW" ] && printf '%s\n' "$out"
  total=$(field total "$out"); failed=$(field failed "$out")
  succeeded=$(field succeeded "$out"); skipped=$(field skipped "$out"); RAN=${total:-0}
  printf '%-60s total %5s  failed %s  succeeded %s  skipped %s\n' "$label" "${total:-?}" "${failed:-?}" \
    "${succeeded:-?}" "${skipped:-?}"
  [ $rc -eq 8 ] && return 8
  [ $rc -eq 0 ] && return 0
  [ $rc -eq 124 ] && echo "  TIMED OUT after ${TIMEOUT}s"
  printf '%s\n' "$out" | grep -E "^failed " | awk '!seen[$0]++' | head -100
  echo "  exit $rc"
  return 1
}

# A suite that ran no test: fine when filter text was given (it matched nothing here), a failure otherwise.
no_tests() {
  if [ -n "$TEXT" ]; then echo "$1: the filter matched nothing in this suite"; return 0; fi
  echo "$1: no tests ran"; return 1
}

run_whole() {
  local suite=$1 exe=$2
  build_filter "" "" || return 1
  run_process "$suite" "$suite.trx" "$exe" ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"}
  case $? in 0) return 0 ;; 8) no_tests "$suite" ;; *) return 1 ;; esac
}

run_sharded() {
  local suite=$1 exe=$2 listing listed ns class rc=0 sum=0 parsed=0
  local -A count=() classes=()
  local selected=()
  build_filter "" "" || return 1
  listing=$(timeout 600 "$exe" --list-tests --no-ansi ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"} 2>&1)
  printf '%s\n' "$listing" >>"$LOG"
  listed=$(printf '%s\n' "$listing" | sed -nE 's/^Test discovery summary: found ([0-9]+) test.*/\1/p' | tail -1)
  if [ -z "$listed" ]; then echo "$suite: the listing reports no test count (see the log)"; return 1; fi
  if [ "$listed" -eq 0 ]; then no_tests "$suite"; return; fi

  # A listed test reads "<namespace>.<class>.<method>", then its arguments when it is a theory row.
  while IFS=$'\t' read -r ns class; do
    count[$ns]=$(( ${count[$ns]:-0} + 1 )); parsed=$((parsed + 1))
    class=${class%%+*}
    case " ${classes[$ns]:-} " in *" $class "*) ;; *) classes[$ns]="${classes[$ns]:-} $class" ;; esac
  done < <(printf '%s\n' "$listing" \
    | sed -nE "s/^[[:space:]]+(${SUITE_ASM//./\\.}(\\.[^ .(]+)*)\\.([^ .(]+)\\.[^ .(]+([ (].*)?\$/\\1\\t\\3/p")
  if [ "$parsed" -ne "$listed" ]; then
    echo "$suite: $listed tests listed but $parsed have a name under $SUITE_ASM: the rest belong to no shard"
    return 1
  fi

  if [ ${#SHARDS[@]} -gt 0 ]; then
    for ns in "${SHARDS[@]}"; do
      if [ -n "${count[$ns]:-}" ]; then selected+=("$ns"); else no_tests "$suite $ns" || rc=1; fi
    done
  else
    mapfile -t selected < <(printf '%s\n' "${!count[@]}" | sort)
  fi

  for ns in ${selected[@]+"${selected[@]}"}; do
    build_filter "$ns" "${classes[$ns]}" || return 1
    run_process "$ns" "$suite-$ns.trx" "$exe" "${FILTER_ARGS[@]}" || rc=1
    sum=$((sum + RAN))
    # A theory's rows can run as more tests than list; fewer means part of the namespace never ran.
    if [ "$RAN" -lt "${count[$ns]}" ]; then
      echo "  ran $RAN of the ${count[$ns]} tests listed in $ns"; rc=1
    fi
  done
  echo "$suite: $sum tests in ${#selected[@]} shards"
  return $rc
}

START=$(date +%s)
OVERALL=0
IMAGES=""
[ -n "$TRX_DIR" ] && { mkdir -p "$TRX_DIR"; TRX_DIR=$(winpath "$(cd "$TRX_DIR" && pwd)"); }

for suite in "${SUITES[@]}"; do
  suite_info "$suite"
  config=${CONFIG:-$SUITE_CONFIG}
  exe="$ROOT/tests/$SUITE_ASM/bin/$config/$SUITE_TFM/$SUITE_ASM.exe"
  IMAGES+="${IMAGES:+|}${SUITE_ASM//./\\.}"
  LOG="$RUN_DIR/test-$suite-$(date +%Y%m%d-%H%M%S).log"
  echo "=== $suite: $SUITE_ASM ($config, $SUITE_MODE, timeout ${TIMEOUT}s per process, log: $(winpath "$LOG"))"

  if [ -z "$NOBUILD" ]; then
    if ! timeout 900 dotnet build "$ROOT/tests/$SUITE_ASM/$SUITE_ASM.csproj" -c "$config" -v q -nologo >"$LOG" 2>&1; then
      echo "--- $suite: build errors"
      grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++' | head -50
      echo "$suite: build failed"; OVERALL=1; continue
    fi
  fi
  if [ ! -x "$exe" ]; then echo "$suite: test executable not found: $(winpath "$exe")"; OVERALL=1; continue; fi

  if [ "$SUITE_MODE" = sharded ]; then run_sharded "$suite" "$exe"; else run_whole "$suite" "$exe"; fi
  if [ $? -eq 0 ]; then echo "$suite: passed"; else echo "$suite: FAILED"; OVERALL=1; fi
done

kill_spawned_since "^($IMAGES)\\.exe\$" "$START"
build_server_shutdown
echo "exit $OVERALL"
exit $OVERALL
```

- [ ] **Step 4: Teach the orphan list the suite names**

In `tools/orphans.ps1`, line 5,

```powershell
$names = 'testhost|dotnet|Darkraise\.Win32UIDemo|DarkraiseModder|VBCSCompiler|MSBuild'
```

becomes:

```powershell
$names = 'testhost|dotnet|Darkraise\.Win32UIDemo|DarkraiseModder|VBCSCompiler|MSBuild|Darkraise\.(Imaging\.(Editor\.)?|Win32UI\.)?Tests\.exe'
```

- [ ] **Step 5: Check the script parses and the bad-argument paths**

```bash
bash -n tools/test.sh && bash -n tools/lib.sh && echo syntax-ok
bash tools/test.sh --project nope; echo "exit $?"
bash tools/test.sh --project core --shard X; echo "exit $?"
bash tools/test.sh -c Foo; echo "exit $?"
bash tools/test.sh --project core --no-build a b; echo "exit $?"
```

Expected: `syntax-ok`; then, each followed by `exit 2`: `unknown suite 'nope' (core, win32ui, imaging, editor or all)`, `--shard applies to imaging and editor only, not to core`, `-c takes Debug or Release, not 'Foo'`, `one filter text at most: 'a' and 'b'`.

- [ ] **Step 6: Check the filter, shard, TRX and timeout paths**

Run each command and compare with its expected lines (the `=== <suite>: …` line and the path of the log are not listed). Every row finishes within a minute. The executables exist from Tasks 3 and 4, so every command uses `--no-build`.

| Command (after `bash tools/test.sh`) | Expected |
|---|---|
| `--project core,win32ui --no-build XPathTests` | `core … total   170  failed 0  succeeded 170  skipped 0`, `core: passed`, `win32ui … total     0 …`, `win32ui: the filter matched nothing in this suite`, `win32ui: passed`, `exit 0` |
| `--project core --no-build 'Html&x'` | `core: the filter matched nothing in this suite`, `exit 0` (unescaped, the same text would run 650 tests) |
| `--project win32ui --no-build NodeGraph` | `win32ui … total  1380  failed 0  succeeded 1380  skipped 0`, `exit 0` |
| `--project win32ui --no-build Layout --exclude-trait Category=Timing` | `win32ui … total   449  failed 0  succeeded 449  skipped 0`, `exit 0` |
| `--project imaging --no-build --shard Darkraise.Imaging.Tests.Nope` | `imaging Darkraise.Imaging.Tests.Nope: no tests ran`, `imaging: 0 tests in 0 shards`, `imaging: FAILED`, `exit 1` |
| `--project imaging --no-build --shard Darkraise.Imaging.Tests.Text` | `Darkraise.Imaging.Tests.Text … total    47  failed 0  succeeded 47  skipped 0`, `imaging: 47 tests in 1 shards`, `exit 0` |
| `--project imaging --no-build --shard Darkraise.Imaging.Tests.Text --exclude-trait Category=SystemFontDependent` | `Darkraise.Imaging.Tests.Text … total    43 …`, `imaging: 43 tests in 1 shards`, `exit 0` |
| `--project imaging --no-build --shard Darkraise.Imaging.Tests.Color Icc` | `Darkraise.Imaging.Tests.Color … total    46  failed 0  succeeded 46  skipped 0`, `imaging: 46 tests in 1 shards`, `exit 0` |
| `--project imaging --no-build Icc` | 8 shard lines, the first `Darkraise.Imaging.Tests.Color … total    46 …`, then `imaging: 70 tests in 8 shards`, `exit 0` |

Then the TRX files and the timeout:

```bash
rm -rf "$TEMP/cp3-trx"
bash tools/test.sh --project core --no-build --trx "$TEMP/cp3-trx" | tail -2
bash tools/test.sh --project editor --no-build --shard Darkraise.Imaging.Editor.Tests.Mvvm --trx "$TEMP/cp3-trx" | tail -2
ls "$TEMP/cp3-trx"; rm -rf "$TEMP/cp3-trx"
bash tools/test.sh --project win32ui --no-build --timeout 3 | tail -5
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: `core: passed`, `exit 0`; `editor: passed`, `exit 0`; the two files `core.trx` and `editor-Darkraise.Imaging.Editor.Tests.Mvvm.trx`; then `win32ui … total     ?  failed ?  succeeded ?  skipped ?`, `  TIMED OUT after 3s`, `  exit 124`, `win32ui: FAILED`, `exit 1`; and the orphan list names no `Darkraise.*Tests.exe` process (the `pwsh` that runs the list itself may appear as a `dotnet.exe` line).

- [ ] **Step 7: Check a failing test is reported once**

Create `tests/Darkraise.Tests/DeliberateFailureTests.cs` with the Write tool:

```csharp
namespace Darkraise.Tests;

public class DeliberateFailureTests
{
    [Fact]
    public void Fails() => Assert.Equal(1, 2);
}
```

Run: `bash tools/test.sh --project core DeliberateFailure | tail -6`
Expected: `core … total     1  failed 1  succeeded 0  skipped 0`, `failed Darkraise.Tests.DeliberateFailureTests.Fails (<n>ms)`, `  exit 2`, `core: FAILED`, `exit 1`.

Then delete the file and rebuild so the executable no longer holds the test:

```bash
rm tests/Darkraise.Tests/DeliberateFailureTests.cs
git status --short tests/Darkraise.Tests
bash tools/test.sh --project core | tail -3
```

Expected: `git status` prints nothing for that folder; `core … total  2155  failed 0  succeeded 2138  skipped 17`, `core: passed`, `exit 0`.

- [ ] **Step 8: Run the four suites**

Start as a background Bash task with a 3600000 ms timeout (about twelve minutes): `bash tools/test.sh --project all --timeout 3600`
Expected: `core … total  2155  failed 0  succeeded 2138  skipped 17`; `win32ui … total 11964  failed 0  succeeded 11963  skipped 1`; 32 imaging shard lines, each `failed 0`, then `imaging: 3476 tests in 32 shards`; 11 editor shard lines, each `failed 0`, then `editor: 2015 tests in 11 shards`; four `<suite>: passed` lines; no line starting `  ran `; `exit 0`.

- [ ] **Step 9: Commit**

```bash
git add tools/lib.sh tools/test.sh tools/orphans.ps1
git update-index --chmod=+x tools/test.sh
git commit -m "chore(tools): run every suite through test.sh"
```

### Task 6: CI through the runner

**Files:**
- Modify: `.github/workflows/ci.yml:32-63`
- Modify: `.github/workflows/publish.yml:81-110`
- Modify: `.github/workflows/portable-tests.yml:23-33`
- Delete: `tools/test-imaging.sh`

**Interfaces:**
- Consumes: C4 (`tools/test.sh --project <suite> --no-build -c Release --exclude-trait … --trx <dir>`), C3 (the core dll for the portable job).
- Produces: nothing a later task consumes.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Rewrite the four test steps of `ci.yml`**

In `.github/workflows/ci.yml`, replace everything from the comment line `      # Wall-clock gates (Category=Timing) are calibrated to a dev machine; hosted runners are` through the line `        run: tools/test-imaging.sh --project editor --no-build --trx "$GITHUB_WORKSPACE/test-results/editor"` with:

```yaml
      # Wall-clock gates (Category=Timing) are calibrated to a dev machine; hosted runners are
      # ~2x slower and fail them without any regression. They still run locally via tools/test.sh.
      - name: Core tests
        shell: bash
        run: tools/test.sh --project core --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/core"

      - name: Win32UI tests
        shell: bash
        run: tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/win32ui"

      # SystemFontDependent goldens were pinned from a Windows-shipped font, whose outlines and hinting
      # differ between Windows builds, so hosted runners legitimately render other pixels; they run on the
      # reference machine through tools/test.sh --project imaging.
      - name: Imaging tests
        shell: bash
        run: tools/test.sh --project imaging --no-build -c Release --exclude-trait Category=SystemFontDependent --trx "$GITHUB_WORKSPACE/test-results/imaging"

      - name: Imaging editor tests
        shell: bash
        run: tools/test.sh --project editor --no-build -c Release --trx "$GITHUB_WORKSPACE/test-results/editor"
```

The replaced block's comment line `# Microsoft Testing Platform, not VSTest: the suite is its own executable.` goes on purpose: every suite is one now. In the `Upload test results` step below it, replace

```yaml
          path: |
            tests/Darkraise.Tests/TestResults
            tests/Darkraise.Win32UI.Tests/TestResults
            test-results
```

with

```yaml
          path: test-results
```

- [ ] **Step 2: Rewrite the four test steps of `publish.yml`**

In `.github/workflows/publish.yml`, replace the two steps

```yaml
      - name: Core tests
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -c Release -p:Version=${{ steps.version.outputs.version }} --filter "Category!=Timing" --logger "trx"

      - name: Win32UI tests
        run: dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --no-build -c Release -p:Version=${{ steps.version.outputs.version }} --filter "Category!=Timing" --logger "trx"
```

with

```yaml
      - name: Core tests
        shell: bash
        run: tools/test.sh --project core --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/core"

      - name: Win32UI tests
        shell: bash
        run: tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/win32ui"
```

(the runner does not build, so the `-p:Version` argument goes; the `Build` step above keeps it). Replace

```yaml
        run: tools/test-imaging.sh --no-build --trx "$GITHUB_WORKSPACE/test-results/imaging" --filter-not-trait "Category=SystemFontDependent"
```

with

```yaml
        run: tools/test.sh --project imaging --no-build -c Release --exclude-trait Category=SystemFontDependent --trx "$GITHUB_WORKSPACE/test-results/imaging"
```

and

```yaml
        run: tools/test-imaging.sh --project editor --no-build --trx "$GITHUB_WORKSPACE/test-results/editor"
```

with

```yaml
        run: tools/test.sh --project editor --no-build -c Release --trx "$GITHUB_WORKSPACE/test-results/editor"
```

and its upload `path: |` block (the same three lines as in `ci.yml`) with `          path: test-results`. The comments above the steps stay.

- [ ] **Step 3: Call the core dll in the portable job**

In `.github/workflows/portable-tests.yml`, in the `core` job, replace

```yaml
      # Wall-clock gates (Category=Timing) are calibrated to a dev machine; see ci.yml.
      - name: Test
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --filter "Category!=Timing" --logger "trx"
```

with

```yaml
      - name: Build
        run: dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release

      # Wall-clock gates (Category=Timing) are calibrated to a dev machine; see ci.yml.
      # tools/test.sh is a Windows tool, so this job runs the suite's dll itself.
      - name: Test
        run: >-
          dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll
          --no-ansi --filter-not-trait "Category=Timing"
          --report-trx --results-directory test-results/core
```

and in the same job's upload step replace `          path: tests/Darkraise.Tests/TestResults` with `          path: test-results/core`. The `imaging` job is not changed: it already calls its dll.

- [ ] **Step 4: Delete the old imaging runner**

Run: `cd /c/Repositories/Personal/darkraise-framework && git rm -q tools/test-imaging.sh`

- [ ] **Step 5: Check the workflows parse and nothing names the old commands**

```bash
for f in ci publish portable-tests; do npx --yes js-yaml@4 .github/workflows/$f.yml >/dev/null; echo "$f yaml exit $?"; done
git grep -nE "test-imaging|dotnet test tests/|TestResults" -- .github tools; echo "grep exit $?"
```

Expected: three `yaml exit 0` lines; no match and `grep exit 1`.

- [ ] **Step 6: Dry-run the CI commands locally**

Build the two suites CI runs in Release that have no Release build yet, then run the four CI lines with a scratch workspace (start the block as a background Bash task with a 3600000 ms timeout; about fifteen minutes):

```bash
cd /c/Repositories/Personal/darkraise-framework
export GITHUB_WORKSPACE="$TEMP/cp3-ci"; rm -rf "$GITHUB_WORKSPACE"
timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -v q -nologo | grep -E ": error "
timeout 1200 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Release -v q -nologo | grep -E ": error "
tools/test.sh --project core --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/core" | tail -3
tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/win32ui" | tail -3
tools/test.sh --project imaging --no-build -c Release --exclude-trait Category=SystemFontDependent --trx "$GITHUB_WORKSPACE/test-results/imaging" | tail -3
tools/test.sh --project editor --no-build -c Release --trx "$GITHUB_WORKSPACE/test-results/editor" | tail -3
for d in core win32ui imaging editor; do echo "$d $(ls "$GITHUB_WORKSPACE/test-results/$d" | wc -l)"; done
dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-not-trait "Category=Timing" --report-trx --results-directory "$(cygpath -w "$GITHUB_WORKSPACE/portable")" | tail -6
ls "$GITHUB_WORKSPACE/portable"; rm -rf "$GITHUB_WORKSPACE"
```

Expected: no error line from the builds; `core … total  2155  failed 0  succeeded 2138  skipped 17`, `core: passed`, `exit 0`; `win32ui … total 11959  failed 0  succeeded 11957  skipped 2` (Release skips one Debug-only fact more), `win32ui: passed`, `exit 0`; `imaging: 3466 tests in 32 shards`, `imaging: passed`, `exit 0`; `editor: 2015 tests in 11 shards`, `editor: passed`, `exit 0`; the counts `core 1`, `win32ui 1`, `imaging 32`, `editor 11`; the portable command's summary with `total: 2155`, `failed: 0`, and one `.trx` file in its directory.

- [ ] **Step 7: Commit**

```bash
dotnet build-server shutdown
git add .github/workflows/ci.yml .github/workflows/publish.yml .github/workflows/portable-tests.yml
git commit -m "chore(ci): run every suite through test.sh"
```

(`git rm` in Step 4 already staged the deletion.)

### Task 7: Docs

**Files:**
- Modify: `CLAUDE.md` (lines 9-10, 18, 51 and 69)
- Modify: `README.md:133-134`
- Modify: `docs/win32ui/extending-controls.md:374`

**Interfaces:**
- Consumes: C4 (the runner's synopsis) and Task 3's `global.json` (`dotnet test --project`).
- Produces: nothing a later task consumes.

**Items:** 25, 18
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: CLAUDE.md, Build Commands**

Replace the two lines that start `tools/test.sh [--project core|win32ui|all]` and `tools/test-imaging.sh [--project editor]` with this one line:

```text
tools/test.sh [--project core|win32ui|imaging|editor|all] [text] [--shard <namespace>] [--exclude-trait Name=Value] [-c Debug|Release] [--no-build] [--timeout <seconds>] [--trx <dir>] [--raw]  # each suite's own test executable (Microsoft Testing Platform), a timeout per process; default core,win32ui; imaging and editor run one namespace per process; failures once; leftover test processes killed; build server shut down
```

- [ ] **Step 2: CLAUDE.md, raw equivalents**

Replace the line that starts `Raw equivalents:` with:

```markdown
Raw equivalents: `dotnet build "Darkraise Framework.slnx"`, `dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj` (portable core), `dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` (Win32UI, Automation, generators). The root `global.json` selects the Microsoft Testing Platform runner; test options follow a literal `--`, as in `-- --filter "FullyQualifiedName~Html"`.
```

- [ ] **Step 3: CLAUDE.md, Testing & Build Gotchas**

Directly below the bullet that starts `- Suite size is ~14,000 facts`, add this bullet:

```markdown
- **All four suites are Microsoft Testing Platform executables** (xUnit v3): `tools/test.sh` runs `tests/<Suite>/bin/<Configuration>/<tfm>/<Suite>.exe`, and there is no `testhost`. xUnit's VSTest-syntax `--filter` cannot be combined with any other filter option (`--filter-namespace`, `--filter-trait`, `--filter-not-trait`): put everything into the one expression, or use only the simple options.
```

- [ ] **Step 4: CLAUDE.md, principle 1a**

In the paragraph that starts `1a. **Darkraise.Imaging is Windows-only`, replace the sentence

```text
Its tests use xUnit v3 under Microsoft Testing Platform: `tools/test-imaging.sh`.
```

with

```text
Its suite runs with `tools/test.sh --project imaging`.
```

and, at the end of the same paragraph, replace `` its suite runs with `tools/test-imaging.sh --project editor`. `` with `` its suite runs with `tools/test.sh --project editor`. ``

- [ ] **Step 5: README.md and the control guide**

In `README.md`, under "Building the repository", the two `dotnet test` lines become:

```text
dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj                 # portable core suite (any OS)
dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj # Win32UI suite (Windows)
```

In `docs/win32ui/extending-controls.md`, in "Definition of done" item 2, replace `` `dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` `` with `` `dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` `` and leave the rest of the sentence as it is.

- [ ] **Step 6: Check nothing names the old commands**

```bash
cd /c/Repositories/Personal/darkraise-framework
git grep -nE "test-imaging|dotnet test tests/" -- .github tools CLAUDE.md README.md .claude docs ':!docs/superpowers'; echo "grep exit $?"
git grep -n "tools/test.sh" -- .claude/skills
```

Expected: no match and `grep exit 1`. The second command lists three lines, in `next-phase`, `pause` and `resume`; each names `tools/test.sh` with no flag, or with a filter text, which the new runner still accepts, so those files are not changed.

- [ ] **Step 7: Commit**

```bash
git add CLAUDE.md README.md docs/win32ui/extending-controls.md
git commit -m "docs(tools): describe the single test runner"
```

### Task 8: Acceptance

**Files:**
- Create: `.superpowers/sdd/2026-10-10-cross-platform-3-xunit-v3/acceptance.md` (`L/acceptance.md`, git-ignored; nothing is committed)

**Interfaces:**
- Consumes: C1, C3, C4; the tree of Tasks 1 to 7.
- Produces: the evidence for the spec's §6 items 1 to 10.

**Items:** 25
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

Record each step's command and its output lines in `L/acceptance.md`, under a heading that names the spec §6 item. A result that differs from the expected one: stop and report BLOCKED with the output.

- [ ] **Step 1: The solution builds**

Run as a background Bash task with a 1500000 ms timeout: `cd /c/Repositories/Personal/darkraise-framework && bash tools/build.sh --timeout 1200`
Expected: `errors: 0` and a zero exit.

- [ ] **Step 2: Item 1, the four suites**

Run as a background Bash task with a 3600000 ms timeout: `bash tools/test.sh --project all --timeout 3600`
Expected: `core … total  2155  failed 0  succeeded 2138  skipped 17`; `win32ui … total 11964  failed 0  succeeded 11963  skipped 1`; `imaging: 3476 tests in 32 shards` with every shard line `failed 0`; `editor: 2015 tests in 11 shards` with every shard line `failed 0`; four `<suite>: passed` lines; `exit 0`. Add the imaging shard lines' `skipped` numbers: they sum to 1; the editor's sum to 0.

Check the versions: `git grep -nE "XunitV3Version>|TestingPlatformVersion>" -- tests/Directory.Build.props` prints `4.0.2` and `2.5.1`, and `git grep -nE 'Include="(xunit|xunit\.v3|Microsoft\.Testing[^"]*|Microsoft\.NET\.Test\.Sdk|coverlet[^"]*|xunit\.runner[^"]*)"' -- tests` prints eight lines: `xunit.v3` and `Microsoft.Testing.Extensions.TrxReport` in each of the four suites, each with a `$(…)` version.

- [ ] **Step 3: Items 2 and 3, filter text and trait exclusion on Win32UI**

```bash
bash tools/test.sh --project win32ui --no-build NodeGraph | tail -3
bash tools/test.sh --project win32ui --no-build --exclude-trait Category=Timing | tail -3
bash tools/test.sh --project win32ui --no-build Layout --exclude-trait Category=Timing | tail -3
```

Expected totals: `1380`, `11959`, `449`, each `failed 0`, each run ending `exit 0`.

- [ ] **Step 4: Item 4, sharding and the imaging exclusion**

Run as a background Bash task with a 3600000 ms timeout: `bash tools/test.sh --project imaging --no-build --exclude-trait Category=SystemFontDependent --timeout 3600`
Expected: 32 shard lines, `imaging: 3466 tests in 32 shards`, no line starting `  ran `, `exit 0`.

Run: `bash tools/test.sh --project imaging --no-build --shard Darkraise.Imaging.Tests.Color Icc | tail -4`
Expected: one shard line, `Darkraise.Imaging.Tests.Color … total    46  failed 0  succeeded 46  skipped 0`, `imaging: 46 tests in 1 shards`, `exit 0`.

- [ ] **Step 5: Item 5, zero tests**

```bash
bash tools/test.sh --project core,win32ui --no-build XPathTests | tail -6
bash tools/test.sh --project imaging --no-build --shard Darkraise.Imaging.Tests.Nope | tail -4
```

Expected: the first ends `win32ui: the filter matched nothing in this suite`, `win32ui: passed`, `exit 0` (after `core … total   170`); the second prints `imaging Darkraise.Imaging.Tests.Nope: no tests ran`, `imaging: FAILED`, `exit 1`.

- [ ] **Step 6: Item 6, `dotnet test`**

Run: `timeout 900 dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj 2>&1 | tail -6; dotnet build-server shutdown`
Expected: `Test run summary: Passed!`, `total: 2155`, `failed: 0`.

- [ ] **Step 7: Item 7, the old commands are gone**

```bash
ls tools/test-imaging.sh
git grep -nE "test-imaging|dotnet test tests/" -- .github tools CLAUDE.md README.md .claude docs ':!docs/superpowers'; echo "grep exit $?"
```

Expected: `ls` reports no such file; no match and `grep exit 1`.

- [ ] **Step 8: Item 8, the strict imaging builds and the one suppression**

```bash
for p in Darkraise.Imaging.Tests Darkraise.Imaging.Editor.Tests; do
  timeout 1200 dotnet build tests/$p/$p.csproj -c Release --no-incremental -v q -nologo 2>&1 | grep -cE ": (error|warning) "; echo "$p exit ${PIPESTATUS[0]}"
done
dotnet build-server shutdown
git grep -nE "TreatWarningsAsErrors" -- tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj
git diff master HEAD -- tests src | grep -E "^\+" | grep -E "NoWarn|pragma warning|SuppressMessage|dotnet_diagnostic"
git grep -cE "pragma warning disable xUnit" -- tests
```

Expected: `0` and `exit 0` for each project; two `TreatWarningsAsErrors>true` lines; the `git diff` pipeline prints exactly one line, `+    <NoWarn>$(NoWarn);xUnit1051</NoWarn>` (the only suppression the branch adds); the last command prints the four files that carried an xUnit pragma before the branch, `DocumentRevisionTests.cs:1`, `TileJobsTests.cs:1`, `CancellableParallelTests.cs:1` and `WorkerPoolTests.cs:1`, and no other file.

- [ ] **Step 9: Item 9, the root version**

Run: `pwsh -NoProfile -Command "(Get-Item tests/Darkraise.Imaging.Testing/bin/Release/net10.0/Darkraise.Imaging.Testing.dll).VersionInfo.FileVersion"`
Expected: `2.0.0.0`.

- [ ] **Step 10: Item 10, nothing left running**

Run: `dotnet build-server shutdown; pwsh -NoProfile -File tools/orphans.ps1`
Expected: no `Darkraise.*Tests.exe`, `VBCSCompiler` or `MSBuild` process this plan started is listed (the `pwsh` that runs the list may appear as a `dotnet.exe` line; a process the owner started before the plan may appear too).

- [ ] **Step 11: Record item 11**

In `L/acceptance.md`, under "Item 11", write: `CI on a feat/** push (Windows jobs through tools/test.sh; portable-tests.yml core and imaging jobs on ubuntu-latest and macos-latest) is the owner's push: verify.` Then confirm `git status --short -- . ':!docs/superpowers'` prints nothing.
