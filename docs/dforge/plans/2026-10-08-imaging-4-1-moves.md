# Imaging Step 4-1 — The Document Registry and the Crash Dump Move Into the Framework Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move darkfoto's `DocumentRegistry` and `DocumentAdoptionGuard` into `Darkraise.Imaging.Editor` and its `CrashDump` into core `Darkraise`, with darkfoto consuming both and nothing a darkfoto user can see changed.

**Architecture:** Spec §3.1 and §3.2. Task 1 takes the baseline. Tasks 2 and 3 add the registry and the guard to the editor with their tests; Task 4 switches darkfoto to them. Task 5 adds `Darkraise.Diagnostics.CrashDump` with public try-methods and `TryRunHelper`, and its tests; Task 6 switches darkfoto to it and Task 7 removes darkfoto's moved facts. Task 8 documents the API and updates the modder spec's sentence; Task 9 is the checkpoint against Task 1's baseline.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Imaging.Editor over Darkraise.Win32UI, core Darkraise (BCL only), xUnit v3 1.0.0 under Microsoft Testing Platform (editor and darkfoto suites), xUnit 2.9.3 under VSTest (`Darkraise.Tests`), NativeAOT (`IsAotCompatible`), csharpier at width 130, PowerShell 7, Git Bash.

**Spec:** `docs/superpowers/specs/2026-10-08-imaging-step4-design.md` — read §1.1, §1.2, §2 (D-S4-2, D-S4-3), §3.1, §3.2, §5 and §9 before any task.

**Execution:** inline — `claude --model sonnet --effort medium` — no task is heavy (the highest total is 4, no risk 3), so every task is self-implemented; the highest self-implemented total is 4.

