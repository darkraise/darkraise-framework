# Settings, DI and utility defects Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the six audited defects D8 to D13 of the settings store, the container and three shared utilities (a settings file that can be lost, a constructor choice shared between containers, a scope-wide lock around user code, a dropped debounced action, a pause that cannot end, a copy that throws or does nothing), each with a regression test seen failing first.

**Architecture:** `SettingsStore` replaces `settings.json` through a flushed temporary file and a rename, falls back to today's in-place write only where the system refuses the rename, and never replaces content it could not load unless a copy of it is on disk. `ServiceContainer` keeps its constructor choices per container with a registration version, and `ServiceScope` locks per service key. `DebounceDispatcher<T>` becomes a pending cycle plus a running action on a `TimeProvider`; `PauseTokenSource` completes the acknowledgement at `Resume` and gets a cancellable wait that `InterruptionToken` passes its token to; `PathHelper.CopyFileSafe` validates its destination first.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`), `System.Text.Json`, `TimeProvider`, Unix file modes and symbolic links through `System.IO`, `Darkraise.Testing` (`tests/Darkraise.Core.Tests`, JIT and NativeAOT), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-07-settings-di-utility-defects-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 1 scores 8 and five tasks carry risk 3 (data loss in the settings file, concurrency in the scope, the dispatcher and the pause source)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-07 — dforge:judge-opus — executability 16 / coherence 18 / coverage 19 / assumptions 16 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise/Jobs`, `src/Darkraise.Jobs.EFCore`, `src/Darkraise/Data`, `src/Darkraise/Imaging`, `src/Darkraise.WpfEx` or `src/Darkraise.Win32UI` (spec §2). Their tests are not edited either; a failure there is reported, not fixed.
- `src/Darkraise/Configurations/JsonConfigFileProvider.cs` and `src/Darkraise/Jobs/Storage/DurableJsonFile.cs` are not changed, and no shared helper is extracted for "temporary file, flush, rename" (spec decision 6; register row 10 is deferred).
- Register rows 7, 9 and 10 are deferred and are not fixed here. The cost findings stay as they are: `CreateFromType` keeps its per-resolve `GetParameters` and `Invoke` (P36), and `InterruptionToken`'s two synchronous waits keep their `Task.Run` (P40) (spec §2).
- Public surface: the only addition is `PauseToken.WaitForResumeAsync(CancellationToken)`. Nothing public is removed or renamed and no public type is added (spec §3.7). Every other new member is `private` or `internal`.
- `SettingsStore` never deletes a kept copy or a leftover temporary file of an earlier process; `Save` never throws for a failed write; load never throws (spec §3.1).
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`). CA1416 is an error in core: every Unix-only call (`File.GetUnixFileMode`, `File.SetUnixFileMode`, `FileStreamOptions.UnixCreateMode`) sits behind `if (!OperatingSystem.IsWindows())`. The new public member and every changed public member has XML documentation that says what it now does (spec §3.8).
- Tests live in `tests/Darkraise.Core.Tests` on `Darkraise.Testing` (the usings the neighbouring files have, never `using Xunit;`), so each runs under the JIT and in the NativeAOT host. Nothing is added to `tests/Darkraise.Tests`.
- No test added here carries `Category=Timing`, and none sleeps to get a result: a test waits on a signal (a `TaskCompletionSource`, a `ManualResetEventSlim`, a task) with a bound of 10 seconds (`WaitAsync(TimeSpan.FromSeconds(10))`, `Wait(TimeSpan.FromSeconds(10))`), so a test that would hang on the old code fails through the bound (spec §4).
- Time in the `DebounceDispatcher` tests is driven by `tests/Darkraise.Core.Tests/ManualClock.cs`, the suite's one manual clock (`ManualClockGuardTests` fails on a second one). A test advances the clock only when the timer it means to fire is armed: `await clock.AdvanceWhenArmedAsync(duration)` waits for an armed timer first; a plain `clock.Advance` is used only where Contracts C5 says a timer is already armed or none is needed. `ManualClock.Advance` with no due timer only moves the time.
- A test that installs a `SynchronizationContext` restores the previous one in `finally` and is a synchronous test method (no `await` under the installed context).
- Each regression test of D8 to D13 is run and seen to fail on the code before its fix: A2 and A7 (D8), A10 (D9), A12 (D10), A16 (D11), A23 and A25 (D12), A28 and A29 (D13). A test that cannot fail before the fix is reported, not kept silently. Tests this plan calls a guard pass before and after.
- The dev host runs as root, so permission bits refuse nothing there: the A34 test is skipped locally (`Environment.IsPrivilegedProcess`) and runs on the Linux and macOS runners; a copy is made to fail with a directory at the copy's name (spec §4).
- No test changes the process's current directory.
- Builds and test runs on this host run under the memory cap with an explicit timeout: a filtered run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (it builds, runs the xUnit host and `darkraise-core-tests`, and shuts the build server down; alternatives are joined with `|`, each starting `FullyQualifiedName~`). After any other `dotnet` build or publish run `dotnet build-server shutdown`. `/tmp` is a small shared tmpfs: point `TMPDIR` at a directory under `/var/tmp` for a NativeAOT publish and for the flush measurement. After a killed `ilc`, delete `obj/**/native/<name>.o` before the next publish. Kill only processes you started.
- The Integration check exits non-zero today for failures foreign to this programme (rows 11 and 12 of `docs/dforge/registers/2026-12-06-jobs-reliability.md`: Git A12 and A7 with the tooling acceptance tests that rerun their host, imaging and DontStarve acceptance tests, Win32UI TIFF tests). They are expected, reported in the ledger line and not fixed; a failure in a class this plan added or changed is this plan's.
- This session is worktree-isolated: the guard refuses `bash -c '... git ...'` and any line that chains a git command with another command. Run every git command as its own plain call from `/root/repositories/darkraise-framework-improvement`, and run long scripted edits from a script file in the scratchpad, not a heredoc.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`.
- Pushes: none before Task 8. Task 8 pushes the branch the run works on, which must match `feat/**`, with `ALLOW_PUSH=1 git push -u origin HEAD`, once, and dispatches `ci.yml` once with `windows=true macos=true` (spec §5 and decision 6: CI runs once, at the epic's end; the owner approved the spec with that push on 2026-12-07). A fix for a red run in this plan's files is pushed the same way. Never `master`, never a tag, no merge (`Finish: keep`), no other worktree (`Worktree: in-place`).
- Windows: a file cannot be moved over, or away from under, a handle another stream still holds open without delete sharing. Every stream the store opens is disposed before a `File.Move`, and tests dispose theirs before the store runs unless the test is about a held handle.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. `<path>` is the store's `ResolvedPath`, `<target>` the file a save replaces (C2), `<copy>` a kept copy's full path (C3).

- **C1 Seams of `SettingsStore`** (`src/Darkraise/Settings/SettingsStore.cs`; internal properties with `{ get; set; }`, each null by default, each with a `/// <summary>Test seam: …</summary>` line as the existing seams have).
  - `internal Action<int>? SaveRefusedForTest` (exists): called with the attempt number (1, then 2) after a refused move of the settings file, before the wait that follows it.
  - `internal Action<string, string>? MoveForTest`: `(temporaryPath, targetPath)`; when set it is called in place of `File.Move(temporaryPath, targetPath, overwrite: true)` for the settings file. It is not used for a kept copy.
  - `internal Func<string, FileStream>? CreateTemporaryForTest`: `(temporaryPath)`; when set it is called in place of the creation of the settings file's temporary file. It is not used for a kept copy.
  - `internal Action<FileStream, byte[]>? WriteTemporaryForTest`: `(stream, bytes)`; when set it is called in place of the write and the flush of the settings file's temporary file.
  - `internal Func<string, byte[]>? ReadForTest` (Task 2): `(path)`; when set it is called in place of `File.ReadAllBytes(path)` for every read of the file at `<path>`: each attempt of the first read, the read for a section's copy, and the read a save makes for a copy it owes. It is not used for the old file beside the executable.
- **C2 Write routine** (Task 1; private to `SettingsStore`). `<target>` is `<path>`, or the final target of the link when `<path>` is a symbolic link. The bytes are `Encoding.UTF8.GetPreamble()` followed by the UTF-8 bytes of the indented JSON. The temporary file is `<target>.<32 lowercase hexadecimal digits>.tmp` (`Guid.NewGuid().ToString("N")`) in `<target>`'s folder. Move attempts: 3; waits: 25 ms after the first refusal, 50 ms after the second (`Thread.Sleep(25 * attempt)`, as today). The fallback is one `File.WriteAllBytes(<target>, bytes)`.
- **C3 Kept copy** (Task 2). `<copy>` is `<path>.corrupted-<h>`, `<h>` being the first 16 lowercase hexadecimal digits of the SHA-256 of the bytes kept (`Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]`), in the folder of `<path>` (not of a link's target). It is written through `<copy>.<32 lowercase hexadecimal digits>.tmp` and is skipped when `File.Exists(<copy>)`.
- **C4 Messages of `SettingsStore`.** Warnings go through `_logger?.Warning`; each text is exact, with the exception passed as the second argument where one exists.
  - W1, once per store, at its first fallback: `Settings file '<target>' could not be replaced through a temporary file and was written in place: <message of the exception that refused it>`
  - W2, an unreadable file whose copy is on disk: `Settings file '<path>' is unreadable and was kept as '<copy>'; settings run on defaults.`
  - W3, an unreadable file whose copy could not be written: `Settings file '<path>' is unreadable and its copy '<copy>' could not be kept; settings run on defaults and saves are refused until the copy is written.`
  - W4, an unreadable section whose file is kept: `Settings section '<key>' of '<path>' is unreadable; the file was kept as '<copy>' and the section runs on defaults.`
  - W5, an unreadable section whose file could not be read or kept: `Settings section '<key>' of '<path>' is unreadable and the file could not be kept as a copy; the section runs on defaults and saves are refused until the copy is written.`
  - W6, a first read that failed (today's text, unchanged): `Settings file unreadable (<path>); using defaults.`
  - The warning of a failed save is today's, unchanged: `Settings save failed (<path>); changes not persisted.`
  - E1, the `IOException` of a save refused because the first read failed: `Settings file '<path>' was not read when the store loaded, so it is not replaced.`
  - E2, the `IOException` of a save refused because a copy is owed and could not be written: `A copy of the unreadable settings file '<path>' could not be written, so the file is not replaced.` Its `InnerException` is the exception of the failed read or copy.
- **C5 `DebounceDispatcher` on a clock** (Task 5). `internal DebounceDispatcher(int interval, TimeProvider timeProvider)` on `DebounceDispatcher<T>` and on `DebounceDispatcher`; the public constructors pass `TimeProvider.System`. Every wait is a `Task.Delay(TimeSpan, TimeProvider, CancellationToken)`, so on `ManualClock`: a pending cycle whose interval has not passed since its latest call has exactly one armed timer, also while an action of the dispatcher is running; a pending cycle whose interval has passed while an action is running has none and waits for that action's end; a dispatcher with no pending cycle has none; and when a pending cycle is ended by a token, its timer is gone before `CancellationTokenSource.Cancel()` returns.
- **C6 Cancellable pause wait** (Task 6). `public Task WaitForResumeAsync(CancellationToken cancellationToken)` on `PauseToken`; `internal Task WaitForResumeAsync(CancellationToken cancellationToken)` on `PauseTokenSource`. A cancelled wait's task is cancelled with `TrySetCanceled(cancellationToken)`, so the `OperationCanceledException` an awaiter sees carries that token.
- **C7 `InlinePostContext`** (Task 6; `tests/Darkraise.Core.Tests/InlinePostContext.cs`, `internal sealed class InlinePostContext : SynchronizationContext`, namespace `Darkraise.Tests`): `Post` increments `public int Posts { get; }` and then runs the callback inline on the calling thread; `Send` throws `NotSupportedException`; `CreateCopy` returns `this`. `public static IDisposable Install(out InlinePostContext context)` sets it as the current context and restores the previous one on dispose.
- **C8 Durability test class** (Task 1 creates, Task 2 extends; `tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs`, `public sealed class SettingsStoreDurabilityTests : IDisposable`, namespace `Darkraise.Tests.Settings`). Each test works in its own directory `_dir` under `Path.GetTempPath()`, deleted in `Dispose`. Members Task 2 uses: `private string SettingsPath` (`<_dir>/settings.json`); `private SettingsStore NewStore(ISimpleLogger? logger = null, string? path = null)` (options `FilePath = path ?? SettingsPath`, `TypeInfoResolver = SettingsStoreTestsJsonContext.Default`); a private nested `RecordingLogger : ISimpleLogger` with `List<string> Warnings` (warning level only); `private string[] TemporaryFiles()` (every file under `_dir`, recursively, whose name ends in `.tmp`); `private static List<SettingsSaveFailedEventArgs> SaveFailures(SettingsStore store)` (subscribes and returns the list the handler fills). Section types are the existing `SettingsStoreTests.Prefs`, `SettingsStoreTests.Other` and `SettingsStoreTests.WithEnum`.
- **C9 Register.** `docs/dforge/registers/2026-12-07-settings-di-utility-defects.md`; the register script is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.5.3/scripts/register`.

## Assumptions (evidence)

- Riskiest assumption (spec): replacing `settings.json` by a rename is the normal path. `File.Move(temp, file, overwrite: true)` is already how `JsonConfigFileProvider` (`src/Darkraise/Configurations/JsonConfigFileProvider.cs`, `WriteConfig`) and the job store (`src/Darkraise/Jobs/Storage/DurableJsonFile.cs`) replace files. On Linux it is unverified for a file another handle holds — Task 1 verifies it (A1 to A3, A5, A6); the kept-copy statements the spec lists beside it (A7 to A9) are Task 2's; the Windows half is A4, the existing test `Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased`, read in the dispatch of Task 8.
- `File.ResolveLinkTarget(path, returnFinalTarget: true)` returns the final target of a link, and `new FileInfo(path).LinkTarget` is null for a file that is not a link or does not exist (https://learn.microsoft.com/dotnet/api/system.io.file.resolvelinktarget): unverified on this host — Task 1 verifies it (`Save_writes_through_a_symbolic_link`).
- `FileStreamOptions.UnixCreateMode` is masked by the process's umask, so the mode is set again on the open handle with `File.SetUnixFileMode(SafeFileHandle, UnixFileMode)` (https://learn.microsoft.com/dotnet/api/system.io.filestreamoptions.unixcreatemode): unverified on this host — Task 1 verifies it (`Save_keeps_the_permission_bits_of_the_file`).
- Moving a file over a directory, and `File.WriteAllBytes` on a directory, throw `IOException` or `UnauthorizedAccessException` on every platform, for root too: an inference from POSIX `rename` (EISDIR) and Windows' `MoveFileEx`, unverified — Task 1 verifies it (`Save_fails_once_when_the_in_place_write_fails_too`) and Task 2 relies on it for A9 (spec §4 names the mechanism).
- On Unix .NET takes an advisory lock per open file: `FileShare.None` an exclusive one, any other share a shared one, so a probe opened with `FileShare.ReadWrite | FileShare.Delete` does not collide with a reader (an inference from the runtime's `FileStream` behaviour): unverified — Task 1 verifies it (`Save_leaves_a_previously_opened_handle_reading_the_old_content` holds a read handle across the save).
- §4's sentence "Two more internal seams replace the creation and the writing of the temporary file (A3) and the read of the file" is read as three seams after the move: creation, write, read (C1). A failed creation and a failed write have different outcomes in A3 (in-place write against a failed save), so one seam cannot serve both; the review ruling "§4 and A3 — a seam on the creation" added the creation seam.
- The new settings tests go into one new file beside `SettingsStoreTests.cs` (C8), not into that file: §4 places the tests "with the existing ones in `tests/Darkraise.Core.Tests`", and a second file in the same folder keeps the existing 464-line class as it is, which A4 needs ("the existing test, unchanged").
- `darkraise-core-tests` has access to the `Darkraise` assembly's internals (`src/Darkraise/Darkraise.csproj`, `InternalsVisibleTo Include="darkraise-core-tests"`, read 2026-12-07), which the seams of C1 and the constructors of C5 need.
- `Task.Delay(TimeSpan, TimeProvider, CancellationToken)` arms its timer through `TimeProvider.CreateTimer`, which `ManualClock` overrides, and a cancelled delay's timer is gone when `Cancel()` returns: `tests/Darkraise.Core.Tests/Jobs/Server/JobExecutorRenewalTests.cs::Renewal_outlives_the_shutdown_token_and_stops_at_the_abandon_token` asserts `clock.Armed` after a cancel and passes on this branch (Jobs epic, 2026-12-06).
- An `await` on a task completed by `TaskCompletionSource.TrySetCanceled` from inside a token callback continues inline on the cancelling thread when the awaiter has no synchronization context and the source was created without `RunContinuationsAsynchronously` (the runtime's default continuation behaviour): this is the fault A33's test is built to catch; unverified — Task 6 verifies it (Step 2 sees the test's pre-fix behaviour only as a bounded-wait failure, and Step 4's check 2 breaks the rule once to see the test fail).
- The `Darkraise.Testing` runner installs no `SynchronizationContext`, which the A33 test and Task 6 Step 4's deliberate break (an inline continuation) rely on: `rg -l SynchronizationContext src/Darkraise.Testing src/Darkraise.Testing.Platform src/Darkraise.Testing.Generators` finds no file (2026-12-07).
- Plan review round 1 (2026-12-07): the plan panel returned no list (the agy reviewer failed on quota, the Codex reviewer is off by setting), so `dforge:judge-opus` reviewed alone; its one Important finding (Task 8 named no way to read that a test ran on CI) and its five Minor ones are fixed in place.
- A17 and the pre-cancelled row of A24 say something does not happen. A24's rows are made exact with `InlinePostContext` (a reply is a `Post` the context counts). A17 uses the recorded sequence plus one thread-pool round trip before the first action is released; it cannot fail on every run of wrong code, which the spec review accepted for A13 beside A12, and A16 and A18 fail deterministically for the same fault class.
- `Darkraise.Win32UI` builds on this Linux host with `-p:EnableWindowsTargeting=true`: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -p:EnableWindowsTargeting=true -m:2` ended with 0 warnings and 0 errors on 2026-12-07 (36 s), so Task 8 can prove the Win32UI callers still compile.
- `<state>/suites.tsv` (`.dforge/suites.tsv`, read 2026-12-07) holds no passing row for the full suite: every run of the Integration check exited 1 (the foreign failures) and took 363 to 761 seconds, so the Task check line is rule 4.
- `Path.GetTempPath()` honours `TMPDIR` on Linux (https://learn.microsoft.com/dotnet/api/system.io.path.gettemppath), and `/var/tmp` is on the root disk while `/tmp` is a tmpfs (`df -h /var/tmp /tmp`, 2026-12-07), which the flush measurement of Task 1 relies on.
- No test in the repository pins the behaviour this plan removes: `rg -n "corrupted|\.tmp" tests/Darkraise.Core.Tests/Settings` finds nothing, and the two existing `DebounceDispatcher` tests use only the public constructor and stay unchanged (read 2026-12-07).
- `MigrationBaselineTests` constrains only `tests/Darkraise.Tests` (its `MovedFolders` and `PortabilityFiles`, read 2026-12-07); a new file or folder (`Helpers`) in `tests/Darkraise.Core.Tests` needs no change there, as the Jobs epic's new files needed none.

## Task index

1. Settings file is replaced, not rewritten
2. Settings the store could not load are not overwritten
3. Constructor choice per container
4. One lock per scoped service
5. DebounceDispatcher runs every last call
6. Resume completes the pause and waits observe cancellation
7. CopyFileSafe checks its destination
8. Documentation, checks and CI

---

### Task 1: Settings file is replaced, not rewritten

**Files:**
- Modify: `src/Darkraise/Settings/SettingsStore.cs`
- Test: `tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: C1 (all but `ReadForTest`), C2, W1 of C4, C8.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Before any edit, record the warnings base that Task 8 Step 3 compares against: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core > .dforge/sdd/2026-12-07-settings-di-utility-defects/warnings-base.txt`, then `dotnet build-server shutdown` (exit 1 only says warnings exist; on exit 2, a build error or a timeout, stop and report).

Create the class of C8 with its helpers. Every test names `SettingsStoreDurabilityTests.cs`. "Before" means a file saved by a first store with `Prefs.Name = "before"`; "after" means the same or a new store saving `Prefs.Name = "after"`. Platform skips use `Assert.SkipWhen` or `Assert.SkipUnless` as the first statement.

Tests that need no seam (written first, for Step 2's first run):

- `SettingsStoreDurabilityTests.cs::Save_writes_every_section_with_the_byte_order_mark_and_leaves_no_temporary_file` (integration, A1): given a store with `Prefs.Name = "alice"` and `Other.Flag = true`, after `Save` asserts the file's first three bytes are `EF BB BF`, its JSON has `prefs.name == "alice"` and `other.flag == true`, `TemporaryFiles()` is empty and `_dir` holds exactly one file. A guard: it passes today.
- `SettingsStoreDurabilityTests.cs::Save_leaves_a_previously_opened_handle_reading_the_old_content` (integration, A2; skipped on Windows): given "before", its bytes read into `before`, and a `FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)` opened before the second save, asserts that after saving "after" the whole content read through the held stream from position 0 equals `before` byte for byte, and that `File.ReadAllText(SettingsPath)` contains `"after"`; fails today because `File.WriteAllText` rewrites the file the handle has open, so the handle reads the new content.
- `SettingsStoreDurabilityTests.cs::Save_fails_once_when_the_in_place_write_fails_too` (integration, A3): given a directory at `SettingsPath` that holds one file, a store over that path and `SaveFailures(store)`, asserts `Save` does not throw, exactly one failure was raised whose exception is an `IOException` or an `UnauthorizedAccessException`, the directory and its file still exist, and `TemporaryFiles()` is empty. A guard for the outcome: it passes today (today's write fails the same way) and pins that the fallback's failure is reported once and leaves no temporary file.
- `SettingsStoreDurabilityTests.cs::Save_writes_through_a_symbolic_link` (integration, A5; skipped on Windows): given a valid "before" file at `<_dir>/real/settings.json` and `File.CreateSymbolicLink(SettingsPath, <that file>)`, a store over `SettingsPath` reads `Name == "before"`; after saving "after" asserts `new FileInfo(SettingsPath).LinkTarget` is not null, the real file's text contains `"after"`, and `TemporaryFiles()` is empty. A guard: it passes today and fails under a rename that does not resolve the link.
- `SettingsStoreDurabilityTests.cs::Save_keeps_the_permission_bits_of_the_file` (integration, A6; skipped on Windows): given "before" with `File.SetUnixFileMode(SettingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite)`, asserts `File.GetUnixFileMode(SettingsPath)` equals exactly those two bits after saving "after". A guard: it passes today and fails under a rename that creates the new file with default bits.
- `SettingsStoreDurabilityTests.cs::Save_is_refused_for_a_file_without_write_permission` (integration, A34; skipped on Windows and when `Environment.IsPrivilegedProcess`): given "before" set to `UnixFileMode.UserRead` only, its bytes in `before`, and `SaveFailures(store)` on a second store that loaded it, asserts that after `Save` the file's bytes equal `before`, its mode is still `UserRead` only, `TemporaryFiles()` is empty, and exactly one failure was raised whose exception is an `UnauthorizedAccessException`. A guard: it passes today on an unprivileged host and fails under a rename with no write probe. It is skipped on the dev host.

Tests that use the seams of C1 (added for Step 2's second run; all fail today because `MoveForTest`, `CreateTemporaryForTest` and `WriteTemporaryForTest` do not exist):

- `SettingsStoreDurabilityTests.cs::Save_lands_when_the_move_is_refused_once` (integration, A3): rows (`IOException`; `UnauthorizedAccessException`). Given "before", a `MoveForTest` that throws the row's exception on its first call and calls `File.Move(temporary, target, overwrite: true)` afterwards, a `SaveRefusedForTest` that records its argument, a `RecordingLogger` and `SaveFailures`, asserts after saving "after": the recorded refusals are exactly `[1]`, a new store reads `Name == "after"`, no failure was raised, `TemporaryFiles()` is empty and the logger has no warning.
- `SettingsStoreDurabilityTests.cs::Save_writes_in_place_when_the_move_stays_refused` (integration, A3): given "before" and a `MoveForTest` that counts its calls and always throws `IOException("held")`, asserts after saving "after": the move was called 3 times, the recorded refusals are `[1, 2]`, a new store reads `"after"`, no failure was raised, `TemporaryFiles()` is empty, and the logger's warnings are exactly one, equal to W1 with `<target>` = `SettingsPath` and the message `held`. Then saves `Name = "again"`: a new store reads `"again"` and the logger still has exactly one warning.
- `SettingsStoreDurabilityTests.cs::Save_writes_in_place_when_the_temporary_file_cannot_be_created` (integration, A3): rows (`IOException`; `UnauthorizedAccessException`). Given "before", a `CreateTemporaryForTest` that throws the row's exception and a `MoveForTest` that counts its calls, asserts after saving "after": the move was never called, a new store reads `"after"`, no failure was raised, `TemporaryFiles()` is empty and the logger has exactly one warning, which starts with `Settings file '<SettingsPath>' could not be replaced through a temporary file and was written in place: `.
- `SettingsStoreDurabilityTests.cs::Save_fails_and_keeps_the_file_when_the_temporary_file_cannot_be_written` (integration, A3): given "before" with its bytes in `before`, a `WriteTemporaryForTest` that throws `IOException("disk full")` and a `MoveForTest` that counts its calls, asserts after saving "after": `Save` did not throw, exactly one failure was raised and its exception's message is `disk full`, the file's bytes equal `before`, `TemporaryFiles()` is empty, the move was never called, and no warning of the logger contains `written in place`.

- [ ] **Step 2: Run test to verify it fails**

First run, with only the six tests that need no seam in the file:
Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SettingsStoreDurabilityTests"`
Expected: `Save_leaves_a_previously_opened_handle_reading_the_old_content` FAILS (the held handle reads the new content); the other four that run pass; the A34 test is skipped.

Second run, after adding the four seam tests: the same command.
Expected: the build fails with CS1061 or CS0117 naming `MoveForTest`.

- [ ] **Step 3: Implement**

1. Add the seams of C1 (all but `ReadForTest`) beside `SaveRefusedForTest`, and update that seam's summary to "after a refused move".
2. Replace `WriteWithRetry(string path, string text)` with one private routine that takes the bytes of C2 and runs spec §3.1's six steps in order; `SaveCore` builds the bytes and calls it where it calls `WriteWithRetry` today. Nothing else in `SaveCore` changes: the lock, the snapshot, the `Directory.CreateDirectory` of `<path>`'s folder, the `catch` list, the warning and `RaiseSaveFailed` stay.
3. Step 1 of the routine: `<target>` is `<path>`; when `new FileInfo(<path>).LinkTarget` is not null it is `File.ResolveLinkTarget(<path>, returnFinalTarget: true)!.FullName`.
4. Step 3 of the routine, off Windows and only when `File.Exists(<target>)`: open it with `FileMode.Open`, `FileAccess.Write`, `FileShare.ReadWrite | FileShare.Delete` and dispose the stream at once. An exception here propagates out of the routine (the save fails as today); nothing below runs.
5. Create the temporary file of C2 with `FileMode.CreateNew`, `FileAccess.Write`, `FileShare.None` (through `CreateTemporaryForTest` when set). Off Windows, when the target exists, pass `UnixCreateMode = File.GetUnixFileMode(<target>)` and then set exactly that mode on the open handle with `File.SetUnixFileMode(stream.SafeFileHandle, mode)` before the first byte is written. An `IOException` or `UnauthorizedAccessException` from the creation goes to the fallback (step 8 below).
6. Write the bytes and call `Flush(flushToDisk: true)` (through `WriteTemporaryForTest` when set), then dispose the stream. Any exception from the write, the flush or the dispose deletes the temporary file, best effort, and propagates: the save fails and there is no fallback.
7. Move: call `MoveForTest` when set, else `File.Move(temporary, <target>, overwrite: true)`. On `IOException` or `UnauthorizedAccessException`, when the attempt is 1 or 2: call `SaveRefusedForTest?.Invoke(attempt)`, `Thread.Sleep(25 * attempt)`, try again. After the third refusal delete the temporary file, best effort, and go to the fallback with that exception.
8. Fallback: the first time this store instance falls back, log W1 with the refusing exception; every time, call `File.WriteAllBytes(<target>, bytes)`. Its exception propagates to `SaveCore`'s `catch`, as a failed write does today.
9. The temporary file is deleted, best effort (`IOException` and `UnauthorizedAccessException` swallowed), whenever the move did not consume it. No other file is deleted.
10. The comment above `WriteWithRetry` is replaced by one that says why the waits stay short (the Win32UI marshal runs saves on the UI thread) and why the move is retried on both exception types (which one Windows raises for a held file is not known on the build host).
11. XML documentation: the class summary of `SettingsStore` gains one sentence saying that a save replaces the file through a temporary file and a rename, writes in place only where the system refuses that, and can leave a `settings.json.<hex>.tmp` when the process is killed during a save. `Save`'s summary keeps its sentence.
12. What must not change: `SaveFailed_ThrowingHandler_IsLogged_NextHandlerStillRuns` pins exactly two warnings for a save whose folder cannot be created, so that path logs nothing new; the existing test `Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased` is not edited.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Settings"`
Expected: every test of the namespace passes; on this host the A34 test and the existing Windows test are skipped. No warning from the build.

- [ ] **Step 5: Measure the cost of the flush on a real disk (nothing of the measurement is committed)**

1. Add, uncommitted, a test `Measure_one_save` to the new class: it makes one warm-up save and then 51 saves of a store with one `Prefs` section, times each with `Stopwatch`, and writes the median in microseconds to the file named by the environment variable `DARKRAISE_SETTINGS_MEASURE`.
2. `mkdir -p /var/tmp/settings-flush`, build (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`) and run `TMPDIR=/var/tmp/settings-flush DARKRAISE_SETTINGS_MEASURE=/var/tmp/settings-flush/with.txt dotnet tests/Darkraise.Core.Tests/bin/Debug/net10.0/darkraise-core-tests.dll --filter Measure_one_save`: figure `<b>`, with the flush.
3. Change the routine's `Flush(flushToDisk: true)` to `Flush()`, without committing, build again and run the same command with `DARKRAISE_SETTINGS_MEASURE=/var/tmp/settings-flush/without.txt`: figure `<a>`, without the flush.
4. Restore the flush and remove `Measure_one_save` (`git diff src/Darkraise/Settings/SettingsStore.cs` shows `Flush(flushToDisk: true)` and `git status --short` shows no measurement left). Record both: `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.5.3/scripts/register set docs/dforge/registers/2026-12-07-settings-di-utility-defects.md 1 planned --note "One save, median of 51 on /var/tmp: <a> µs without the flush, <b> µs with it"`. Remove `/var/tmp/settings-flush` and run `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs
git add src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs
git add -f docs/dforge/registers/2026-12-07-settings-di-utility-defects.md
git commit -m "fix(settings): replace settings.json atomically"
```

### Task 2: Settings the store could not load are not overwritten

**Files:**
- Modify: `src/Darkraise/Settings/SettingsStore.cs`
- Test: `tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs` (modify)

**Interfaces:**
- Consumes: C2 (the write routine a save still ends in), C8, the seams of C1.
- Produces: `ReadForTest` of C1, C3, W2 to W6 and E1, E2 of C4.

**Items:** 1, 8

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

All in `SettingsStoreDurabilityTests.cs`, with the helpers of C8. `<h>` is computed in the test from the bytes as C3 says. "Copies" means `Directory.GetFiles(_dir, "*.corrupted-*", SearchOption.AllDirectories)`.

Tests that need no new seam (written first, for Step 2's first run):

- `SettingsStoreDurabilityTests.cs::An_unreadable_file_is_kept_as_a_copy_and_loads_defaults` (integration, A7): rows (the bytes of `{ this is not json `; zero bytes; `[1, 2]`; `"text"`; `null`). Given the row's bytes at `SettingsPath` and a `RecordingLogger`, asserts `Section<Prefs>().Settings.Name == ""` without a throw, `SettingsPath + ".corrupted-" + <h>` holds exactly the row's bytes, and the logger's warnings are exactly one, equal to W2. Then sets `Name = "new"` and saves: no failure was raised, a new store reads `"new"`, and the copy's bytes are unchanged. Fails today because no copy is written (the copy file does not exist).
- `SettingsStoreDurabilityTests.cs::Loading_the_same_unreadable_file_twice_leaves_one_copy` (integration, A8): given `{ not json` and two stores that each call `Section<Prefs>()`, asserts exactly one copy exists; fails today because none does.
- `SettingsStoreDurabilityTests.cs::A_readable_or_missing_file_leaves_no_copy` (integration, A8): rows (a valid file; no file). After a load and a save asserts there are no copies. A guard: it passes today.
- `SettingsStoreDurabilityTests.cs::An_unreadable_old_file_beside_the_executable_is_left_alone` (integration, A8): given `{ not json` at `<_dir>/app/settings.json` and a store with `UserFolderName = "DrSettingsProbe"`, `BaseDirectoryForTest = <_dir>/app` and `UserDataRootForTest = <_dir>/user`, asserts the load gives defaults, and after a save there are no copies anywhere under `_dir`, the old file's bytes are unchanged, and `<_dir>/user/DrSettingsProbe/settings.json` exists. A guard: it passes today.
- `SettingsStoreDurabilityTests.cs::A_copy_that_cannot_be_written_refuses_saves_until_it_can` (integration, A9): given `{ not json` (bytes `bad`), a directory holding one file at the copy's name, a `RecordingLogger` and `SaveFailures`, asserts: the load gives defaults without a throw, the logger's warnings are exactly one, equal to W3, and `TemporaryFiles()` is empty; after a first `Save` (with `Name = "new"`) the file's bytes equal `bad`, exactly one failure was raised, its exception is an `IOException` whose message equals E2, and `TemporaryFiles()` is empty; after deleting the directory and a second `Save` the copy holds exactly `bad`, a new store reads `"new"`, and the failures are still exactly one. Fails today because the first save replaces the file.
- `SettingsStoreDurabilityTests.cs::The_copy_of_an_owner_only_file_is_owner_only` (integration, A6; skipped on Windows): given `{ not json` set to `UserRead | UserWrite`, asserts the copy's `File.GetUnixFileMode` equals exactly those two bits after a load; fails today because no copy exists.
- `SettingsStoreDurabilityTests.cs::A_file_with_an_unreadable_section_is_kept_as_a_copy` (integration, A31): rows (`{"withEnum":{"mood":"Nope"},"prefs":{"name":"ok","count":5}}` with the section `WithEnum`; `{"prefs":{"name":"ok","count":"five"},"other":{"flag":true}}` with the section `Prefs`). Given the row's bytes `file` and a `RecordingLogger`, asserts: after materialising only the readable section there are no copies; after materialising the unreadable one it has default values, the readable section has the file's values, `SettingsPath + ".corrupted-" + <h>` holds exactly `file`, and the logger's warnings include W4 for that key. After a `Save` no failure was raised, a new store reads the readable section's values, and the copy is unchanged. Fails today because no copy is written.
- `SettingsStoreDurabilityTests.cs::A_file_in_UTF16_with_a_byte_order_mark_still_loads` (integration, review ruling on §3.1): given `{"prefs":{"name":"wide","count":2}}` written with `Encoding.Unicode` (its byte order mark included), asserts `Name == "wide"` and no copies. A guard: it passes today.

Tests that use `ReadForTest` (added for Step 2's second run; all fail today because the seam does not exist):

- `SettingsStoreDurabilityTests.cs::An_unreadable_section_whose_file_cannot_be_read_refuses_saves_until_it_can` (integration, A31): given the first row's file of the previous test (bytes `file`) and a `ReadForTest` that calls `File.ReadAllBytes` on its first call and, while a flag is set, throws `IOException("locked")` on every later one, asserts: `Section<WithEnum>()` has defaults and there are no copies, with W5 among the warnings; a `Save` leaves the file's bytes equal to `file` and raises exactly one failure, an `IOException` whose message equals E2; with the flag cleared a second `Save` raises nothing more, the copy holds exactly `file`, and a new store reads the saved values.
- `SettingsStoreDurabilityTests.cs::A_file_that_cannot_be_read_is_never_replaced` (integration, A32): rows (`IOException("locked")`; `UnauthorizedAccessException("denied")`). Given a valid "before" file (bytes `before`) and a `ReadForTest` that counts its calls and always throws the row's exception, asserts: `Section<Prefs>().Settings.Name == ""`, the read was called exactly 3 times, and the logger's warnings are exactly one, equal to W6; each of two `Save` calls raises one failure, an `IOException` whose message equals E1; the file's bytes equal `before`; there are no copies and `TemporaryFiles()` is empty.
- `SettingsStoreDurabilityTests.cs::A_read_that_fails_once_loads_the_file` (integration, A32): given "before" and a `ReadForTest` that throws `IOException` on its first call and reads afterwards, asserts `Name == "before"`, the logger has no warning, and saving "after" raises no failure and lands.

- [ ] **Step 2: Run test to verify it fails**

First run, with only the eight tests that need no new seam added:
Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SettingsStoreDurabilityTests"`
Expected: `An_unreadable_file_is_kept_as_a_copy_and_loads_defaults` FAILS on every row (the copy does not exist), as do the one-copy, cannot-be-written, owner-only and unreadable-section tests; the three guards and Task 1's tests pass.

Second run, after adding the three `ReadForTest` tests: the same command.
Expected: the build fails with CS1061 or CS0117 naming `ReadForTest`.

- [ ] **Step 3: Implement**

1. Add `ReadForTest` (C1) and one private read helper that every read of the file at `<path>` goes through.
2. State, guarded by `_sync`: whether the first read of `<path>` failed (set once, never cleared); the bytes of an unreadable file whose copy is still owed; and whether a copy of the file as it is on disk is owed with no bytes remembered.
3. `EnsureLoaded`, when the source is `<path>`: read the bytes, with up to 3 attempts for `IOException` and `UnauthorizedAccessException` (a `Thread.Sleep(25 * attempt)` after the first and the second, as the move waits). A `FileNotFoundException` or `DirectoryNotFoundException` is a missing file: an empty document, no warning, no refusal. When the third attempt fails: log W6 with the exception, load an empty document and set the first-read-failed state.
4. Decode the bytes as `File.ReadAllText(path, Encoding.UTF8)` does: a `StreamReader` over the bytes with `Encoding.UTF8` and byte order mark detection on. The file is unreadable when `JsonNode.Parse` throws `JsonException` or returns anything but a `JsonObject` (a zero-length text throws). Then load an empty document and keep the bytes as a copy (step 6); log W2 when the copy is on disk afterwards and W3, with the exception, when it could not be written, remembering the bytes as owed.
5. When the source is the old file beside the executable, nothing changes from today: it is read with `File.ReadAllText`, an unreadable one logs today's warning and loads defaults, no copy is made and no state is set.
6. Keeping a copy of bytes (C3): when `File.Exists(<copy>)`, the copy is on disk. Otherwise create `<copy>.<32 hex>.tmp` with `FileMode.CreateNew` (off Windows with the permission bits of the file at `<path>`, set as Task 1 sets them, when that file exists), write the bytes, flush to disk, dispose, and `File.Move` it to `<copy>` with `overwrite: true`. An `IOException` or `UnauthorizedAccessException` deletes the temporary file, best effort, and is reported to the caller as "could not be written"; it never propagates out of a load.
7. `Materialize`, in its `catch (JsonException)`: when the file at `<path>` no longer exists, nothing more than today. Otherwise read it once (no retry) and keep its bytes as a copy; log W4 when the copy is on disk; when the read or the copy fails, log W5 with the exception and set the owed-with-no-bytes state. The warning `Settings section '<key>' unreadable; using defaults.` is replaced by W4 or W5 in these two cases and stays for a file that no longer exists and for a section that came from the old file beside the executable.
8. `SaveCore`, after `EnsureLoaded` and before anything is written: when the first read failed, throw `IOException` with E1. When bytes are owed, keep them as a copy; when a copy is owed with no bytes, read the file (missing: nothing is owed any more) and keep its bytes as a copy. When either cannot be done, throw `IOException` with E2 and the cause as its inner exception; when it succeeds, clear the owed state and go on to the write. Both exceptions are caught by the existing `catch`, so they are logged with today's save-failed warning and raised through `SaveFailed`.
9. XML documentation: the class summary gains the rule in one or two sentences (an unreadable file, and a file with an unreadable section, is kept as `settings.json.corrupted-<hash>`; a save is refused through `SaveFailed` while that copy cannot be written and for the whole run of a store whose first read failed); `SaveFailed`'s summary names the two refusals.
10. What must not change: `CorruptFile_FallsBackToDefaults_NoThrow` and `CorruptSection_DefaultsThatSection_SiblingsLoad` pass unedited, and the tests of `SettingsStoreUserFolderTests` that count log entries pass unedited.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Settings"`
Expected: every test of the namespace passes (the A34 test and the Windows test skipped here). No warning from the build.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs
git add src/Darkraise/Settings/SettingsStore.cs tests/Darkraise.Core.Tests/Settings/SettingsStoreDurabilityTests.cs
git commit -m "fix(settings): keep what the store could not load"
```

### Task 3: Constructor choice per container

**Files:**
- Modify: `src/Darkraise/DependencyInjection/ServiceContainer.cs`
- Test: `tests/Darkraise.Core.Tests/DependencyInjection/ServiceContainerConstructorTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing another task consumes.

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

The class is `ServiceContainerConstructorTests`, namespace `Darkraise.Tests.DependencyInjection`. Each test has its own private nested service type with a public parameterless constructor and a public constructor taking `IDep` (a private nested interface with one implementation), exposing `IDep? Dep`; the types differ per test so that the static cache of the old code cannot carry a choice from one test into another.

- `ServiceContainerConstructorTests.cs::A_second_container_without_the_dependency_uses_the_parameterless_constructor` (unit, A10): given a first container that registers `IDep` and the type (transient) and resolves it (its `Dep` is not null), and a second container that registers only the type, asserts the second container's instance has `Dep == null`; fails today with `InvalidOperationException` "Cannot resolve parameter 'dep'", because the second container gets the first one's cached constructor.
- `ServiceContainerConstructorTests.cs::A_second_container_with_the_dependency_receives_it` (unit, A10): given a first container that registers only the type and resolves it (`Dep == null`), and a second container that registers `IDep` and the type, asserts the second container's instance has a non-null `Dep`, the registered one; fails today because the cached parameterless constructor is reused, so `Dep` is null.
- `ServiceContainerConstructorTests.cs::A_registration_added_later_changes_the_choice` (unit, A11): given one container that registers the type and resolves it (`Dep == null`), then registers `IDep`, asserts the next resolve has a non-null `Dep`; rows for the way the dependency arrives (`AddSingleton<IDep, Dep>()`; `RegisterInstance(typeof(IDep), instance)`; a keyless factory registration). Fails today because the choice made before the registration is cached for good.
- `ServiceContainerConstructorTests.cs::A_scope_uses_its_containers_choice` (unit, §3.2): given a container that registers the type as scoped and `IDep`, asserts an instance resolved through a scope has a non-null `Dep`, and that after a second container without `IDep` resolves the same type through its own scope, that instance has `Dep == null`; fails today on the second container for the reason of the first test. It overlaps that test on the old code and is kept because §3.2 names scopes and it is the only test that resolves through `ServiceScope`: a fix that reads the constructor choice from a static or a scope-level holder on that path fails here and in no transient test.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ServiceContainerConstructorTests"`
Expected: all four tests FAIL, the first with "Cannot resolve parameter 'dep'".

- [ ] **Step 3: Implement**

1. `_constructorCache` becomes an instance field whose value carries the constructor and the registration version it was chosen under.
2. Add a private registration version (an `int`). Each of the four `Register` overloads and the two `RegisterInstance` overloads increments it with `Interlocked.Increment` after it has stored the registration in `_descriptors`. A registration allocates nothing new.
3. `SelectConstructor` reads the version (`Volatile.Read`) before anything else. A cached entry is returned only when its version equals the one just read; otherwise the choice is made as today and stored with the version read at the start, so a choice computed while a registration arrives is never served afterwards.
4. What stays: the choice itself (the constructor with the most parameters that are all registered or defaulted, then the parameterless one), both error messages and their log lines, and `CreateFromType`'s per-resolve `GetParameters` and `Invoke` (P36).
5. Update `SelectConstructor`'s summary: the choice is cached per container and is made again after any registration.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.DependencyInjection"`
Expected: the four new tests and every existing test of the namespace pass.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/DependencyInjection/ServiceContainer.cs tests/Darkraise.Core.Tests/DependencyInjection/ServiceContainerConstructorTests.cs
git add src/Darkraise/DependencyInjection/ServiceContainer.cs tests/Darkraise.Core.Tests/DependencyInjection/ServiceContainerConstructorTests.cs
git commit -m "fix(di): choose constructors per container"
```

### Task 4: One lock per scoped service

**Files:**
- Modify: `src/Darkraise/DependencyInjection/ServiceContainer.cs` (the class `ServiceScope` at its end)
- Test: `tests/Darkraise.Core.Tests/DependencyInjection/ServiceScopeConcurrencyTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing another task consumes.

**Items:** 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

The class is `ServiceScopeConcurrencyTests`, namespace `Darkraise.Tests.DependencyInjection`, with private nested service types.

- `ServiceScopeConcurrencyTests.cs::A_scoped_factory_can_wait_for_another_thread_that_resolves_a_second_scoped_service` (integration, A12): given scoped `Second` (type registration) and scoped `First` registered with a factory that starts `Task.Run(() => resolver.GetRequiredService<Second>())` on the resolver it was given, waits for that task with `Wait(TimeSpan.FromSeconds(10))`, records whether the wait returned true, and returns a `First` holding the task's result when it did (a `First` holding null otherwise), asserts after `scope.Resolver.GetRequiredService<First>()`: the recorded wait result is true (the other thread's resolve returned while the factory was still running), and `First`'s `Second` is the same instance as `scope.Resolver.GetRequiredService<Second>()`. Fails today because the other thread blocks on the scope's one lock until the factory's bounded wait gives up, so the recorded result is false.
- `ServiceScopeConcurrencyTests.cs::Sixteen_threads_resolving_one_scoped_service_get_one_instance` (integration, A13): given a scoped service whose factory increments a counter with `Interlocked.Increment`, and sixteen threads released together by one `ManualResetEventSlim` that each resolve it from the same scope, asserts all sixteen results are the same instance and the counter is 1. A guard: it passes today, and cannot fail on every run of wrong code (accepted by the spec review beside A12).
- `ServiceScopeConcurrencyTests.cs::A_scoped_cycle_on_one_thread_is_reported` (unit, A14): given scoped `Left(Right)` and scoped `Right(Left)`, asserts resolving `Left` from a scope throws `InvalidOperationException` whose message contains `Circular dependency detected`. A guard: it passes today.
- `ServiceScopeConcurrencyTests.cs::A_scoped_factory_that_throws_caches_nothing` (unit, A14): given a scoped service whose factory throws `InvalidOperationException("first")` on its first call and returns an instance afterwards, asserts the first resolve throws that exception, the second returns the instance, a third returns the same instance, and the factory ran exactly twice. A guard: it passes today.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ServiceScopeConcurrencyTests"`
Expected: `A_scoped_factory_can_wait_for_another_thread_that_resolves_a_second_scoped_service` FAILS after its 10-second bound (the recorded wait result is false); the three guards pass.

- [ ] **Step 3: Implement**

1. In `ServiceScope`, replace the field `_lock` with a `ConcurrentDictionary<ServiceKey, object>` of locks per service key.
2. `GetOrCreate`: look up `_scopedInstances` without a lock; take the key's lock (`GetOrAdd(svcKey, static _ => new object())`); look up again; log, run the factory, store the instance, track it. This is the shape `ResolveDescriptor` has for singletons; copy its comment's reason in one line (a constructor runs user code, and one scope-wide lock across it deadlocks a factory that waits for another thread).
3. `Dispose` and `DisposeAsync` clear the lock dictionary after `_scopedInstances`, as the container's `Dispose` clears `_singletonLocks`.
4. What must not change: one scoped service is created at most once per scope; a factory that throws stores nothing; on one thread the re-entrant lock lets a cycle reach `EnterResolution`, which reports it; `TrackDisposable` and the disposal order; register row 9 (an instance created after `Dispose` drained the tracker) is not fixed.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.DependencyInjection"`
Expected: the four new tests and every existing test of the namespace pass, without the 10-second wait.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/DependencyInjection/ServiceContainer.cs tests/Darkraise.Core.Tests/DependencyInjection/ServiceScopeConcurrencyTests.cs
git add src/Darkraise/DependencyInjection/ServiceContainer.cs tests/Darkraise.Core.Tests/DependencyInjection/ServiceScopeConcurrencyTests.cs
git commit -m "fix(di): lock scoped creation per service"
```

### Task 5: DebounceDispatcher runs every last call

**Files:**
- Modify: `src/Darkraise/DebounceDispatcher.cs`
- Test: `tests/Darkraise.Core.Tests/DebounceDispatcherTests.cs` (modify: tests are added, the two existing ones are not edited)

**Interfaces:**
- Consumes: nothing.
- Produces: C5.

**Items:** 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

Every new test builds its dispatcher with `new DebounceDispatcher<int>(100, clock)` (or `new DebounceDispatcher(100, clock)`) over a `ManualClock`, follows the clock rule of Global Constraints, and bounds every await of a result with `WaitAsync(TimeSpan.FromSeconds(10))`. "fN" is a function that increments its own counter and returns N. A "gated" function records `<name>-start` in a shared, locked list of events, completes a `started` signal, awaits a `TaskCompletionSource` the test completes (its gate), records `<name>-end` and returns its number. "Start the first action" means: call `DebounceAsync(first)` with a gated function, `await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(100))`, await its `started` signal.

- `DebounceDispatcherTests.cs::Calls_within_the_interval_run_the_last_function_once` (integration, A15): given `t1 = DebounceAsync(f1)`, `await clock.AdvanceWhenArmedAsync(60 ms)`, `t2 = DebounceAsync(f2)`, asserts `t1` and `t2` are the same object; then `clock.Advance(40 ms)` and `await clock.AdvanceWhenArmedAsync(59 ms)` (which throws `TimeoutException` if a function already ran and no timer is armed) and asserts both counters are 0; then `clock.Advance(1 ms)` and asserts `await t1 == 2`, `f1` ran 0 times and `f2` once.
- `DebounceDispatcherTests.cs::A_call_during_a_running_action_runs_afterwards_with_its_own_task` (integration, A16): given the first action started (`t1`, gated, returns 1) and `t2 = DebounceAsync(second)` where `second` records `second-start` and returns 2, asserts `t2` is not the same object as `t1` and is not completed; then completes the gate, asserts `await t1 == 1`, runs `await clock.AdvanceWhenArmedAsync(100 ms)` and asserts `await t2 == 2` and that the events are exactly `first-start, first-end, second-start`.
- `DebounceDispatcherTests.cs::A_call_during_a_running_action_runs_afterwards_through_Debounce` (integration, A16): given `new DebounceDispatcher(100, clock)`, `Debounce(a1)` where `a1` sets a `started` event and blocks on a `ManualResetEventSlim` (bounded 10 s), the clock advanced as above and `started` awaited, then `Debounce(a2)` where `a2` completes a signal, then `await clock.AdvanceWhenArmedAsync(100 ms)` and `a1` released, asserts `a2`'s signal completes within the bound. `a1` is released in a `finally`, so a failure before that line does not leave it holding a pool thread for its 10 seconds.
- `DebounceDispatcherTests.cs::A_late_call_never_starts_before_the_running_action_ends` (integration, A17): given the first action started and `t2 = DebounceAsync(second)`, then `await clock.AdvanceWhenArmedAsync(100 ms)` (the interval since the second call passes while the first action runs), `clock.Advance(TimeSpan.FromSeconds(10))` and one `await Task.Run(() => { })`, asserts the events are exactly `first-start`; then completes the gate and asserts `await t2 == 2` with no further advance, and that the events are exactly `first-start, first-end, second-start`.
- `DebounceDispatcherTests.cs::Several_calls_during_a_running_action_lead_to_one_further_run` (integration, A18): given the first action started and `t2`, `t3`, `t4` from `DebounceAsync(f2)`, `(f3)`, `(f4)`, asserts `t2` and `t4` are the same object; completes the gate, awaits `t1`, runs `await clock.AdvanceWhenArmedAsync(100 ms)`, asserts `await t4 == 4`, `f2` and `f3` ran 0 times, `f4` once, and `clock.Armed == 0` afterwards.
- `DebounceDispatcherTests.cs::Cancelling_the_latest_callers_token_ends_the_pending_cycle` (integration, A19): given `t1 = DebounceAsync(f1)`, `t2 = DebounceAsync(f2, cts.Token)` and `await clock.AdvanceWhenArmedAsync(10 ms)`, then `cts.Cancel()`, asserts `clock.Armed == 0`, that awaiting `t1` and awaiting `t2` each throw an `OperationCanceledException` (`Assert.ThrowsAnyAsync`, bounded); then `t3 = DebounceAsync(f3)`, `await clock.AdvanceWhenArmedAsync(100 ms)`, asserts `await t3 == 3` and that `f1` and `f2` ran 0 times.
- `DebounceDispatcherTests.cs::Cancelling_a_replaced_callers_token_cancels_only_that_caller` (integration, A20): given `t1 = DebounceAsync(f1, cts.Token)` and `t2 = DebounceAsync(f2)`, then `cts.Cancel()`, asserts awaiting `t1` throws an `OperationCanceledException` and `t2` is not completed; then `await clock.AdvanceWhenArmedAsync(100 ms)` and asserts `await t2 == 2` and `f1` ran 0 times.
- `DebounceDispatcherTests.cs::A_call_with_a_cancelled_token_is_refused_and_changes_nothing` (integration, A21): given `t1 = DebounceAsync(f1)`, `await clock.AdvanceWhenArmedAsync(60 ms)` and `t2 = DebounceAsync(f2, new CancellationToken(canceled: true))`, asserts `t2.IsCanceled` at once; then `clock.Advance(40 ms)` and asserts `await t1 == 1` (a call that had replaced the function or the time would leave `t1` waiting, and the bound fails it) and `f2` ran 0 times.
- `DebounceDispatcherTests.cs::A_function_that_throws_faults_its_callers_and_the_next_call_runs` (integration, A22): rows (a function that throws `InvalidOperationException("boom")` before returning a task; one that returns `Task.FromException<int>` of it). Given `t1` from the row's function and `await clock.AdvanceWhenArmedAsync(100 ms)`, asserts awaiting `t1` throws `InvalidOperationException` with the message `boom`; then `t2 = DebounceAsync(f2)`, `await clock.AdvanceWhenArmedAsync(100 ms)`, asserts `await t2 == 2`.
- `DebounceDispatcherTests.cs::A_call_made_while_a_throwing_function_runs_still_runs` (integration, A22): given the first action started with a gated function that throws `InvalidOperationException("boom")` after its gate, and `t2 = DebounceAsync(f2)`, then the gate completed, asserts awaiting `t1` throws that exception; then `await clock.AdvanceWhenArmedAsync(100 ms)` and asserts `await t2 == 2`.

All ten fail today because the constructor taking a `TimeProvider` does not exist; Step 2 makes `A_call_during_a_running_action_runs_afterwards_with_its_own_task` fail on the old algorithm.

- [ ] **Step 2: Run test to verify it fails**

1. Add only the clock to the old code: the two internal constructors of C5, `DateTime.UtcNow` replaced by the provider's `GetUtcNow().UtcDateTime`, and `Task.Delay(int, token)` replaced by `Task.Delay(TimeSpan, timeProvider, token)`. `DebounceDispatcher` has a primary constructor today; give it two ordinary constructors instead, the public `(int interval)` and the internal one. Change nothing else.
2. Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DebounceDispatcherTests"`
3. Expected: `A_call_during_a_running_action_runs_afterwards_with_its_own_task` FAILS at "not the same object" (the old code returns the running task), and `A_call_during_a_running_action_runs_afterwards_through_Debounce` FAILS with `TimeoutException` (`No timer was armed.`) from `AdvanceWhenArmedAsync` after the clock's own 3-second bound, because the old `Debounce(a2)` only returns the waiting task and arms no timer. The two existing tests pass. Other new tests may fail or time out; note which.

- [ ] **Step 3: Implement**

Rewrite `DebounceDispatcher<T>.DebounceAsync` to spec §3.4. The non-generic class's `DebounceAsync(Func<Task>, token)` and `Debounce(Action, token)` keep their bodies.

1. State under the dispatcher's lock: the pending cycle (latest function, latest caller's token, the timestamp of the latest call from the provider, a number identifying the latest call, one `TaskCompletionSource<T>` created with `TaskCreationOptions.RunContinuationsAsynchronously`, the latest call's token registration, and a `CancellationTokenSource` for the cycle's delay), and whether an action is running together with a signal that completes when it ends.
2. A call whose token is already cancelled returns `Task.FromCanceled<T>(token)` and touches nothing.
3. Any other call, under the lock: when there is no pending cycle, create one and start its wait loop on the thread pool (`Task.Run`, `CancellationToken.None`); otherwise replace the cycle's function, token, timestamp and call number, taking the old registration out to dispose after the lock is released. After the lock: dispose the old registration; when the token can be cancelled, register the callback of point 6, store the registration in the cycle under the lock if this call is still the cycle's latest (dispose it outside the lock otherwise), and check the token once more, running the callback's body when it is cancelled. Return `cycle.Task` when the token cannot be cancelled, so those callers hold the same object, else `cycle.Task.WaitAsync(token)`.
4. The wait loop of a cycle: under the lock, stop when the cycle is no longer the pending one; compute the time left of the interval since the latest call and read whether an action is running. Time left: `await Task.Delay(left, timeProvider, cycle's delay token)` and loop (a delay cancelled by point 6 ends the loop). No time left and an action running: await that action's end signal and loop. No time left and nothing running: in the same lock acquisition take the function, clear the pending cycle and mark an action running; then leave the loop.
5. Running: outside the lock, dispose the cycle's registration and its delay source, then invoke the function on the thread pool, never inside a caller's `DebounceAsync` call and never under the lock. Complete the cycle's task with the result; fault it with the exception when the function throws or its task faults; cancel it when the function's task is cancelled. In a `finally`, under the lock, clear the running mark, then complete the end signal outside the lock.
6. The token callback, for call number `n` of cycle `c`: under the lock, do nothing unless `c` is still the pending cycle and `n` its latest call; otherwise clear the pending cycle. Then, outside the lock and before the callback returns, cancel and dispose `c`'s delay source (so its timer is gone, C5) and cancel `c`'s task with that token. A registration is never disposed while the lock is held.
7. The dispatcher observes every cycle task's exception itself (a continuation with `TaskContinuationOptions.OnlyOnFaulted` that reads `Exception`), because a caller that left through `WaitAsync` no longer does.
8. Time comes only from the provider (`GetTimestamp` and `GetElapsedTime`, or `GetUtcNow`); no `DateTime.UtcNow` stays in the file.
9. XML documentation: a summary on `DebounceDispatcher<T>` that states the contract (the last function of a burst runs once the interval has passed since the last call; a call made while an action runs starts a new cycle that runs after it; two actions of one dispatcher never overlap; a function always runs on the thread pool), and on `DebounceAsync` the token rules (a cancelled token is refused at once; the latest caller's token ends a pending cycle for every caller; a replaced caller's token cancels only that caller's task; a running function is stopped for no token). Summaries on the non-generic class and its two methods. The old comment about the pre-cancelled token goes with the code it described.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DebounceDispatcherTests"`
Expected: the ten new tests and the two existing ones pass. Run the command three times in all: a test that passes only sometimes is a defect of the test or of the code and is fixed before the commit.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/DebounceDispatcher.cs tests/Darkraise.Core.Tests/DebounceDispatcherTests.cs
git add src/Darkraise/DebounceDispatcher.cs tests/Darkraise.Core.Tests/DebounceDispatcherTests.cs
git commit -m "fix(core): run a debounce call made mid-action"
```

### Task 6: Resume completes the pause and waits observe cancellation

**Files:**
- Modify: `src/Darkraise/PauseTokenSource.cs`
- Modify: `src/Darkraise/PauseToken.cs`
- Modify: `src/Darkraise/InterruptionToken.cs`
- Create: `tests/Darkraise.Core.Tests/InlinePostContext.cs`
- Test: `tests/Darkraise.Core.Tests/PauseTokenSourceTests.cs` (modify: tests are added)
- Test: `tests/Darkraise.Core.Tests/InterruptionTokenSourceTests.cs` (modify: tests are added)

**Interfaces:**
- Consumes: nothing.
- Produces: C6, C7.

**Items:** 5

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

Create `InlinePostContext` as C7. A test "under the context" is a synchronous method that wraps its body in `using (InlinePostContext.Install(out var context))`: every reply of the source is then a `Post` that runs inline, so a task's state can be asserted right after the call that should or should not complete it, and `context.Posts` counts the replies.

In `PauseTokenSourceTests.cs`:

- `PauseTokenSourceTests.cs::PauseAsync_completes_when_resumed_before_any_worker_waits` (unit, A23): given `pause = source.PauseAsync()` and `source.Resume()` with no context installed, asserts `await pause.WaitAsync(TimeSpan.FromSeconds(10))` completes and `pause.IsCompletedSuccessfully`; fails today with `TimeoutException`, because `Resume` never completes the acknowledgement.
- `PauseTokenSourceTests.cs::PauseAsync_after_a_resume_starts_a_new_pause` (unit, A23; under the context): given `first = PauseAsync()`, `Resume()`, `second = PauseAsync()`, asserts `first.IsCompletedSuccessfully`, `second` is not the same object as `first`, `second` is not completed and `source.IsPaused`; then `source.Token.WaitForResumeAsync()` and asserts `second.IsCompletedSuccessfully`; then `Resume()`, `third = PauseAsync()`, `Resume()` and asserts `third.IsCompletedSuccessfully`. Fails today at the first assertion.
- `PauseTokenSourceTests.cs::A_wait_with_a_token_is_cancelled_while_paused` (unit, A24; under the context): given `pause = PauseAsync()` and `wait = source.Token.WaitForResumeAsync(cts.Token)`, asserts `pause.IsCompletedSuccessfully` (the wait acknowledged) and `wait` is not completed; after `cts.Cancel()` asserts `wait.IsCanceled`, that `wait.GetAwaiter().GetResult()` throws an `OperationCanceledException` whose `CancellationToken` equals `cts.Token`, and `source.IsPaused`.
- `PauseTokenSourceTests.cs::A_wait_whose_token_is_already_cancelled_acknowledges_nothing` (unit, A24; under the context): given `pause = PauseAsync()` and `wait = source.Token.WaitForResumeAsync(new CancellationToken(canceled: true))`, asserts `wait.IsCanceled`, `context.Posts == 0` and `pause` is not completed.
- `PauseTokenSourceTests.cs::A_wait_with_a_token_on_a_source_that_is_not_paused` (unit, A24): asserts `WaitForResumeAsync(new CancellationToken(canceled: true)).IsCanceled` and `WaitForResumeAsync(liveCts.Token).IsCompletedSuccessfully` on a source that was never paused, and the same two results on a `default(PauseToken)`.
- `PauseTokenSourceTests.cs::A_cancelled_wait_releases_no_other_waiter` (unit, A26; under the context): given `PauseAsync()`, `w1 = WaitForResumeAsync(cts1.Token)`, `w2 = WaitForResumeAsync()` and `w3 = WaitForResumeAsync(cts3.Token)`, asserts `context.Posts == 1` (the acknowledgement); after `cts1.Cancel()` asserts `w1.IsCanceled`, `context.Posts == 2`, and `w2` and `w3` are not completed; after `Resume()` asserts `w2.IsCompletedSuccessfully`, `w3.IsCompletedSuccessfully` and `context.Posts == 4`; after `cts3.Cancel()` asserts `w3.IsCompletedSuccessfully` still and `context.Posts == 4`.

In `InterruptionTokenSourceTests.cs` (each test that pauses calls `source.Resume()` in a `finally`, so a failing run leaves no blocked thread):

- `InterruptionTokenSourceTests.cs::Cancel_during_a_pause_cancels_WaitForCancelOrPauseAsync` (unit, A25): given `pause = source.PauseAsync()`, `wait = source.Token.WaitForCancelOrPauseAsync()` and `source.Cancel()`, asserts awaiting `wait.WaitAsync(TimeSpan.FromSeconds(10))` throws an `OperationCanceledException` (`Assert.ThrowsAnyAsync`) and `source.IsPaused` is still true; fails today with `TimeoutException`.
- `InterruptionTokenSourceTests.cs::Cancel_during_a_pause_makes_a_blocked_WaitForCancelOrPause_throw` (integration, A25): given `pause = source.PauseAsync()`, `worker = Task.Run(() => token.WaitForCancelOrPause())`, `await pause.WaitAsync(10 s)` (the worker reached its wait) and `source.Cancel()`, asserts awaiting `worker.WaitAsync(10 s)` throws an `OperationCanceledException`; fails today with `TimeoutException`.
- `InterruptionTokenSourceTests.cs::Cancel_during_a_pause_makes_a_blocked_Wait_return` (integration, A25): the same with `worker = Task.Run(() => token.Wait(5000))`; asserts `await worker.WaitAsync(10 s)` completes without an exception; fails today with `TimeoutException`.
- `InterruptionTokenSourceTests.cs::WaitForResumeAsync_without_a_token_ignores_cancellation` (unit, A27; under the context): given `PauseAsync()`, `wait = source.Token.WaitForResumeAsync()` and `source.Cancel()`, asserts `context.Posts == 1` (the acknowledgement only) and `wait` is not completed; after `Resume()` asserts `wait.IsCompletedSuccessfully`. A guard: it passes today.
- `InterruptionTokenSourceTests.cs::Cancel_does_not_run_the_cancelled_waits_continuation` (integration, A33): given a local async function called directly on the test thread (so it runs synchronously up to its `await`) whose body is `try { await token.WaitForCancelOrPauseAsync(); } catch (OperationCanceledException) { started.Set(); released = release.Wait(TimeSpan.FromSeconds(10)); }`, a source paused before the call and no context installed, the test calls `source.Cancel()`, then asserts `started.Wait(10 s)`, sets `release`, awaits the function's task (bounded) and asserts `released` is true. A continuation run inside `Cancel` blocks `Cancel` for its 10 seconds and leaves `released` false. Fails today because the wait is never cancelled (`started` is not set within the bound).

- [ ] **Step 2: Run test to verify it fails**

First run, with `InlinePostContext` and only the tests that use today's API (every test above except the four of `PauseTokenSourceTests.cs` that call `WaitForResumeAsync` with a token):
Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PauseTokenSourceTests|FullyQualifiedName~InterruptionTokenSourceTests"`
Expected: `PauseAsync_completes_when_resumed_before_any_worker_waits` and `Cancel_during_a_pause_cancels_WaitForCancelOrPauseAsync` FAIL with `TimeoutException`; so do the two blocked-wait tests and the A33 test; `PauseAsync_after_a_resume_starts_a_new_pause` fails at its first assertion; the A27 guard and the existing tests pass.

Second run, after adding the four tests with a token: the same command.
Expected: the build fails with CS1501 (no overload of `WaitForResumeAsync` takes 1 argument).

- [ ] **Step 3: Implement**

1. `PauseTokenSource.Resume`: under the lock, also take the pending acknowledgement and its context and clear both; after the lock, complete the acknowledgement through `Reply`, then the waiters as today. A `PauseAsync` after that starts a new pause with a new task, as the existing `if (!paused)` branch already does.
2. `PauseTokenSource.WaitForResumeAsync(CancellationToken)` (C6); the existing parameterless internal method calls it with `CancellationToken.None`:
   - a token that is already cancelled returns `Task.FromCanceled(token)` before the lock is taken, paused or not, and acknowledges nothing;
   - under the lock: not paused returns `CompletedTask`; otherwise add a waiter (its source, its captured context, and a slot for its registration) to the waiters, and take the pending acknowledgement as today. The waiters' collection must allow removing one waiter (the `Queue` becomes a `List` or a `LinkedList`);
   - after the lock: reply the acknowledgement as today. When the token can be cancelled, register the callback below, store the registration on the waiter, and check the token once more, running the callback's body when it is cancelled;
   - the callback: under the lock, do nothing unless the waiter is still among the waiters; otherwise remove it. Then, outside the lock, complete it through `Reply(() => waiter.Tcs.TrySetCanceled(token), waiter.Context)`, never inline in the callback;
   - `Resume` disposes the registrations of the waiters it took after it has released the lock. No registration is disposed while the lock is held.
3. `PauseToken`: add the public overload of C6: a cancelled token returns `Task.FromCanceled(cancellationToken)`; otherwise `IsPaused ? source.WaitForResumeAsync(cancellationToken) : PauseTokenSource.CompletedTask`. A `default(PauseToken)` has a null source and must not throw. The parameterless overload is unchanged.
4. `InterruptionToken`: `WaitForCancelOrPauseAsync` returns `pauseToken.WaitForResumeAsync(cancellationToken)` after its `ThrowIfCancellationRequested`; `WaitForCancelOrPause` passes the token inside its `Task.Run`, so it throws `OperationCanceledException` when cancelled during the pause; `Wait(milliseconds)` passes the token inside its `Task.Run` too and returns when that wait is cancelled (catch `OperationCanceledException` around it and return). `WaitForResumeAsync()` is not changed. Both synchronous methods keep their `Task.Run` (P40).
5. XML documentation on every public member of the three types that this task changes or adds: `Resume`, `PauseAsync` (completes when a worker reaches a wait or the source is resumed, whichever is first), both `WaitForResumeAsync` overloads of `PauseToken`, `WaitForCancelOrPauseAsync`, `WaitForCancelOrPause`, `Wait`, and `InterruptionToken.WaitForResumeAsync()`, which says that it does not observe cancellation and names `WaitForCancelOrPauseAsync` as the method that does.
6. What must not change: `Reply`'s two routes (the captured context, else the thread pool); `InterruptionTokenSource`; the five existing tests of `PauseTokenSourceTests` and the four of `InterruptionTokenSourceTests`.

- [ ] **Step 4: Run test to verify it passes**

1. Run the command of Step 2. Expected: every test of both classes passes. Run it three times in all; a test that passes only sometimes is fixed before the commit.
2. Prove the A33 test can fail: for one run, complete the cancelled waiter inline in the callback (`waiter.Tcs.TrySetCanceled(token)` in place of the `Reply`), run `FullyQualifiedName~Cancel_does_not_run_the_cancelled_waits_continuation`, see it fail with `released` false, and restore the `Reply` (`git diff src/Darkraise/PauseTokenSource.cs` shows it).

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/PauseTokenSource.cs src/Darkraise/PauseToken.cs src/Darkraise/InterruptionToken.cs tests/Darkraise.Core.Tests/InlinePostContext.cs tests/Darkraise.Core.Tests/PauseTokenSourceTests.cs tests/Darkraise.Core.Tests/InterruptionTokenSourceTests.cs
git add src/Darkraise/PauseTokenSource.cs src/Darkraise/PauseToken.cs src/Darkraise/InterruptionToken.cs tests/Darkraise.Core.Tests/InlinePostContext.cs tests/Darkraise.Core.Tests/PauseTokenSourceTests.cs tests/Darkraise.Core.Tests/InterruptionTokenSourceTests.cs
git commit -m "fix(core): end a pause on resume or cancellation"
```

### Task 7: CopyFileSafe checks its destination

**Files:**
- Modify: `src/Darkraise/Helpers/PathHelper.cs`
- Test: `tests/Darkraise.Core.Tests/Helpers/PathHelperTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing another task consumes.

**Items:** 6

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

The class is `PathHelperTests : IDisposable`, namespace `Darkraise.Tests.Helpers`, with its own directory under `Path.GetTempPath()` deleted in `Dispose`. "The source" is a file in that directory holding the text `payload`; "a missing source" is a path in it that does not exist. `Assert.Throws<T>` matches the exact type.

- `PathHelperTests.cs::A_bare_file_name_is_copied_into_the_current_directory` (integration, A28): given the destination `"drcopy_" + Guid.NewGuid().ToString("N") + ".tmp"` (no directory part), asserts after `CopyFileSafe(source, destination)` that `Path.Combine(Directory.GetCurrentDirectory(), destination)` exists and holds `payload`; the file is deleted in a `finally`, and the current directory is not changed. Fails today with `ArgumentException` from `Directory.CreateDirectory("")`.
- `PathHelperTests.cs::An_empty_root_or_null_destination_throws` (unit, A29): rows of destination (`""`; `Path.GetPathRoot(Path.GetTempPath())`; `null`) crossed with source (the source; a missing source). Asserts `ArgumentException` whose `ParamName` is `destFileName` for the empty and the root destination and `ArgumentNullException` with the same `ParamName` for null, and that the test's directory holds only the source file afterwards. Fails today because every row returns without throwing.
- `PathHelperTests.cs::A_missing_source_creates_nothing` (unit, A30): given a missing source and the destination `<dir>/a/b/out.txt`, asserts the call returns and `<dir>/a` does not exist. A guard: it passes today.
- `PathHelperTests.cs::Missing_destination_folders_are_created` (unit, A30): given the destination `<dir>/a/b/out.txt`, asserts it holds `payload` afterwards. A guard: it passes today.
- `PathHelperTests.cs::An_existing_destination_throws_unless_overwrite_is_set` (unit, A30): given an existing destination holding `old`, asserts `CopyFileSafe(source, destination)` throws `IOException` and leaves `old`, and `CopyFileSafe(source, destination, overwrite: true)` leaves `payload`. A guard: it passes today.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PathHelperTests"`
Expected: `A_bare_file_name_is_copied_into_the_current_directory` FAILS with `ArgumentException`, and `An_empty_root_or_null_destination_throws` FAILS on every row (no exception was thrown); the three guards pass.

- [ ] **Step 3: Implement**

`CopyFileSafe`, in this order (spec §3.6):

1. `ArgumentNullException.ThrowIfNull(destFileName)`; an empty destination, or one whose `Path.GetDirectoryName` is null (a root path), throws `ArgumentException` with `nameof(destFileName)` as its parameter name and a message that says the destination names no file.
2. A source that does not exist returns without doing anything, as today.
3. The destination's folder is created (through `EnsureDirectory`) only when the directory part is not empty.
4. `File.Copy(sourceFileName, destFileName, overwrite)` as today.

Add a `///` summary to the method that states the four points and the exceptions. Nothing else in `PathHelper` changes.

- [ ] **Step 4: Run test to verify it passes**

Run the command of Step 2. Expected: the five tests pass, and `git status --short` shows no `drcopy_*.tmp` file left in the repository.

- [ ] **Step 5: Commit**

Each line is its own call.

```bash
csharpier format src/Darkraise/Helpers/PathHelper.cs tests/Darkraise.Core.Tests/Helpers/PathHelperTests.cs
git add src/Darkraise/Helpers/PathHelper.cs tests/Darkraise.Core.Tests/Helpers/PathHelperTests.cs
git commit -m "fix(core): validate CopyFileSafe destinations"
```

### Task 8: Documentation, checks and CI

**Files:**
- Modify: `CHANGELOG.md` (`## [Unreleased]`)
- Modify: `CLAUDE.md` (the section "Application Settings", the two statements of the size of `darkraise-core-tests`, the list of areas of `Darkraise.Core.Tests`)

**Interfaces:**
- Consumes: the behaviour of Tasks 1 to 7 (C2 to C6); the note on row 1 of the register (C9).
- Produces: nothing.

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because the task changes prose no script reads and its checks are the suites and builds of Steps 3 to 5**

- [ ] **Step 2: Write the documentation**

1. `CHANGELOG.md`, under `## [Unreleased]`: under `### Added`, `PauseToken.WaitForResumeAsync(CancellationToken)`. Under `### Changed` (create the heading if absent), one entry for each behaviour change of spec §3.7, in its words: `settings.json` is replaced, not rewritten (its identity changes at every save, a symbolic link is written through, on Windows access rules set on the file itself are lost to the folder's, and where the system refuses the rename the store writes in place and says so once in the log); a save is refused through `SaveFailed` while a copy of an unreadable file cannot be written and for the whole run of a store whose first read failed; an unreadable file, one whose root is not an object and one with an unreadable section is kept as `settings.json.corrupted-<hash>`, a killed process can leave a `settings.json.<hex>.tmp`, and the store removes neither; a save flushes to disk, with the two figures of row 1's register note; a container no longer inherits another container's constructor choice and a type resolved again after a registration can be built through a different constructor; factories of different scoped services of one scope can run concurrently; the three `DebounceDispatcher` changes; `PauseAsync` completes on a resume and a worker cancelled while paused is woken (`WaitForCancelOrPause` throws, `WaitForCancelOrPauseAsync` is cancelled, `Wait` returns); `CopyFileSafe` copies to a bare file name and throws for a null, empty or root destination, also when the source is missing.
2. `CLAUDE.md`, "Application Settings": below the code block add, in the file's terse style, that a save replaces `settings.json` through a temporary file and a rename and writes in place only where the system refuses that; that an unreadable file or section is kept as `settings.json.corrupted-<hash>` and a save is refused through `SaveFailed` while that copy cannot be written or when the first read failed; and that a killed process can leave a `settings.json.<hex>.tmp` the store never removes.
3. `CLAUDE.md`, test counts: replace `4,220` in "Testing & Build Gotchas" and in the `Darkraise.Core.Tests` entry with the total that `darkraise-core-tests` reports in Step 3's Integration check, and add `Helpers` to that entry's list of areas.
4. Read every public member Tasks 1 to 7 added or changed once more for its XML documentation (spec §3.8) and fix what is missing.

- [ ] **Step 3: Run the checks on this host**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/warnings.sh core > .dforge/sdd/2026-12-07-settings-di-utility-defects/warnings-after.txt`, then `dotnet build-server shutdown`, then `diff .dforge/sdd/2026-12-07-settings-di-utility-defects/warnings-base.txt .dforge/sdd/2026-12-07-settings-di-utility-defects/warnings-after.txt` (the base is the file Task 1 Step 1 recorded; exit 1 of `warnings.sh` only says warnings exist, exit 2 is a build error to fix first) — expected: the diff adds no warning in a file under `src/Darkraise/Settings`, `src/Darkraise/DependencyInjection` or `src/Darkraise/Helpers`, nor in `DebounceDispatcher.cs`, `PauseToken.cs`, `PauseTokenSource.cs` or `InterruptionToken.cs`. A warning with the same rule and file as a base line, at another line number, is the same warning.
Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -p:EnableWindowsTargeting=true -m:2` then `dotnet build-server shutdown` — expected: 0 errors, so the Win32UI callers of `DebounceDispatcher` and `InterruptionToken` still compile.
Run: the Integration check of the header in the background with its timeout — expected: no failed test in a class this plan added or changed. The foreign failures of Global Constraints are reported in the ledger line, not fixed.

- [ ] **Step 4: Publish and run the NativeAOT host for the changed areas**

```bash
export TMPDIR=/var/tmp/settings-aot && mkdir -p "$TMPDIR" && export AOT_OUT=$(mktemp -d)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1500 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'; dotnet build-server shutdown
"$AOT_OUT/darkraise-core-tests" --filter Darkraise.Tests.Settings --filter Darkraise.Tests.DependencyInjection --filter Darkraise.Tests.Helpers --filter DebounceDispatcherTests --filter PauseTokenSourceTests --filter InterruptionTokenSourceTests --not-trait Category=Timing
```

Expected: the publish reports no trim or AOT warning and every selected test passes natively (the A34 test and the Windows test skipped). Remove `/var/tmp/settings-aot` afterwards.

- [ ] **Step 5: Commit, push and read CI on three platforms**

Each line is its own call.

```bash
git add CLAUDE.md CHANGELOG.md
git commit -m "docs(core): document the settings and DI fixes"
git branch --show-current
ALLOW_PUSH=1 git push -u origin HEAD
tools/ci-wait.sh --event push
tools/ci-dispatch.sh windows=true macos=true
```

Reading the runs. Both scripts exit non-zero while the foreign failures of Global Constraints exist, so their exit code does not decide the task: the reads below do. Each script prints its run's URL, whose last segment is `<run id>`. `gh run view <run id> --json jobs --jq '.jobs[] | "\(.databaseId) \(.name) \(.conclusion)"'` lists the jobs; `mkdir -p /var/tmp/settings-ci` and save one log per job with `gh run view <run id> --log --job <job id> > /var/tmp/settings-ci/<platform>.log`. Remove the folder after Step 6.

- Linux (push run) and macOS (dispatched run). `dotnet test --project`, which the steps `Framework tests (JIT)` run, prints one `failed <full test name>` or `skipped <full test name>` line per failed or skipped test, the reason below it, and no line for a passed test (seen on this host 2026-12-07: `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --filter ObjectDirectoriesTests` printed two `skipped Darkraise.Tests.Git.ObjectDirectoriesTests.…` lines and `skipped: 2`). So a test of this plan ran and passed in a job when that step printed its `Test run summary` and the log has neither line for it. Run `rg -n "(failed|skipped) Darkraise\.Tests\.(Settings|DependencyInjection|Helpers|DebounceDispatcherTests|PauseTokenSourceTests|InterruptionTokenSourceTests)" /var/tmp/settings-ci/<platform>.log`. Expected on both platforms: no `failed` line, and `skipped` lines only for `Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased` and for tests whose contract in this plan says they are skipped off Windows. A `skipped` line for `Save_is_refused_for_a_file_without_write_permission` (A34), `Save_leaves_a_previously_opened_handle_reading_the_old_content`, `Save_writes_through_a_symbolic_link`, `Save_keeps_the_permission_bits_of_the_file` or `The_copy_of_an_owner_only_file_is_owner_only` fails the read; for A34 it means the runner is privileged, which is reported and the test is not weakened.
- Windows (dispatched run). `tools/test.sh`, which the steps `Core tests` and `Win32UI tests` run, prints per process a totals line, up to 100 `failed <full test name>` lines and up to 60 `skipped` lines. Expected: the `core (framework host)` totals line is present, and `rg -n "failed .*(Darkraise\.Tests\.(Settings|DependencyInjection|Helpers)|DebounceDispatcherTests|PauseTokenSourceTests|InterruptionTokenSourceTests|FileBrowserSearchDebounceTests)" /var/tmp/settings-ci/windows.log` prints nothing. A4's only skip is `Assert.SkipUnless(OperatingSystem.IsWindows(), …)` (`tests/Darkraise.Core.Tests/Settings/SettingsStoreTests.cs`), which a Windows runner cannot take, so with the totals line present and no `failed` line it ran and passed. The job uploads its result files only when it failed (`ci.yml`, `Upload test results`, `if: failure()`); when it did, confirm from them as well: `gh run download <run id> -n test-results -D /var/tmp/settings-ci/windows`, then `rg -o "<UnitTestResult[^>]*>" /var/tmp/settings-ci/windows/core/core-native.trx | rg Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased` — expected: one element with `outcome="Passed"` (`NotExecuted` is a skip, and no element means it did not run: both fail the read).

`git branch --show-current` must print a name matching `feat/**`; otherwise stop and report. Expected: in the push run, the steps `Framework tests (JIT)` and `Framework tests (linux-x64)` name no failed test of this plan's classes, and the A34 test ran there and passed (the runner is not privileged), each read as "Reading the runs" above says. In the dispatched run, read the Windows job's `Core tests` and `Win32UI tests` steps and the macOS job's `Framework tests (JIT)` step: no failed test in `Darkraise.Tests.Settings`, `Darkraise.Tests.DependencyInjection`, `Darkraise.Tests.Helpers`, `DebounceDispatcherTests`, `PauseTokenSourceTests`, `InterruptionTokenSourceTests` or `FileBrowserSearchDebounceTests`; `Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased` (A4) ran on Windows and passed; the symbolic-link, permission and A34 tests ran on macOS and passed. A red test of this plan on any platform is debugged with dforge:systematic-debugging, fixed on the branch with its own commit and pushed the same way; if A4 fails, the change is confined to steps 4 and 5 of spec §3.1. A red step outside this plan's files (rows 11 and 12 of the Jobs register) is reported in the ledger line and in the register (`scripts/register add`), not fixed, and does not fail the task.

- [ ] **Step 6: Record the outcome**

Add the run URLs and conclusions to the task's ledger line. No merge follows (`Finish: keep`).