**Plan review:** 2026-10-08 — dr-superpowers:judge-opus — executability 14 / coherence 13 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- **Repositories and branches.** Framework: `C:/Repositories/Personal/darkraise-framework` (`FW` below), a new branch `feat/imaging-4-1-moves` cut from `master` (`792f7a67` or later). darkfoto: `C:/Repositories/Personal/darkfoto` (`DF` below), a new branch `feat/imaging-4-1-moves` cut from `main` (`0a982e4f` or later), in place, never a worktree: darkfoto builds against the framework's working tree through `DarkraisePath`, so a worktree of either repository silently builds against the wrong framework. darkraise-modder: `C:/Repositories/Personal/darkraise-modder` (`MD` below), touched only by Task 8 (a docs branch) and built, never changed, by Tasks 1 and 9. Every command names the repository it runs in. New files under `FW/docs/superpowers/` are git-ignored and need `git add -f`.
- **Local commits only; the owner pushes and merges.** One conventional commit per task and repository (subject ≤ 50 characters, imperative, no period). Nothing is pushed or merged.
- **darkfoto commits name their paths:** `git -C "$DF" commit -m "…" -- <paths>`, never `git commit -a` and never a bare `git commit` after `git add`. After each darkfoto commit, `git -C "$DF" show --stat HEAD | grep -c '\.claude/'` prints `0`.
- **Behaviour is unchanged** (spec §4): the moved types keep their members and behaviour; the only API changes are the ones the Contracts list.
- **darkfoto builds after every task that changes it** (Tasks 4 to 7): `timeout 1500 dotnet build "$DF/darkfoto.sln" -c Release -v q -nologo` with the warning filter of the Commands bullet printing nothing. **Between Task 2 and Task 4 darkfoto is expected not to build**: files that import both `Darkfoto.App.Shell` and `Darkraise.Imaging.Editor` see two `DocumentRegistry` types (CS0104) until Task 4 deletes darkfoto's copy. Tasks 2 and 3 never build or edit darkfoto.
- **Warnings.** Every touched project sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` except `src/Darkraise`, `src/Darkraise.Win32UI` and `src/Darkraise.WpfEx`, which print pre-existing warnings: ignore warning lines under those three trees only, **except** any warning naming `src/Darkraise/Diagnostics/`, which is new code and must not warn. `Darkraise` and `Darkraise.Imaging.Editor` keep `IsAotCompatible`; no reflection, no dynamic code.
- **Formatting:** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`), width 130. Run it on every C# file a task touches before the task's commit.
- **Tests never create a real window handle** (CLAUDE.md). The editor tests here use `FakeDocumentSurface` and an `EditorDocument` with an inline `post`; no task opens a window except GuiVerify in Tasks 1 and 9.
- **Commands** (Release; one suite at a time; explicit timeouts; never a watch mode; kill only processes you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`):
  - Editor tests: build `timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo` from `FW`; run `FW/tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class <Namespace.Class>` and read `| grep -aE '^\s+(total|failed|skipped):|^failed '`. One filter kind per call.
  - `Darkraise.Tests`: `timeout 1000 bash tools/test.sh --timeout 900 <substring>` from `FW` (the substring becomes `FullyQualifiedName~<substring>`); read its summary line.
  - Whole suites, each as a background task watched with the Monitor tool, never a sleep loop: `timeout 3900 bash tools/test.sh --timeout 3600` (`Darkraise.Tests`), `timeout 7200 bash tools/test-imaging.sh` (imaging), `timeout 1800 bash tools/test-imaging.sh --project editor` (editor). The scripts shut the build server down themselves.
  - darkfoto build: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'` from `DF`; it must print nothing. Then `... | grep -E "src[\\/]Darkraise[\\/]Diagnostics"` on the same output must print nothing. App suite: `bash T/app-sequence.sh` (below), never one process. App executable: `DF/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (`--filter-namespace <ns>` or `--filter-class <class>`). Verification suite: `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`. GuiVerify: `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` (opens a real window; needs the desktop and nothing else running; timeout 1800 s). Gates from `DF`, timeout 1800 s each: `pwsh build/verify-format.ps1`, `verify-register.ps1`, `verify-licenses.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1`, `verify-aot.ps1`.
  - Modder build (build only): `pwsh -NoProfile -File scripts/build.ps1 -Repo modder` from `MD`, timeout 1500 s.
  - After any `dotnet build` or test run: `dotnet build-server shutdown` in the repository you built, then confirm no `testhost`, `Darkraise.*Tests`, `Darkfoto.*` or `dfverify` process you started is still running.
- **Scratch files** live under `C:/Users/Darkraise/AppData/Local/Temp/imaging-4-1/` (`T` below) and are never committed. **`T/app-sequence.sh`** (saved by Task 1):

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first.
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  A green run prints `failed: 0` for every namespace. Two known flakes, neither caused by this plan: `Darkfoto.App.Tests.Desktop` inside the sequence when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load. Rerun either alone; only a failure that repeats alone is a finding.
- **Comments:** none unless the WHY is non-obvious; never reference a task, a register row or this plan in a comment. Moved comments keep their reasoning; sentences that name a darkfoto caller are rewritten as the plan's code shows.
- **Register:** `docs/superpowers/registers/2026-10-08-imaging-step4.md`; this plan discharges rows 1 and 4. Task 9 sets them with `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register set`.

## Contracts

- **`DocumentRegistry`** (Task 2): `public sealed class DocumentRegistry : IEditorDocuments` in `FW/src/Darkraise.Imaging.Editor/DocumentRegistry.cs`, namespace `Darkraise.Imaging.Editor`. Members exactly as darkfoto's: `ReadOnlyObservableCollection<EditorDocument> Workspaces`, `EditorDocument? Active`, `event EventHandler? ActiveChanged`, `string NextUntitledTitle()`, `void Add(EditorDocument workspace)`, `void SetActive(EditorDocument workspace)`, `Func<EditorDocument, Task>? BeforeClose { get; set; }`, `Task BeforeCloseAllAsync()`, `Task CloseAsync(EditorDocument workspace)`.
- **`DocumentAdoptionGuard`** (Task 3): `public static class DocumentAdoptionGuard` in `FW/src/Darkraise.Imaging.Editor/DocumentAdoptionGuard.cs`, namespace `Darkraise.Imaging.Editor`: `static Task<EditorDocument> RegisterAsync(IDocumentSurface surface, Func<EditorDocument> registerWorkspace)`.
- **`CrashDump`** (Task 5): `public static partial class CrashDump` and `public enum DumpKind { Normal = 0x0, WithDataSegs = 0x1 }` in `FW/src/Darkraise/Diagnostics/CrashDump.cs`, namespace `Darkraise.Diagnostics`. Public: `const string HelperSwitch = "--write-dump"`, `string? LastHelperDiagnostic { get; }`, `bool WriteSelf(string path, DumpKind kind = DumpKind.Normal, string? helperExePath = null)`, `bool TryWriteSelf(string path, DumpKind kind, out int lastError, string? helperExePath = null)`, `bool WriteFor(int processId, string path, DumpKind kind = DumpKind.Normal)`, `bool TryWriteFor(int processId, string path, DumpKind kind, out int lastError)`, `bool TryRunHelper(string[] args, TextWriter output, out int exitCode)` (false and exit 0 when `args[0]` is not `HelperSwitch`; otherwise true with exit 2 for unusable arguments, 3 for a failed write, 0 for a written dump). Internal: `const int PartialCopyAttempts = 5`, `bool RetryOnPartialCopy(Func<int> attempt, out int lastError)`.
- **darkfoto after Task 4:** no `Darkfoto.App.Shell.DocumentRegistry` or `DocumentAdoptionGuard`; files that use them carry `using Darkraise.Imaging.Editor;`.
- **darkfoto after Task 6:** no `Darkfoto.App.Diagnostics.CrashDump`; `SmokeRunner.Run` answers the helper switch with `CrashDump.TryRunHelper`; files that use the dump carry `using Darkraise.Diagnostics;`.
- **The checkpoint note** (Task 9): `FW/docs/superpowers/notes/2026-10-08-imaging-4-1-checkpoint.md`; the baseline record (Task 1): `T/baseline.md`.

## Assumptions (evidence)

- **The registry and the guard depend on nothing of darkfoto's:** their usings are `System.Collections.ObjectModel`, `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Editor.Canvas` and `Darkraise.Imaging.Editor.Ports` (`DF/src/Darkfoto.App/Shell/DocumentRegistry.cs:1-3`, `DocumentAdoptionGuard.cs:1-2`, read 2026-10-08). `DocumentRegistryTests` uses only framework fakes (`FakeDocumentSurface`, `TrackingFrameSource` in `FW/tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs:19,137`) and holds 16 facts.
- **`FakeDocumentSurface.CloseAsync` counts and can fail:** `CloseCount++`, then `Task.FromException(CloseThrows)` when set (`FakeDocumentSurface.cs:127-134`).
- **The editor's tests reach the registry without a using:** `Darkraise.Imaging.Editor.Tests` is nested in `Darkraise.Imaging.Editor`, so its types resolve.
- **`CrashDump`'s try-methods are internal today** (`DF/src/Darkfoto.App/Diagnostics/CrashDump.cs:35,48,138,204,214`) and darkfoto's handlers call `TryWriteSelf` (`DiagnosticsBootstrap.cs:44`, `DiagnosticsService.cs:64`), hence the visibility change (spec §9, Critical). Core grants internals to `Darkraise.Tests` (`FW/src/Darkraise/Darkraise.csproj:18`).
- **Three darkfoto dump facts stay** because they launch `Darkfoto.App.exe` as the helper (`DF/tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs:14-15,265,286,415`); the framework has no executable that answers the helper switch.
- **`xUnit 2.9.3` has `Assert.Fail` and `TheoryData<T>`** (both since 2.5), which the ported tests use; `Darkraise.Tests` references `xunit 2.9.3` (`FW/tests/Darkraise.Tests/Darkraise.Tests.csproj:13`).
- **A new namespace `Darkraise.Diagnostics` shadows nothing:** `rg -n "namespace Darkraise.Diagnostics" FW/src` is empty (2026-10-08); `Darkraise.Imaging.Diagnostics` keeps resolving first inside `Darkraise.Imaging.*`.
- **unverified — Task 5 verifies it:** that `CrashDump`'s `LibraryImport`s and `Process` use compile without a new warning in core's `net10.0` (not `-windows`) target; darkfoto compiled the same file under `net10.0-windows`. A platform-compatibility warning (CA1416) is fixed in Task 5 with `[SupportedOSPlatform("windows")]` on the class, the attribute core's Windows-only code uses if any (`rg -n SupportedOSPlatform FW/src/Darkraise`).
- **unverified — Task 4 verifies it:** which darkfoto files need `using Darkraise.Imaging.Editor;` after the deletion; the compiler names them (CS0246), and the 37 files that mention either type include comments and files that already have the using.
- **The helper's usage text changes** from `Usage: Darkfoto.App --write-dump …` to `Usage: <application> --write-dump …`: only a person running the helper by hand sees it, and no remaining test asserts on it beyond `--write-dump` (`CompositionRootTests.cs:97`). Accepted.
- **Core generates XML documentation** (`FW/src/Darkraise/Darkraise.csproj:13-14`, suppressing only CS1591), so a documented member must document every parameter (CS1573); Task 5's `TryWriteSelf` does.
- **The computed Execution line is inline:** CLAUDE.md says plans run subagent-driven through `/next-phase`; no task here is heavy, and the owner may override the line.
- **Plan review round 1 scored coherence 13 and assumptions 13 (borderline):** both Important findings (core's CS1573 on `TryWriteSelf`, darkfoto's CS0104 window between Tasks 2 and 4) and all five Minor ones were applied; no finding was Critical and no score was 8 or below, so no second round ran.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled review=false lane=false` (2026-10-08).

## Task index

1. Branch and baseline
2. The document registry in the editor
3. The adoption guard in the editor
4. darkfoto uses the framework's registry and guard
5. The crash dump in core Darkraise
6. darkfoto uses the framework's crash dump
7. darkfoto drops the moved dump facts
8. Documentation and the modder spec's sentence
9. Checkpoint

---

### Task 1: Branch and baseline

**Files:**
- Create: `T/app-sequence.sh`, `T/baseline.md` (scratch, not committed)

**Interfaces:**
- Consumes: nothing
- Produces: `T/baseline.md` (Contracts), the branches of Global Constraints

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Check the trees and cut the branches**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
git -C "$FW" status --short; git -C "$DF" status --short -- src tests docs
git -C "$FW" switch -c feat/imaging-4-1-moves master
git -C "$DF" switch -c feat/imaging-4-1-moves main
git -C "$FW" log -1 --format='%h %s'; git -C "$DF" log -1 --format='%h %s'
```

Expected: both status commands print nothing (darkfoto's untracked `.superpowers/` folders are outside the paths listed); both branches are created. If either status prints anything, stop and report it to the owner; do not commit or discard someone else's change.

- [ ] **Step 2: Save the App sequence script**

Write `T/app-sequence.sh` with the exact content in Global Constraints, then `chmod +x C:/Users/Darkraise/AppData/Local/Temp/imaging-4-1/app-sequence.sh`.

- [ ] **Step 3: Run the baseline**

Run each as a background task watched with Monitor, one at a time, and record every summary line in `T/baseline.md` under a heading per suite:
1. `timeout 3900 bash tools/test.sh --timeout 3600` from `FW` (`Darkraise.Tests` total, passed, failed).
2. `timeout 1800 bash tools/test-imaging.sh --project editor` from `FW` (editor total and failed per shard, and the sum).
3. `timeout 7200 bash tools/test-imaging.sh` from `FW` (imaging).
4. The darkfoto build (Commands), then `bash T/app-sequence.sh` (every namespace's `total:` and `failed:`).
5. `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed|skipped):'`.
6. GuiVerify (`timeout 1800`), recording its pass count.
7. The six darkfoto gates, recording each exit code.
8. The modder build (Commands), recording its last line.

Also record the moved-fact counts before the move:

```bash
cd C:/Repositories/Personal/darkfoto
rg -c '\[Fact' tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
rg -c '\[Theory' tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
```

Expected: 16, 4, 18 facts and 1 theory. A suite that is not green at baseline is recorded as such; Task 9 compares against this file, not against zero.

- [ ] **Step 4: Clean up**

`dotnet build-server shutdown` in `FW` and `DF`; confirm no process you started is running. Nothing is committed in this task.

---

### Task 2: The document registry in the editor

**Files:**
- Create: `FW/src/Darkraise.Imaging.Editor/DocumentRegistry.cs`
- Create (moved copy): `FW/tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs` from `DF/tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `DocumentRegistry` (Contracts)

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Copy the tests and point them at the framework**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
cp "$DF/tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs" "$FW/tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs"
```

Then edit `FW/tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs`:
- delete the line `using Darkfoto.App.Shell;`;
- replace `namespace Darkfoto.App.Tests.Shell;` with `namespace Darkraise.Imaging.Editor.Tests;`;
- replace `// Only the active workspace renders (doc 12 §Document tabs). These are counters on the real` with `// Only the active workspace renders. These are counters on the real`;
- replace `/// Same fault-injection technique GhostDocumentTests.cs uses for the adoption guard: a real port` with `/// A real port`;
- replace `// Every CollectionChanged handler reads Active — ShellViewModel.OnWorkspacesChanged raises` and the next line `// HasOpenDocument and re-syncs the tab strip from it. Removing first and repointing after` with the single line `// Every CollectionChanged handler may read Active. Removing first and repointing after`.

- [ ] **Step 2: Build and see it fail**

Run the editor test build (Commands). Expected: `error CS0246: The type or namespace name 'DocumentRegistry' could not be found`.

- [ ] **Step 3: Write the registry**

Create `FW/src/Darkraise.Imaging.Editor/DocumentRegistry.cs`:

```csharp
using System.Collections.ObjectModel;
using Darkraise.Imaging.Editor.Canvas;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// A host's open documents as the editor sees them: their order, which one is active, and the only path that
/// closes them. A host with one document per tab gives each tab a registry holding that one document. It
/// deliberately holds no reference to the engine's DocumentManager: that type raises Changed(Opened) from inside
/// OpenAsync itself, so a registry that both subscribed and accepted an Add from the host's open path would
/// register every document twice. A host adds documents through <see cref="DocumentAdoptionGuard"/>.
/// </summary>
public sealed class DocumentRegistry : IEditorDocuments
{
    private readonly ObservableCollection<EditorDocument> _workspaces = [];
    private int _untitledCount;

    public DocumentRegistry() => Workspaces = new ReadOnlyObservableCollection<EditorDocument>(_workspaces);

    public ReadOnlyObservableCollection<EditorDocument> Workspaces { get; }
    public EditorDocument? Active { get; private set; }
    public event EventHandler? ActiveChanged;

    /// <summary>
    /// Monotonic across the session: a number is never reused after its document closes, so two live
    /// untitled documents can never share a title.
    /// </summary>
    public string NextUntitledTitle() => $"Untitled-{++_untitledCount}";

    /// <summary>
    /// Registers the workspace and activates it. This is what keeps a freshly opened document's frame
    /// source from staying suspended — <see cref="EditorDocument.EnsureFrames"/> suspends a source
    /// created while its workspace is inactive, and activation here happens before anything else can see
    /// the workspace.
    /// </summary>
    public void Add(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (_workspaces.Contains(workspace))
            return;
        _workspaces.Add(workspace);
        try
        {
            SetActive(workspace);
        }
        catch
        {
            // SetActive requires the workspace to already be registered (its own guard clause), so the
            // append above cannot be reordered after it. A throw here — e.g. the newly active
            // workspace's frame source failing to resume — must not leave a half-registered workspace
            // behind for the caller to carry around.
            _workspaces.Remove(workspace);
            throw;
        }
    }

    public void SetActive(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (!_workspaces.Contains(workspace))
            throw new InvalidOperationException("Workspace is not registered.");
        if (ReferenceEquals(Active, workspace))
            return;

        // Activate the incoming workspace BEFORE touching Active or deactivating the outgoing one: if
        // Activate() throws (e.g. its frame source fails to resume), Active must still name whichever
        // workspace was genuinely left active — either the untouched previous one, or null — never the
        // workspace whose activation failed. A host's tab strip depends on "Active is always a member of
        // Workspaces" holding even when a caller like Add rolls back a failed registration.
        workspace.Activate();
        Active?.Deactivate();
        Active = workspace;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Awaited before a workspace is disposed, by <see cref="CloseAsync"/> and by
    /// <see cref="BeforeCloseAllAsync"/>. Content-aware fill uses it to release its pinned revision
    /// before the engine closes the document, because a pin racing a close can spin forever.
    /// </summary>
    public Func<EditorDocument, Task>? BeforeClose { get; set; }

    /// <summary>Runs <see cref="BeforeClose"/> for every open workspace. A host's quit closes documents
    /// without <see cref="CloseAsync"/>, so its shutdown calls this first.</summary>
    public async Task BeforeCloseAllAsync()
    {
        if (BeforeClose is not { } hook)
            return;
        // Not resumed on the UI context: at quit this runs after the message loop has stopped, and a
        // continuation posted to it would never run.
        foreach (var workspace in _workspaces.ToList())
            await hook(workspace).ConfigureAwait(false);
    }

    /// <summary>
    /// Promotes a neighbour if the workspace was active, removes it, then closes its document. The
    /// registry owns document lifetime, so this is the only close path a host needs.
    /// </summary>
    public async Task CloseAsync(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var index = _workspaces.IndexOf(workspace);
        if (index < 0)
            return;

        // Repointed before the removal, never after: RemoveAt raises CollectionChanged synchronously
        // and every handler on it reads Active, so repointing afterwards publishes a window in which
        // Active names a workspace that is no longer in Workspaces — the exact state SetActive
        // rejects. The promoted neighbour is chosen and activated while it is still in the collection.
        var wasActive = ReferenceEquals(Active, workspace);
        if (wasActive)
        {
            Active = null;
            workspace.Deactivate();
            if (_workspaces.Count > 1)
            {
                // The tab that will slide into the closed one's slot, or the new last tab.
                var promoted = _workspaces[index + 1 < _workspaces.Count ? index + 1 : index - 1];
                Active = promoted;
                promoted.Activate();
            }
        }

        _workspaces.RemoveAt(index);
        if (wasActive)
            ActiveChanged?.Invoke(this, EventArgs.Empty);

        if (BeforeClose is { } hook)
            await hook(workspace).ConfigureAwait(true);
        await workspace.DisposeAsync().ConfigureAwait(true);
    }
}
```

- [ ] **Step 4: Run the tests**

Build the editor tests (Commands), then run `--filter-class Darkraise.Imaging.Editor.Tests.DocumentRegistryTests`. Expected: `total: 16`, `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/DocumentRegistry.cs tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs
git add src/Darkraise.Imaging.Editor/DocumentRegistry.cs tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs
git commit -m "feat(imaging): add the editor's document registry"
dotnet build-server shutdown
```

---

### Task 3: The adoption guard in the editor

**Files:**
- Create: `FW/src/Darkraise.Imaging.Editor/DocumentAdoptionGuard.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/DocumentAdoptionGuardTests.cs`

**Interfaces:**
- Consumes: `DocumentRegistry` (Contracts; named in a doc comment only)
- Produces: `DocumentAdoptionGuard` (Contracts)

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Imaging.Editor.Tests/DocumentAdoptionGuardTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class DocumentAdoptionGuardTests
{
    [Fact]
    public async Task ASuccessfulRegistrationReturnsTheDocumentAndClosesNothing()
    {
        var surface = new FakeDocumentSurface();
        var document = new EditorDocument(surface, "a.png", post: a => a());

        var registered = await DocumentAdoptionGuard.RegisterAsync(surface, () => document);

        Assert.Same(document, registered);
        Assert.Equal(0, surface.CloseCount);
    }

    [Fact]
    public async Task AThrowingRegistrationClosesTheDocumentOnceAndRethrows()
    {
        var surface = new FakeDocumentSurface();
        var failure = new InvalidOperationException("registration failed");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DocumentAdoptionGuard.RegisterAsync(surface, () => throw failure)
        );

        Assert.Same(failure, thrown);
        Assert.Equal(1, surface.CloseCount);
    }

    [Fact]
    public async Task AFailingCloseNeverReplacesTheOriginalException()
    {
        var surface = new FakeDocumentSurface { CloseThrows = new IOException("close failed") };
        var failure = new InvalidOperationException("registration failed");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DocumentAdoptionGuard.RegisterAsync(surface, () => throw failure)
        );

        Assert.Same(failure, thrown);
        Assert.Equal(1, surface.CloseCount);
    }
}
```

- [ ] **Step 2: Build and see it fail**

Run the editor test build. Expected: `error CS0103: The name 'DocumentAdoptionGuard' does not exist in the current context`.

- [ ] **Step 3: Write the guard**

Create `FW/src/Darkraise.Imaging.Editor/DocumentAdoptionGuard.cs`:

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Closes the ghost-document window. A host's open, paste and recovery paths each build an
/// <see cref="EditorDocument"/> around a document the engine has ALREADY adopted and only THEN hand it to the
/// <see cref="DocumentRegistry"/>. A throw anywhere in that gap — from the EditorDocument constructor or from
/// DocumentRegistry.Add itself — would leave the document engine-registered with nothing on screen referencing
/// it: invisible, unclosable, and still being snapshotted by the autosave scheduler. Every such path routes its
/// construct-and-register step through <see cref="RegisterAsync"/>, so a throw closes the document back out of the
/// engine before the caller ever sees it.
/// </summary>
public static class DocumentAdoptionGuard
{
    /// <param name="surface">
    /// The already-adopted document's handle. Its CloseAsync is the same close every other close path runs
    /// through, reached here without naming the engine's Document.
    /// </param>
    /// <param name="registerWorkspace">
    /// Builds the EditorDocument around <paramref name="surface"/> and hands it to the registry.
    /// Everything this does counts as inside the guarded window.
    /// </param>
    public static async Task<EditorDocument> RegisterAsync(IDocumentSurface surface, Func<EditorDocument> registerWorkspace)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(registerWorkspace);
        try
        {
            return registerWorkspace();
        }
        catch
        {
            try
            {
                await surface.CloseAsync().ConfigureAwait(true);
            }
            catch
            {
                // A cleanup failure must never replace the exception that caused it: swallow it and let the
                // original propagate from the bare `throw` below.
            }
            throw;
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Build, then `--filter-class Darkraise.Imaging.Editor.Tests.DocumentAdoptionGuardTests`. Expected: `total: 3`, `failed: 0`.

- [ ] **Step 5: Prove the close assertion can fail**

Comment out the line `await surface.CloseAsync().ConfigureAwait(true);` in the guard, rebuild, run the class: expected `failed: 2`. The file is not committed yet, so undo the edit by hand, rebuild and run again: `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/DocumentAdoptionGuard.cs tests/Darkraise.Imaging.Editor.Tests/DocumentAdoptionGuardTests.cs
git add src/Darkraise.Imaging.Editor/DocumentAdoptionGuard.cs tests/Darkraise.Imaging.Editor.Tests/DocumentAdoptionGuardTests.cs
git commit -m "feat(imaging): add the editor's adoption guard"
dotnet build-server shutdown
```

---

### Task 4: darkfoto uses the framework's registry and guard

**Files:**
- Delete: `DF/src/Darkfoto.App/Shell/DocumentRegistry.cs`, `DF/src/Darkfoto.App/Shell/DocumentAdoptionGuard.cs`, `DF/tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs`
- Modify: every darkfoto file the compiler names in Step 2 (add `using Darkraise.Imaging.Editor;`)

**Interfaces:**
- Consumes: `DocumentRegistry`, `DocumentAdoptionGuard` (Contracts)
- Produces: darkfoto after Task 4 (Contracts)

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Delete darkfoto's copies**

```bash
cd C:/Repositories/Personal/darkfoto
git rm -q src/Darkfoto.App/Shell/DocumentRegistry.cs src/Darkfoto.App/Shell/DocumentAdoptionGuard.cs tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs
```

- [ ] **Step 2: Build and add the using where the compiler asks**

Run the darkfoto build without the warning filter: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E "error CS(0246|0103|0104)" | awk '!s[$0]++'`. For each file named, add `using Darkraise.Imaging.Editor;` among its usings in alphabetical order: it sorts before every `using Darkraise.Imaging.Editor.<Sub>;` line. Repeat until the command prints nothing. No other edit is made.

- [ ] **Step 3: Build clean**

Run the darkfoto build with its warning filter (Commands). Expected: no output.

- [ ] **Step 4: Run the shell tests**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1800 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace Darkfoto.App.Tests.Shell 2>&1 | grep -aE '^\s+(total|failed):|^failed '
```

Expected: `failed: 0`, and `total:` equal to the baseline's `Darkfoto.App.Tests.Shell` total minus 16 (the moved registry facts).

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
CHANGED=$(git diff --name-only -- src tests | grep '\.cs$')
csharpier format $CHANGED
git add $CHANGED
git commit -m "refactor(shell): use the framework's registry" -- src/Darkfoto.App/Shell/DocumentRegistry.cs src/Darkfoto.App/Shell/DocumentAdoptionGuard.cs tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs $CHANGED
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: the last `grep -c` prints `0`.

---

### Task 5: The crash dump in core Darkraise

**Files:**
- Create: `FW/src/Darkraise/Diagnostics/CrashDump.cs`
- Test: `FW/tests/Darkraise.Tests/Diagnostics/CrashDumpRetryTests.cs`, `FW/tests/Darkraise.Tests/Diagnostics/CrashDumpTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `CrashDump` (Contracts)

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Tests/Diagnostics/CrashDumpRetryTests.cs`:

```csharp
using Darkraise.Diagnostics;
using Xunit;

namespace Darkraise.Tests.Diagnostics;

/// <summary>
/// <c>MiniDumpWriteDump</c> reports <c>ERROR_PARTIAL_COPY</c> when it could not read the whole
/// target, which for a live, busy process is a transient read window rather than a failure to dump.
/// These pin the retry policy itself, away from the native call it wraps.
/// </summary>
public class CrashDumpRetryTests
{
    private const int ErrorPartialCopy = 299;
    private const int ErrorAccessDenied = 5;

    /// <summary>An attempt sequence that reports each error in turn, then succeeds forever.</summary>
    private static Func<int> Attempts(List<int> calls, params int[] errors) =>
        () =>
        {
            var i = calls.Count;
            calls.Add(i);
            return i < errors.Length ? errors[i] : 0;
        };

    [Fact]
    public void ASucceedingAttemptIsNotRepeated()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls), out var lastError);

        Assert.True(ok);
        Assert.Equal(0, lastError);
        Assert.Single(calls);
    }

    [Fact]
    public void APartialCopyIsRetriedUntilAnAttemptSucceeds()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls, ErrorPartialCopy, ErrorPartialCopy), out var lastError);

        Assert.True(ok);
        Assert.Equal(0, lastError);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public void AnUnendingPartialCopyGivesUpAndReportsIt()
    {
        var calls = new List<int>();
        var alwaysPartial = () =>
        {
            calls.Add(calls.Count);
            return ErrorPartialCopy;
        };

        var ok = CrashDump.RetryOnPartialCopy(alwaysPartial, out var lastError);

        Assert.False(ok);
        Assert.Equal(ErrorPartialCopy, lastError);
        Assert.Equal(CrashDump.PartialCopyAttempts, calls.Count);
    }

    /// <summary>
    /// The narrowness is the point: retrying a permission or handle failure would only turn one
    /// honest error into five identical ones and delay the report of a dump that cannot be written.
    /// </summary>
    [Fact]
    public void AnyOtherErrorIsFinalOnTheFirstAttempt()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls, ErrorAccessDenied), out var lastError);

        Assert.False(ok);
        Assert.Equal(ErrorAccessDenied, lastError);
        Assert.Single(calls);
    }
}
```

Create `FW/tests/Darkraise.Tests/Diagnostics/CrashDumpTests.cs`:

```csharp
using System.Diagnostics;
using System.Globalization;
using Darkraise.Diagnostics;
using Xunit;

namespace Darkraise.Tests.Diagnostics;

public sealed class CrashDumpTests
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);

    private static void AssertIsMinidump(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 32, "A real minidump has header + directory + stream data.");
        Assert.Equal(0x504D444Du, BitConverter.ToUInt32(bytes, 0)); // MINIDUMP_HEADER.Signature
    }

    // cmd /c pause blocks on stdin, so the child stays alive and idle until the test kills it. A
    // separate live process is the only safe dump target: dumping the caller's own process wedges it.
    private static Process StartIdleChild()
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = "/c pause",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        Process child = Process.Start(psi)!;
        WaitUntilReady(child);
        return child;
    }

    // MiniDumpWriteDump fails with ERROR_PARTIAL_COPY against a process that has not finished loading,
    // and under full-suite CPU contention a just-started child can still be in the loader. `pause`
    // prints its prompt only once the child is up, so the first byte of its output is a readiness
    // signal. The timeout FAILS rather than proceeding: carrying on would restore the intermittent dump
    // failure while every test still reported green.
    private static void WaitUntilReady(Process child)
    {
        Task<int> firstByte = child.StandardOutput.ReadAsync(new char[1], 0, 1);
        if (firstByte.Wait(ReadyTimeout))
            return;

        // The abandoned read outlives StopChild's Dispose() and then faults against the disposed stream;
        // observe it so it cannot resurface as an unobserved task exception in some unrelated later test.
        _ = firstByte.ContinueWith(
            t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        StopChild(child);
        Assert.Fail(
            $"The idle child produced no output within {ReadyTimeout.TotalSeconds:F0}s, so it could not "
                + "be confirmed to have finished loading."
        );
    }

    private static void StopChild(Process child)
    {
        if (!child.HasExited)
            child.Kill(entireProcessTree: true);
        child.WaitForExit();
        child.Dispose();
    }

    private static string TempDump(string prefix) => Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}.dmp");

    [Fact]
    public void WriteFor_AnotherLiveProcess_ProducesARealMinidump()
    {
        var path = TempDump("other");
        Process child = StartIdleChild();
        try
        {
            bool ok = CrashDump.TryWriteFor(child.Id, path, DumpKind.Normal, out int lastError);
            Assert.True(ok, $"MiniDumpWriteDump failed for pid {child.Id} with Win32 error {lastError}");
            AssertIsMinidump(path);
        }
        finally
        {
            StopChild(child);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void WriteFor_AnExitedProcess_FailsAndLeavesNoPhantomFile()
    {
        var path = TempDump("dead");
        Process child = StartIdleChild();
        int pid = child.Id;
        StopChild(child);

        Assert.False(CrashDump.WriteFor(pid, path));
        Assert.False(File.Exists(path));
    }

    // MiniDumpWriteDump against the caller's OWN process can wedge it with every thread suspended. If an
    // in-process fallback is ever reintroduced, a helper path that cannot exist would still produce a dump.
    [Fact]
    public void WriteSelf_WithAnAbsentHelper_FailsRatherThanDumpingInProcess()
    {
        var path = TempDump("self");
        var absent = Path.Combine(Path.GetTempPath(), $"absent_{Guid.NewGuid():N}.exe");

        Assert.False(CrashDump.TryWriteSelf(path, DumpKind.Normal, out int lastError, absent));
        Assert.Equal(2, lastError);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void WriteSelf_WhenTheHelperExitsNonZero_FailsAndLeavesNoPhantomFile()
    {
        // whoami.exe launches happily and rejects these arguments with exit code 1. Success is decided by
        // the helper's exit code, not by the helper merely having started.
        var path = TempDump("self");
        string notAHelper = Path.Combine(Environment.SystemDirectory, "whoami.exe");

        Assert.False(CrashDump.WriteSelf(path, DumpKind.Normal, notAHelper));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TryRunHelper_IgnoresAnyOtherArguments()
    {
        var output = new StringWriter();

        Assert.False(CrashDump.TryRunHelper(["--verify-smoke"], output, out int exitCode));
        Assert.False(CrashDump.TryRunHelper([], output, out exitCode));
        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public void TryRunHelper_ForADeadProcess_ReportsAFailedWriteAndLeavesNoPhantomFile()
    {
        var path = TempDump("helper");
        var output = new StringWriter();
        Process child = StartIdleChild();
        int pid = child.Id;
        StopChild(child);

        Assert.True(
            CrashDump.TryRunHelper(
                [CrashDump.HelperSwitch, pid.ToString(CultureInfo.InvariantCulture), path],
                output,
                out int exitCode
            )
        );
        Assert.Equal(3, exitCode);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TryRunHelper_WritesAMinidumpForTheGivenProcess()
    {
        var path = TempDump("helper");
        var output = new StringWriter();
        Process child = StartIdleChild();
        try
        {
            Assert.True(
                CrashDump.TryRunHelper(
                    [CrashDump.HelperSwitch, child.Id.ToString(CultureInfo.InvariantCulture), path],
                    output,
                    out int exitCode
                )
            );
            Assert.True(exitCode == 0, $"exit {exitCode}; helper said: {output}");
            AssertIsMinidump(path);
        }
        finally
        {
            StopChild(child);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("1234", null)]
    [InlineData("not-a-pid", "out.dmp")]
    public void TryRunHelper_WithUnusableArguments_ReportsUsage(string? pid, string? path)
    {
        var output = new StringWriter();
        List<string> args = [CrashDump.HelperSwitch];
        if (pid is not null)
            args.Add(pid);
        if (path is not null)
            args.Add(path);

        Assert.True(CrashDump.TryRunHelper([.. args], output, out int exitCode));
        Assert.Equal(2, exitCode);
        Assert.Contains(CrashDump.HelperSwitch, output.ToString(), StringComparison.Ordinal);
    }
}
```

- [ ] **Step 2: Run and see it fail**

`timeout 1000 bash tools/test.sh --timeout 900 Darkraise.Tests.Diagnostics` from `FW`. Expected: a build failure, `error CS0234: The type or namespace name 'Diagnostics' does not exist in the namespace 'Darkraise'`.

- [ ] **Step 3: Write the crash dump**

Create `FW/src/Darkraise/Diagnostics/CrashDump.cs`:

```csharp
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Diagnostics;

public enum DumpKind
{
    Normal = 0x0,
    WithDataSegs = 0x1,
}

/// <summary>
/// Local minidumps of this process or another one. A self-dump launches a helper copy of the executable,
/// which answers <see cref="HelperSwitch"/> through <see cref="TryRunHelper"/> before any other startup work.
/// </summary>
public static partial class CrashDump
{
    /// <summary>The switch the dump helper answers to. A host's <c>Main</c> calls <see cref="TryRunHelper"/>
    /// first, so a helper launch never touches the host's shell, engine or crash handlers.</summary>
    public const string HelperSwitch = "--write-dump";

    // dbghelp suspends every thread of the process it is dumping. When that process is the caller's
    // own, a suspended thread can already hold a process-wide lock dbghelp then needs, and the call
    // never returns -- with every thread suspended there is nothing left running to time it out.
    // Measured: an in-process implementation wedged 6 of 20 runs. A self-dump is therefore delegated
    // to a second copy of this executable, which dumps its parent from outside.
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(30);

    private const int ErrorFileNotFound = 2;
    private const int WaitTimeout = 258;

    private static volatile string? _lastHelperDiagnostic;

    /// <summary>
    /// Whatever the dump helper printed when it last failed, or <c>null</c> after a success. The
    /// helper reports the Win32 error behind a failed <c>MiniDumpWriteDump</c>, and the exit code
    /// alone cannot carry it. Diagnostic only — never part of the success contract.
    /// </summary>
    public static string? LastHelperDiagnostic => _lastHelperDiagnostic;

    // Local-only minidump; never uploaded.
    public static bool WriteSelf(string path, DumpKind kind = DumpKind.Normal, string? helperExePath = null) =>
        TryWriteSelf(path, kind, out _, helperExePath);

    /// <param name="path">Where the dump is written; its folder is created if needed.</param>
    /// <param name="kind">How much of the process the dump carries.</param>
    /// <param name="lastError">0 on success; otherwise the Win32 error, the helper's exit code, or 258 when the
    /// helper timed out.</param>
    /// <param name="helperExePath">The executable to run as the dump helper. Defaults to this
    /// process's own executable, which is what a shipped application wants; a host whose entry point
    /// does not answer <see cref="HelperSwitch"/> (a test runner, for one) must name a real helper instead.</param>
    public static bool TryWriteSelf(string path, DumpKind kind, out int lastError, string? helperExePath = null)
    {
        lastError = 0;
        string helper = helperExePath ?? Environment.ProcessPath ?? string.Empty;
        if (helper.Length == 0 || !File.Exists(helper))
        {
            lastError = ErrorFileNotFound;
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var startInfo = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // The helper prints the Win32 error behind a failed MiniDumpWriteDump. Without capturing
            // it, a failed dump reports only the helper's exit code, which says "the dump failed" and
            // nothing about why.
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(HelperSwitch);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add(kind.ToString());

        bool ok = false;
        try
        {
            using Process? helperProcess = Process.Start(startInfo);
            if (helperProcess is null)
            {
                lastError = ErrorFileNotFound;
            }
            else
            {
                // Read both pipes before waiting: a helper that filled one and blocked on the write
                // would never exit, and the 30 s bound would look like a hung dump rather than a
                // deadlocked pipe.
                Task<string> stdout = helperProcess.StandardOutput.ReadToEndAsync();
                Task<string> stderr = helperProcess.StandardError.ReadToEndAsync();

                if (!helperProcess.WaitForExit(HelperTimeout))
                {
                    // The bound is enforceable only because the dump runs outside this process:
                    // killing a wedged helper leaves this process running, where an in-process dump
                    // would have taken every thread down with it.
                    helperProcess.Kill(entireProcessTree: true);
                    lastError = WaitTimeout;
                }
                else
                {
                    ok = helperProcess.ExitCode == 0;
                    lastError = ok ? 0 : helperProcess.ExitCode;
                    _lastHelperDiagnostic =
                        ok ? null
                        : ($"{stdout.Result}{stderr.Result}").Trim() is { Length: > 0 } detail ? detail
                        : null;
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            lastError = Marshal.GetLastPInvokeError();
        }

        if (!ok && File.Exists(path))
        {
            File.Delete(path);
        }
        return ok;
    }

    /// <summary>Writes a minidump of another live process. This is the only safe direction: a
    /// process may always be dumped from outside, never from within.</summary>
    public static bool WriteFor(int processId, string path, DumpKind kind = DumpKind.Normal) =>
        TryWriteFor(processId, path, kind, out _);

    // FileMode.Create truncates a stub into place before the native call, so a failed dump would
    // otherwise leave a 0-byte phantom .dmp behind; it is deleted on failure. lastError carries the
    // Win32 error (SetLastError is set) so a failed dump is diagnosable instead of a silent false.
    public static bool TryWriteFor(int processId, string path, DumpKind kind, out int lastError)
    {
        lastError = 0;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        bool ok = false;
        using (SafeProcessHandle target = OpenProcess(ProcessQueryInformation | ProcessVmRead, bInheritHandle: false, processId))
        {
            if (target.IsInvalid)
            {
                lastError = Marshal.GetLastPInvokeError();
            }
            else
            {
                ok = RetryOnPartialCopy(() => WriteOnce(target, processId, path, kind), out lastError);
            }
        }

        if (!ok && File.Exists(path))
            File.Delete(path);
        return ok;
    }

    /// <summary>
    /// Answers a helper launch: when <paramref name="args"/> starts with <see cref="HelperSwitch"/>, parses
    /// <c>&lt;pid&gt; &lt;path&gt; [Normal|WithDataSegs]</c>, writes that process's dump and returns true with
    /// <paramref name="exitCode"/> 2 for unusable arguments, 3 for a failed write and 0 for a written dump.
    /// Returns false, writing nothing, for any other arguments.
    /// </summary>
    public static bool TryRunHelper(string[] args, TextWriter output, out int exitCode)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        exitCode = 0;
        if (args.Length == 0 || args[0] != HelperSwitch)
            return false;

        if (args.Length < 3 || !int.TryParse(args[1], CultureInfo.InvariantCulture, out int pid))
        {
            output.WriteLine($"Usage: <application> {HelperSwitch} <pid> <path> [Normal|WithDataSegs]");
            exitCode = 2;
            return true;
        }

        DumpKind kind = args.Length > 3 && Enum.TryParse(args[3], out DumpKind parsed) ? parsed : DumpKind.Normal;
        if (!TryWriteFor(pid, args[2], kind, out int lastError))
        {
            output.WriteLine($"Minidump write failed (Win32 error {lastError}).");
            exitCode = 3;
        }
        return true;
    }

    /// <summary>One <c>MiniDumpWriteDump</c> attempt: 0 on success, else the Win32 error behind it.
    /// <see cref="FileMode.Create"/> truncates, so a retry overwrites the partial file rather than
    /// appending to it.</summary>
    private static int WriteOnce(SafeProcessHandle target, int processId, string path, DumpKind kind)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        return MiniDumpWriteDump(
            target.DangerousGetHandle(),
            (uint)processId,
            fs.SafeFileHandle,
            (int)kind,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero
        )
            ? 0
            : Marshal.GetLastPInvokeError();
    }

    // Win32 299. MiniDumpWriteDump reports it when it could not read the whole target, which against
    // a live, busy process is a transient read window rather than a process that cannot be dumped:
    // dotnet-dump collect retries the same call up to five times on this error alone
    // (dotnet/diagnostics#3829). The bounded retry reduces how often this error reaches a caller but
    // does not eliminate it.
    private const int ErrorPartialCopy = 299;

    internal const int PartialCopyAttempts = 5;

    /// <summary>
    /// Runs <paramref name="attempt"/> until it succeeds or has failed
    /// <see cref="PartialCopyAttempts"/> times with <c>ERROR_PARTIAL_COPY</c>. Any other error is
    /// final on the first attempt: retrying a permission or handle failure would turn one honest
    /// error into five identical ones and delay reporting a dump that genuinely cannot be written.
    /// No delay between attempts — the contended read window this covers is the target's, and a
    /// sleep on a crash path buys nothing while the process is already dying.
    /// </summary>
    internal static bool RetryOnPartialCopy(Func<int> attempt, out int lastError)
    {
        lastError = 0;
        for (var i = 0; i < PartialCopyAttempts; i++)
        {
            lastError = attempt();
            if (lastError == 0)
                return true;
            if (lastError != ErrorPartialCopy)
                return false;
        }
        return false;
    }

    // winnt.h: PROCESS_QUERY_INFORMATION 0x0400, PROCESS_VM_READ 0x0010 -- the pair MiniDumpWriteDump
    // documents as the minimum for a target handle.
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId
    );

    [LibraryImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MiniDumpWriteDump(
        IntPtr hProcess,
        uint processId,
        SafeFileHandle hFile,
        int dumpType,
        IntPtr exceptionParam,
        IntPtr userStreamParam,
        IntPtr callbackParam
    );
}
```

- [ ] **Step 4: Build core and check it adds no warning**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build src/Darkraise/Darkraise.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -E "Diagnostics[\\/]CrashDump" | awk '!s[$0]++'
```

Expected: no output. If a `CA1416` line appears, add `using System.Runtime.Versioning;` and `[SupportedOSPlatform("windows")]` above both `public enum DumpKind` and `public static partial class CrashDump`, and run again.

- [ ] **Step 5: Run the tests**

`timeout 1000 bash tools/test.sh --timeout 900 Darkraise.Tests.Diagnostics` from `FW`. Expected: 14 tests, 0 failed (4 retry facts, 7 dump facts, 3 theory rows).

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise/Diagnostics/CrashDump.cs tests/Darkraise.Tests/Diagnostics/CrashDumpRetryTests.cs tests/Darkraise.Tests/Diagnostics/CrashDumpTests.cs
git add src/Darkraise/Diagnostics/CrashDump.cs tests/Darkraise.Tests/Diagnostics/CrashDumpRetryTests.cs tests/Darkraise.Tests/Diagnostics/CrashDumpTests.cs
git commit -m "feat(diagnostics): add the out-of-process crash dump"
dotnet build-server shutdown
```

---

### Task 6: darkfoto uses the framework's crash dump

**Files:**
- Delete: `DF/src/Darkfoto.App/Diagnostics/CrashDump.cs`, `DF/tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs`
- Modify: `DF/src/Darkfoto.App/Program.cs`, `DF/tests/Darkfoto.App.Tests/Shell/CompositionRootTests.cs:94`, and every file the compiler names in Step 3 (add `using Darkraise.Diagnostics;`)

**Interfaces:**
- Consumes: `CrashDump` (Contracts)
- Produces: darkfoto after Task 6 (Contracts)

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Delete darkfoto's copies**

```bash
cd C:/Repositories/Personal/darkfoto
git rm -q src/Darkfoto.App/Diagnostics/CrashDump.cs tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs
```

- [ ] **Step 2: Answer the helper switch through the framework**

In `DF/src/Darkfoto.App/Program.cs`: replace the block

```csharp
        if (args.Length > 0 && args[0] == CrashDump.HelperSwitch)
        {
            return WriteDump(args, stdout);
        }
```

with

```csharp
        if (CrashDump.TryRunHelper(args, stdout, out int dumpExitCode))
        {
            return dumpExitCode;
        }
```

delete the whole `WriteDump` method with its `// --write-dump <pid> <path> [Normal|WithDataSegs]` comment, delete `using System.Globalization;`, and add `using Darkraise.Diagnostics;` after `using Darkfoto.App.Shell;`. In `DF/tests/Darkfoto.App.Tests/Shell/CompositionRootTests.cs`, replace `Darkfoto.App.Diagnostics.CrashDump.HelperSwitch` with `Darkraise.Diagnostics.CrashDump.HelperSwitch`.

- [ ] **Step 3: Build and add the using where the compiler asks**

`timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E "error CS(0246|0103)" | awk '!s[$0]++'` from `DF`. For each file named for `CrashDump` or `DumpKind`, add `using Darkraise.Diagnostics;` among its usings in alphabetical order. Repeat until it prints nothing. Expected files: `src/Darkfoto.App/Diagnostics/DiagnosticsBootstrap.cs`, `src/Darkfoto.App/Services/DiagnosticsService.cs`, `tests/Darkfoto.App.Tests/SmokeArgsTests.cs`, `tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs`, and any other the compiler names.

- [ ] **Step 4: Build clean and run the affected tests**

Run the darkfoto build with its warning filter (Commands): no output. Then:

```bash
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $EXE --filter-namespace Darkfoto.App.Tests.Diagnostics 2>&1 | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.SmokeArgsTests 2>&1 | grep -aE '^\s+(total|failed):'
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.Shell.CompositionRootTests 2>&1 | grep -aE '^\s+(total|failed):'
```

Expected: `failed: 0` in each; the Diagnostics namespace total is the baseline's minus 4 (the retry facts).

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
CHANGED=$(git diff --name-only -- src tests | grep '\.cs$')
csharpier format $CHANGED
git add $CHANGED
git commit -m "refactor(diagnostics): use the framework's dump" -- src/Darkfoto.App/Diagnostics/CrashDump.cs tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs $CHANGED
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 7: darkfoto drops the moved dump facts

**Files:**
- Modify: `DF/tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs`

**Interfaces:**
- Consumes: darkfoto after Task 6 (Contracts)
- Produces: nothing

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Remove the moved facts and their helpers**

In `DF/tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs` delete these members whole, with their attributes and leading comments:
`CrashDump_WriteFor_AnotherLiveProcess_ProducesRealMinidump`, `CrashDump_WriteFor_AnExitedProcess_FailsAndLeavesNoPhantomFile`, `CrashDump_WriteSelf_WithAnAbsentHelper_FailsRatherThanDumpingInProcess`, `CrashDump_WriteSelf_WhenTheHelperExitsNonZero_FailsAndLeavesNoPhantomFile`, `SmokeRunner_WriteDump_ForADeadProcess_ReturnsFailure_AndLeavesNoPhantomFile`, `SmokeRunner_WriteDump_WritesAMinidumpForTheGivenProcess`, `SmokeRunner_WriteDump_WithUnusableArguments_ReturnsNonZero` (its `[Theory]` and three `[InlineData]`), and the helpers `StartIdleChild`, `WaitUntilReady`, `StopChild` and the field `ReadyTimeout` with their comments. Keep `AppHelperExe`, `AssertIsMinidump`, the two `CrashDump_WriteSelf_*Minidump*` facts that pass `AppHelperExe()`, every `RotatingLog_*` fact and every `DiagnosticsBootstrap_*` fact. Then delete each `using` no remaining line uses: `System.Diagnostics` (the `Process` helpers are gone), and `System.Globalization` and `System.Text` if unused.

- [ ] **Step 2: Count and run**

```bash
cd C:/Repositories/Personal/darkfoto
rg -c '\[Fact' tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs; rg -c '\[Theory' tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
```

Expected: `12` facts and no theory line (`rg -c` prints nothing for zero). Build with the warning filter (no output), then `--filter-class Darkfoto.App.Tests.Diagnostics.DiagnosticsTests`: `total: 12`, `failed: 0`.

- [ ] **Step 3: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
git commit -m "test(diagnostics): drop facts the framework holds" -- tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 8: Documentation and the modder spec's sentence

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/README.md`, `FW/src/Darkraise/README.md`, `FW/CHANGELOG.md`, `FW/CLAUDE.md`
- Modify (modder repository, its own branch): `MD/docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`

**Interfaces:**
- Consumes: `DocumentRegistry`, `DocumentAdoptionGuard`, `CrashDump` (Contracts)
- Produces: nothing

**Items:** 1, 4

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Editor README**

In `FW/src/Darkraise.Imaging.Editor/README.md`, insert this section immediately before the line `## A host's own file formats`:

```markdown
## The open documents

`DocumentRegistry` is a ready `IEditorDocuments`: it keeps the order of a host's open documents, which one is
active (activating the new one before deactivating the old, so `Active` is always one of `Workspaces`), numbers
untitled documents (`NextUntitledTitle`), and closes them (`CloseAsync`, after an optional `BeforeClose` hook). A
host with one document per tab gives each tab a registry holding that one document. Add a document through
`DocumentAdoptionGuard.RegisterAsync(surface, () => { var doc = new EditorDocument(...); registry.Add(doc); return doc; })`:
if building or registering the `EditorDocument` throws, the guard closes the already-adopted document out of the
engine and rethrows the original exception, so no document is left open with nothing on screen.

```

- [ ] **Step 2: Core README**

In `FW/src/Darkraise/README.md`, insert this row after the `| Logging | … |` row of the "What's inside" table:

```markdown
| Diagnostics | `CrashDump` — local minidumps of this process (through a helper copy of the executable, answered by `TryRunHelper` in `Main`) or of another process |
```

- [ ] **Step 3: CHANGELOG**

In `FW/CHANGELOG.md`, append to the `### Added` list under `## [Unreleased]`, after its last bullet:

```markdown
- `Darkraise.Imaging.Editor`: `DocumentRegistry`, a ready `IEditorDocuments` with ordered documents, an
  always-registered active document, untitled numbering and one close path, and `DocumentAdoptionGuard`,
  which closes an adopted document back out of the engine when registering it throws. Moved from darkfoto.
- `Darkraise.Diagnostics.CrashDump`: local minidumps of this process through a helper copy of the
  executable (`TryWriteSelf`, `TryRunHelper` for the helper's own `Main`) or of another process
  (`TryWriteFor`), retrying `ERROR_PARTIAL_COPY`. Moved from darkfoto.
```

- [ ] **Step 4: CLAUDE.md**

In `FW/CLAUDE.md`, under `### Core Library (\`Darkraise\`)`, insert after the `- **Logging/** - …` line:

```markdown
- **Diagnostics/** - `CrashDump` (local minidumps: a self-dump runs a helper copy of the executable, which answers `CrashDump.HelperSwitch` through `TryRunHelper` first thing in `Main`; `TryWriteFor` dumps another process), `DumpKind`.
```

- [ ] **Step 5: Commit the framework docs**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor/README.md src/Darkraise/README.md CHANGELOG.md CLAUDE.md
git commit -m "docs: document the registry and the crash dump"
```

- [ ] **Step 6: The modder spec's sentence, on a modder docs branch**

```bash
MD=C:/Repositories/Personal/darkraise-modder
git -C "$MD" status --short
git -C "$MD" switch -c docs/imaging-4-1-registry master
```

Expected: the status prints nothing. In `MD/docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`, replace the text `in a one-document \`IEditorDocuments\` owned by the tab;` with `in a \`DocumentRegistry\` owned by the tab, holding its one document;` (one occurrence, in item 3 under `## 9. Phase 3b`). Then:

```bash
git -C "$MD" add docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md
git -C "$MD" commit -m "docs(imaging): name the framework's registry"
git -C "$MD" switch master
```

The branch stays for the owner's "merge it"; Task 9 reports it.

---

### Task 9: Checkpoint

**Files:**
- Create: `FW/docs/superpowers/notes/2026-10-08-imaging-4-1-checkpoint.md`
- Modify: `FW/docs/superpowers/registers/2026-10-08-imaging-step4.md` (rows 1 and 4)

**Interfaces:**
- Consumes: `T/baseline.md` and every earlier task (Contracts)
- Produces: the checkpoint note (Contracts)

**Items:** 1, 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Run every suite and gate again**

Run Task 1 Step 3's eight items again, the same way, and record each result beside its baseline in a table.

Expected against the baseline: `Darkraise.Tests` total +14, failed unchanged; editor total +19 (16 registry facts, 3 guard facts), failed unchanged; imaging unchanged; App sequence total −16 (Shell) and −13 (Diagnostics: 4 retry facts, 4 dump facts, 2 helper facts, 3 theory rows), failed unchanged; Verification unchanged; GuiVerify and the six gates as at baseline; the modder builds.

- [ ] **Step 2: Count the moved facts**

```bash
cd C:/Repositories/Personal/darkraise-framework
rg -c '\[Fact' tests/Darkraise.Imaging.Editor.Tests/DocumentRegistryTests.cs tests/Darkraise.Imaging.Editor.Tests/DocumentAdoptionGuardTests.cs tests/Darkraise.Tests/Diagnostics/CrashDumpRetryTests.cs tests/Darkraise.Tests/Diagnostics/CrashDumpTests.cs
cd C:/Repositories/Personal/darkfoto
rg -c '\[Fact' tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs
```

Expected: 16, 3, 4, 7 and 12. Every one of Task 1's 16 + 4 + 18 facts and 1 theory is accounted for: 16 registry and 4 retry facts moved; of the 18 diagnostics facts, 4 dump facts and 2 helper facts moved (the helper facts as `TryRunHelper_*`), 12 stayed; the theory moved; `TryRunHelper_IgnoresAnyOtherArguments` and the 3 guard facts are new.

- [ ] **Step 3: Confirm nothing else moved**

```bash
cd C:/Repositories/Personal/darkraise-framework
git diff --stat master -- src/Darkraise.Win32UI src/Darkraise.Imaging
```

Expected: no output (4-1 changes only `src/Darkraise/Diagnostics` and `src/Darkraise.Imaging.Editor`).

- [ ] **Step 4: Write the checkpoint note**

Create `FW/docs/superpowers/notes/2026-10-08-imaging-4-1-checkpoint.md` with: a title; the branches and their heads in all three repositories (`git log -1 --format=%h` of `feat/imaging-4-1-moves` in `FW` and `DF`, and `docs/imaging-4-1-registry` in `MD`); the baseline-versus-now table of Step 1; the fact accounting of Step 2; any finding, each with its evidence; and the line "Merge order on the owner's 'merge it': framework first, then darkfoto; the modder docs branch independently."

- [ ] **Step 5: Close the register rows**

```bash
cd C:/Repositories/Personal/darkraise-framework
R=docs/superpowers/registers/2026-10-08-imaging-step4.md; S=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts
bash $S/register set $R 1 done --note "4-1: DocumentRegistry and DocumentAdoptionGuard in Darkraise.Imaging.Editor; darkfoto uses them; see notes/2026-10-08-imaging-4-1-checkpoint.md"
bash $S/register set $R 4 done --note "4-1: Darkraise.Diagnostics.CrashDump with TryRunHelper; darkfoto uses it; see notes/2026-10-08-imaging-4-1-checkpoint.md"
bash $S/register check $R
```

Expected: `register: 0 errors`. If Step 1 found a regression the plan caused, leave the row at `planned` and record the finding instead.

- [ ] **Step 6: Commit and clean up**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -f docs/superpowers/notes/2026-10-08-imaging-4-1-checkpoint.md docs/superpowers/registers/2026-10-08-imaging-step4.md
git commit -m "docs(imaging): record the 4-1 checkpoint"
dotnet build-server shutdown
```

Then confirm no process you started is running (`pwsh -NoProfile -File tools/orphans.ps1` in `FW` lists none of yours).
