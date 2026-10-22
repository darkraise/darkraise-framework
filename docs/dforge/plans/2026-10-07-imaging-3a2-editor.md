# Imaging Phase 3a-2 — The Editor Seams for a Second Host, and the Framework's Open Items Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give `Darkraise.Imaging.Editor` several workspaces per session, a way to hide Develop, and its own menus, with nothing a darkfoto user can see changed; then close every open framework-side and darkfoto-side row of the imaging programme register, so only the owner's rows and the modder hand-off remain.

**Architecture:** Spec §3.3 to §3.5 (Part A of the modder-adoption design), the second of its two Part A plans, followed by the register's open rows (owner's decision 2026-10-07: one combined plan, darkfoto follow-ups, the reopened deferred rows 9, 10 and 43, and the CI fix of row 19). Task 1 takes the baseline and Task 2 pins darkfoto's whole menu bar before anything moves. Tasks 3 to 10 move the tool selection to the session, give each workspace its own document registry, dispatcher and status (staged: forwarders, callers, the move, the removal) and prove two workspaces on one session stay apart; Tasks 11 to 13 add `ShowDevelop`. Tasks 14 to 16 move the menus into the editor and make darkfoto splice them. Tasks 17 to 28 close the framework rows, Tasks 29 to 34 the darkfoto rows, Task 35 the CI row, Task 36 documents the API and Task 37 is the checkpoint against Task 1's baseline.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Imaging, Darkraise.Imaging.Editor over Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT (`IsAotCompatible`), csharpier 1.2.6 at width 130, PowerShell 7, Git Bash, GitHub Actions (`windows-latest`).

**Spec:** `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md` — read §1.3, §1.4, §2 (D-MA9, D-MA11, D-MA12), §3.3 to §3.5, §5, §6 and §7 before any of Tasks 3 to 16; the register `docs/superpowers/registers/2026-10-05-imaging-programme.md` holds each follow-up row's full text.

**Execution:** inline — `claude --model sonnet --effort high` — six tasks are heavy (Tasks 3, 4, 5, 8 and 16 total 5; Task 20 carries risk 3) and are delegated; the other thirty-one are self-implemented, the highest of them totalling 4.

**Program:** docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md — sub-project 2 of 3 — next: Part B, the modder adopts the editor (phases 3b and 3c, planned in the darkraise-modder repository)

**Plan review:** 2026-10-07 — dr-superpowers:judge-opus — executability 14 / coherence 12 / coverage 16 / assumptions 14 (round 1; every Important and Minor finding applied)

## Global Constraints

- **Repositories and branches.** Framework: `C:/Repositories/Personal/darkraise-framework` (`FW` below), a new branch `feat/imaging-3a2` cut from `master` (`55fe13a4` or later). darkfoto: `C:/Repositories/Personal/darkfoto` (`DF` below), a new branch `feat/imaging-3a2` cut from `main` (`db72bad4`), in place, never a worktree: darkfoto builds against the framework's working tree through `DarkraisePath`, so a worktree of either repository silently builds against the wrong framework. Every command names the repository it runs in. New files under `FW/docs/superpowers/` are git-ignored and need `git add -f`.
- **Local commits only; the owner pushes and merges.** One conventional commit per task and repository (subject ≤ 50 characters, imperative, no period). Nothing is pushed or merged.
- **darkfoto commits name their paths.** darkfoto's index holds staged deletions under `.claude/agents/` that are never to be committed: commit with `git -C "$DF" commit -m "…" -- <paths>`, never `git commit -a` and never a bare `git commit` after `git add`. After each darkfoto commit, `git -C "$DF" show --stat HEAD | grep -c '\.claude/'` prints `0`.
- **The Part A rule (spec, Part A preamble):** no change under `FW/src/Darkraise` or `FW/src/Darkraise.Win32UI`. A task that needs one stops and asks. Task 37 proves it with `git -C "$FW" diff --stat master -- src/Darkraise src/Darkraise.Win32UI` printing nothing.
- **darkfoto must build after every task that changes a public framework type** (Tasks 3 to 9, 11 to 14, 16, 22 and 26): `timeout 1500 dotnet build "$DF/darkfoto.sln" -c Release -v q -nologo`, with the warning filter of the Commands bullet printing nothing. A task whose framework change breaks darkfoto fixes darkfoto in the same task.
- **Behaviour in darkfoto is unchanged** (spec §4): nothing opens, paints, saves, exports or responds to a key differently, and the menu tree is identical (Task 2's snapshot holds at every later task).
- **Warnings.** Every touched project sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended`: zero new warnings. `Darkraise.Imaging` and `Darkraise.Imaging.Editor` keep `IsAotCompatible`; no reflection-based serialization, no dynamic code. The framework's `Darkraise`, `Darkraise.Win32UI` and `Darkraise.WpfEx` print pre-existing warnings: ignore warning lines under those three source trees only.
- **Formatting:** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`, which has no tool manifest and silently does nothing), width 130 from `.csharpierrc` in both repositories. Run it on every C# file a task touches before the task's commit.
- **Tests never create a real window handle** (CLAUDE.md). Editor tests use `EditorTestHost` (test doubles, an unrealized `Window`); darkfoto tests use `ShellFixture` or an unrealized `Window`. Only GuiVerify opens a window, and only when a step says to run it.
- **Commands** (Release; one suite at a time; explicit timeouts; never a watch mode; kill only processes you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`):
  - Framework builds: `timeout 1200 dotnet build <project> -c Release -v q -nologo` from `FW`. Imaging tests project: `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`; editor tests project: `tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj` (building it builds the editor, the testing library and the engine).
  - Suite executables: `FW/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe` (imaging) and `FW/tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe` (editor). One class: `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact). **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: one kind per call, and read the `total:` line. Read results with `| grep -aE '^\s+(total|failed|skipped):|^failed '`.
  - Whole suites, each as a background task watched with the Monitor tool, never a sleep loop: `timeout 3900 bash tools/test.sh --timeout 3600` (`Darkraise.Tests`), `timeout 7200 bash tools/test-imaging.sh` (imaging, one namespace shard per process), `timeout 1800 bash tools/test-imaging.sh --project editor` (editor). Both scripts shut the build server down themselves.
  - darkfoto build: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'` from `DF`; it must print nothing. App suite: `bash T/app-sequence.sh` (below), never one process. Native suite: `DF/tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`; Verification suite: `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`; App executable: `DF/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`; GuiVerify: `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` (opens a real window; needs the desktop and nothing else running; timeout 1800 s); dfverify: `DF/tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe`; gates: `pwsh build/verify-format.ps1`, `verify-register.ps1`, `verify-licenses.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1`, `verify-aot.ps1` (timeout 1800 s each) from `DF`.
  - After any `dotnet build` or test run: `dotnet build-server shutdown` in the repository you built, then confirm no `testhost`, `Darkraise.Imaging*.Tests`, `Darkfoto.*` or `dfverify` process you started is still running.
- **Scratch files** the plan supplies live under `C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/` (`T` below) and are never committed. **`T/app-sequence.sh`** (saved by Task 1):

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first (register row 15).
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  A green run prints `failed: 0` for every namespace. Two known exceptions until Tasks 32 and 33 land, neither caused by this plan: `Darkfoto.App.Tests.Desktop` fails inside the sequence when Windows refuses the test the foreground (`SetForegroundWindow was refused`, register row 41): rerun it alone with `--filter-namespace Darkfoto.App.Tests.Desktop` and count the solo result; and `BenchmarkHarnessDevelopRawProfileScrubRowTests.DevelopRawProfileScrub_DrivesARealDevelopScrub_AndTimesEveryFrame` compares two timings and can fail under load (register row 40): rerun it alone with `--filter-class`. Only a failure that repeats alone is a finding.
- **Known imaging-suite failures:** none at `55fe13a4` (both suites ran green on 2026-10-07: imaging 2,787 tests in 27 shards, editor 1,903 in 11). `TextRenderTests`' two `[SystemFontDependent]` goldens failed on the 2b checkpoint; they count as green only if Task 1's baseline shows them failing.
- **A "prove it can fail" step** builds with the task's own build command, runs the named class with the task's own run command (`--filter-class`), reads the expected failure, restores the file with `git checkout -- <path>` in its repository, rebuilds and runs again expecting `failed: 0`.
- **Comments:** none unless the WHY is non-obvious; never reference a task, a register row or this plan in a comment. Decision ids (`D-MA9`) and spec sections may appear. Doc comments on new public members are expected (the repository documents its editor API).
- **Register:** every row a task discharges is named on its `Items:` line; Task 37 sets each to `done` (or `verify` where its acceptance needs the owner) with `bash <plugin-root>/scripts/register set`.

## Contracts

- **`ToolSelection`** (Task 3): `public sealed class ToolSelection` in `src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`, namespace `Darkraise.Imaging.Editor.Tools`: `ToolId Selected { get; }` (Move at first), `SelectionModeState SelectionModes { get; }`, `event EventHandler? SelectedChanged`, `ToolOptionsViewModel? OptionsFor(ToolId id)` (one instance per tool for the selection's life; null for Hand, Zoom, Eyedropper, the marquees and lassos), `ToolId? LastUsedIn(string groupKey)`, `void Select(ToolId id)`, `void Load(ToolOptionsSettings settings)`, `void Persist(IEditorSettingsStore settings)`, `internal T Options<T>(ToolId id) where T : ToolOptionsViewModel`.
- **`ToolManager`** (Task 3): the constructor gains a trailing `ToolSelection? selection = null` (null gives the manager a selection of its own); `ToolManager : IDisposable`, whose idempotent `Dispose()` detaches the rail's commands, stops following the selection and disposes every controller that is `IDisposable`; `internal static readonly ImmutableArray<ToolGroup> RailGroups`. Every other public member keeps its signature and meaning. `CropToolController` and `TypeToolController` become `IDisposable`, unsubscribing from their options (Task 4).
- **`ImageEditorSession`** after Task 8: `Engine`, `Host`, `Operations`, `ToolColors`, `ColorModel`, `ToolSelection` (Task 4), `Clipboard`, `DevelopPresets` (refuses the read with `InvalidOperationException` when Develop is hidden, Task 11), `ShowDevelop` (Task 11), `internal IReadOnlyList<ImageEditorWorkspace> OpenWorkspaces`, `internal void Attach/Detach(ImageEditorWorkspace)`, `Dispose()` (persists `ToolSelection`, releases the colour wiring; idempotent). Removed: `Commands`, `Status`, `ReportUnavailable`, `Workspace`, `ShowExportDialogAsync`. `Create` throws `ArgumentException` naming `DevelopPresets` when `ShowDevelop` is true and `DevelopPresets` is null (Task 11).
- **`ImageEditorWorkspace`**: `ImageEditorWorkspace(ImageEditorSession session, IEditorDocuments documents)` (Task 5; the one-argument constructor exists from Task 5 to Task 8 only); `IEditorDocuments Documents` (Task 5); `CommandDispatcher Commands` and `Task ShowExportDialogAsync(CancellationToken ct = default)` (forwarders in Task 6, the workspace's own from Task 8); `EditorStatus Status` (the workspace's own from Task 8); `bool ShowsDevelop`, `DevelopCommandRegistrar DevelopCommands` and `DevelopSessionCoordinator DevelopSessions` (both refuse the read with `InvalidOperationException` when Develop is hidden), `public const string DevelopHiddenRawMessage = "Camera raw files need Develop, which this application does not show."` (Task 13). The workspace registers its image commands (`ImageCommandRegistrar.Registered`), `SwapColors` and `ResetColors` on its own dispatcher and releases them, and leaves `session.OpenWorkspaces`, in `Dispose` (Task 8).
- **`EditorHost`** (Task 9): `Documents` removed; every other member unchanged.
- **`EditorSessionOptions`** (Task 11): `DevelopPresetStore? DevelopPresets { get; init; }` (no longer `required`), `bool ShowDevelop { get; init; } = true`.
- **`PanelRegionView.Build(bool includeDevelop = true)`** (Task 12): with false, `Groups.Children` holds the five editor groups (Layers first) and `DevelopGroup` is a hidden, parentless `Collapsible` over `DevelopHost`.
- **`PasteFilesCommand(IPlaceSourcePort sources, OperationTracker? operations = null, string? needsDevelopMessage = null)`** (Task 12): a `NeedsDevelopException` reports `needsDevelopMessage` as `FirstFailure` when it is non-null.
- **`EditorMenuItem`** (Task 14): `public sealed record EditorMenuItem(string Text, CommandId? Command, string? ShortcutText, bool IsEnabled, bool IsChecked, bool IsSeparator, ImmutableArray<EditorMenuItem> Children)` with `static Separator()` and `HasChildren`, namespace `Darkraise.Imaging.Editor` (darkfoto's `MenuItemModel`, moved and renamed).
- **`EditorMenuSource`** (Task 14): `public sealed record EditorMenuSource(CommandDispatcher Commands, Func<CommandId, string?> ShortcutText, Func<CommandId, bool>? IsChecked = null, Func<CommandId, string?>? CommandLabel = null, bool ShowDevelop = true)`.
- **`EditorMenus`** (Task 14): `const string PanelsMenuText = "Panels"`; `Build(ImageEditorWorkspace workspace, Func<CommandId, string?> shortcutText)` and `Build(EditorMenuSource source)` return `[Edit, Image, Layer, Select, Filter, View, Panels]`, each row's label `CommandLabel(id) ?? text`, enabled `Commands.CanExecute(id)`, checked `IsChecked?.Invoke(id) ?? false`, Image ▸ Develop and Image ▸ Edit in Editor only when `ShowDevelop`; `MenuItem Project(EditorMenuItem row, CommandDispatcher dispatcher)` (checked renders as `IconKind.Check`; a command is bound only when registered); `void Refresh(ImmutableArray<EditorMenuItem> rows, List<MenuItem> items, CommandDispatcher dispatcher)` (walks by index, skips a separator mismatch and a text mismatch unless the row's command is `ToggleLayerMaskEnabled` or `ToggleLayerMaskLinked`, then writes text, enabled, the check icon and a newly registered command).
- **darkfoto's `MenuContext`** (Task 16): `public sealed record MenuContext(Func<CommandId, string?> ShortcutText, string LogFolderPath, Func<CommandId, bool>? IsChecked = null, Func<CommandId, string?>? CommandLabel = null)` with `ForTests()`; `PanelToggle` removed; `MenuBarBuilder.Build(CommandDispatcher, MenuContext)` keeps its signature.
- **The menu snapshot** (Task 2): `DF/tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs` with `Snapshots/menu-empty.txt`, `menu-masked.txt` and `menu-quickmask.txt`, recorded only with `DARKFOTO_MENU_SNAPSHOT=record`. Tasks 4 to 16 keep it green without re-recording.
- **Test-host members** (framework editor tests): `EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null, bool showDevelop = true)` (Tasks 4, 13), `AddWorkspace(IEditorDocuments? documents = null)` and `OpenAsync(string path, FakeEditorDocuments? into = null)` (Task 5), `List<ImageEditorWorkspace> Workspaces` (Task 10).
- **The plug-in failure rule** (Task 22): an exception from `IImageCodecPlugin.Probe` or `Decode` other than `OperationCanceledException` and `FileFormatException` reaches the caller as `new FileFormatException($"The '{FormatId}' plug-in failed while probing the file." /* or "decoding" */, inner)`.
- **`CodecSource.Plugin`** (Task 26): appended after `WicStoreExtension`; plug-in catalogue rows, plug-in probe results and the RIFF/WebP probe report it.
- **Hostile ICC curves** (Task 24, the owner's ruling on row 9): a tone-curve sample that is not finite makes `IccProfileReader.Read` throw `MalformedFileException("An ICC tone curve evaluates to a non-finite value.")`.
- **`tools/test-imaging.sh`** (Task 35): `--trx <dir>` writes `<namespace>.trx` per shard into `<dir>`; `--filter-not-trait <Name=Value>` is passed to every shard.
- **The checkpoint note** (Task 37): `FW/docs/superpowers/notes/2026-10-07-imaging-3a2-checkpoint.md`; the baseline record (Task 1): `T/baseline.md`; row 12's evidence (Task 34): `T/row12.md`.

## Assumptions (evidence)

- **Owner decisions taken on 2026-10-07 before this plan:** one combined plan for 3a-2 and every open framework-side row, with the darkfoto follow-ups, the deferred rows 9, 10 and 43 reopened, and the CI row 19; row 9 is a rejection (`MalformedFileException`), not a clamp; row 41 gets a diagnostic plus a forced foreground raise, never a skip; row 46 wraps plug-in failures in `FileFormatException`.
- **Spec §3.4's raw-file paragraph is wrong about the editor's two paths:** `NeedsDevelopException` derives from `FileFormatException` (`src/Darkraise.Imaging/FileFormatException.cs:44`), so paste-files already catches it and reports its sentence on the status line (`PasteFilesCommand.cs:116-123`, `ClipboardCommandRegistrar.cs:276-280`), and `PlaceFileCommand` returns `Failed` with it and is constructed nowhere in either repository (`rg "new PlaceFileCommand"` is empty, 2026-10-07). Neither reaches the dispatcher. So Task 12 changes only the sentence (paste-files, on the status line where every paste failure goes), and `PlaceFileCommand` is untouched.
- **A session-level service that posts a status message** (spec §3.3, "goes to every workspace's status") no longer exists after Task 8: the only one was the session's `ImageCommandRegistrar` (`ImageEditorSession.cs:48-54`), which moves to the workspace. No broadcast is built.
- **Develop's members keep non-null types and refuse the read instead** (Tasks 11, 13): `ImageEditorSession.DevelopPresets`, `ImageEditorWorkspace.DevelopSessions` and `DevelopCommands` throw `InvalidOperationException` when Develop is hidden. darkfoto reads all three through `ShellWindow` forwarders and its tests (`rg -c "\.DevelopSessions\b|\.DevelopCommands\b"`: DevelopSessionTests 6, DevelopUndoTests 4, EditInEditorTests 3, ShellWindowBuilder 2; the framework's WorkspaceKeyTests 2), and always shows Develop; making them nullable would touch every one of those sites for a host that never sees null.
- **The Develop group of a region built without Develop is a parentless `Collapsible`** (Task 12), so `PanelRegion` keeps its non-null members and `PanelLayoutController.ApplyViewMode` stays valid; only a coordinator calls `ApplyViewMode`, and Task 13 builds none.
- **darkfoto's shutdown persists tool options before its settings reach disk either way:** `ShellWindow.Dispose` disposes the workspace and then the session (`DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs:96-127`), and the composition (whose disposal writes the settings file) is disposed after the window (`ShellFixture.Dispose`, `ShellWindowBuilder.cs:35-45`'s ordering note). Task 4 keeps the persist at workspace teardown as well as at session disposal, so no ordering is relied on.
- **The tool options a session shares are app-wide by design** (D-ED1, D-MA9): two workspaces' type tools, each with a live text session, would both receive a font change from the options bar. The modder shows one tab's workspace at a time and ends a tab's gesture on a switch (Part B); recorded, not handled here.
- **Rule S shaped Tasks 5 to 9.** Moving `Commands`, `Status` and Export As from the session to the workspace in one task would touch more than three file shapes while changing an interface (Rule S's `reducible >= 4`), so the move is staged: forwarders (Task 6), every caller moved (Task 7), the move itself with the session's members removed (Task 8), `EditorHost.Documents` removed (Task 9). Tasks 8 and 9 score coupling 2, not 3: they remove members whose every consumer an earlier task already moved, and the `grep` in Task 7 and Task 9 Step 1 proves none is left.
- **Spec §3.3's call-site count is low:** it lists five test sites in three files; the editor tests read the session's members at ten sites in five files (`rg -n -i "session\.(Commands|Status|ShowExportDialogAsync)"`, 2026-10-07), plus Task 5's new test. Task 7 moves every one of them.
- **The fixture image is square** (`tests/Darkraise.Imaging.Tests/assets/verification/golden/blend-modes/inputs/source.png` is 256 × 256, read 2026-10-07), so Task 10 proves a canvas rotation landed through the document's history, not its size.
- **`CommandDispatcher.InvokeAsync` reports an unavailable command through its `onUnavailable` callback** (`Input/CommandDispatcher.cs:22-29`), which is how Tasks 8 and 10 put a refusal on one workspace's status.
- **Row 18's token check would not close the row:** the built `Darkraise.Imaging.dll` references 18 assemblies under three public key tokens (`b03f5f7f11d50a3a`, `cc7b13ffcd2ddd51`, `b77a5c561934e089`), and Microsoft signs NuGet packages named `System.*` with the same keys. All 18 names exist in `C:/Program Files/dotnet/shared/Microsoft.NETCore.App/10.0.12` and `System.Drawing.Common.dll` does not (read 2026-10-07), so Task 21 checks the running shared framework's directory, as `EditorAssemblyTests` already does.
- **Row 25's race has no deterministic test:** it needs two `Configure` calls interleaved inside the hooks' reload, and a stress test would change the process-wide name under every other test running in parallel (`ParallelismCap.cs:41`, 16 threads). Task 20 pins the post-condition and relies on review for the lock; `System.Threading.Lock` is re-entrant, so the nested `ResetForTests` call under it is safe.
- **Row 48 needs a document, not a code change:** the save job's `flattened` local stops being a GC root after its last use in an optimized build, so inlining it changes nothing; Task 18 documents the memory on `WriteFlattened`.
- **Row 10c's change is pinned by characterization, not a red test:** the band copy is unobservable without a seam; `TileRasterSinkTests`' existing chunking tests and Task 27's new rows prove the tiles are byte-identical, and darkfoto's Native suite (whose LibRaw and libwebp decoders hand whole bands to the sink: `RawDecoder.cs:226`, `WebPCodec.cs:88`) exercises the new path end to end.
- **Row 12 needs a darkfoto worktree:** `PreMoveDfpTests` and its fixtures did not exist at `3a709ee8` (`git ls-tree -r 3a709ee8 | rg PreMoveDfp` is empty); they arrived at `e9583515` and were last edited at `9cc9ad60`. `Darkfoto.Engine.Tests` at `3a709ee8` references no framework project, so a detached worktree builds it against darkfoto's own engine; the Global Constraints' no-worktree rule is about darkfoto builds that reach the framework through `DarkraisePath`, which this one does not.
- **Row 19's register text is partly stale:** the editor suite already runs in both workflows (`ci.yml:44-45`, `publish.yml:81`); what is missing is the imaging suite in `publish.yml`, TRX files and sharding. `Microsoft.Testing.Extensions.TrxReport` 1.9.1 is already referenced by both suites (`Darkraise.Imaging.Tests.csproj:25`, `Darkraise.Imaging.Editor.Tests.csproj:20`).
- **unverified — only a push verifies it:** that `windows-latest` has the memory for the corpus shards, resolves `timeout` to GNU coreutils under `shell: bash`, and that `publish.yml` with `lfs: true` and `fetch-depth: 0` passes the tolerance gate (Task 35). Row 19 ends at `verify` for that reason.
- **unverified — Task 2 verifies it:** that adding a reveal-all mask to a freshly opened picture's selected top layer makes the two mask rows read `Disable Layer Mask` and `Unlink`, and that Quick Mask can be entered with a picture open and nothing selected, through `ShellFixture` with both posts inline (the pattern `MenuLiveStateTests.FillGreysWhileATransformIsLive` and `ShellQuickMaskTests` use).
- **unverified — Task 5 verifies it:** that `SelectAll` through a workspace's dispatcher leaves `HasSelection` true on that workspace's document within the test's settle loop.
- **unverified — Task 32 verifies it:** that the develop pipeline asks the camera-profile resolver at least once per pass (`CameraColorSource.cs:147` does when the parameters name a profile, which this row's do); if not, Task 32 drops the two resolution counts and keeps the two `HasTables` assertions.
- **unverified — Task 33 verifies it:** that a synthetic F24 key and joined input let GuiVerify take the foreground inside the App sequence. The register notes the cause as not established (`docs/superpowers/notes/2026-10-06-imaging-2a3-checkpoint.md`); if the raise is still refused, the new message names the holder and row 41 stays `verify` with that evidence.
- **unverified — Task 28 verifies it:** the list of documentation-comment warnings is a reading of the source, not a compiler run (10 of 17 CS1574 and 22 of 23 others were explained); Task 28 builds with `GenerateDocumentationFile` and fixes what the compiler names.
- **unverified — Task 13 verifies it:** that the 26-byte `CameraRawHeader` (a TIFF header whose IFD0 holds only a Make tag) under `.arw` probes as camera raw (`CodecRegistry.RefineTiffAsync`: `hasMake` and a raw extension, `CodecRegistry.cs:208-211`), so a paste of it meets `NeedsDevelopException`.
- **Plan review round 1 scored coherence 12 (borderline):** every finding was applied (stale task numbers in the header and Tasks 1-2, `KeyChord`'s namespace, Task 20's process-wide rename moved to a collection with parallelization off, Task 13's two untested wirings now tested, Task 33's string marshalling, Task 34's evidence, Task 35's listing guard, Task 16's cref, the darkfoto-build task list, and a shared rule for mutation steps); no finding was Critical and no score was 8 or below, so no second round ran.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled review=false lane=false` (2026-10-07).

## Task index

1. Branch and baseline
2. Pin darkfoto's menu bar as a snapshot
3. Add ToolSelection and make ToolManager follow it
4. Hold the tool selection on the session
5. Let a workspace read its own document registry
6. Reach the dispatcher and Export As through the workspace
7. Move every caller onto the workspace's members
8. Give each workspace its own dispatcher, status and commands
9. Remove EditorHost.Documents
10. Prove two workspaces on one session stay apart
11. Add ShowDevelop and optional develop presets to the session options
12. Let the panel region and paste-files work without Develop
13. Hide Develop in a workspace when the session says so
14. Build the editor's menus in the editor
15. Use the editor's menu row in darkfoto
16. Splice the editor's menus into darkfoto's bar
17. Close the editor's open test and tidy rows
18. Correct the engine's stale comments and document two contracts
19. Require the application name on the engine's internals
20. Configure the application name and the hooks under one lock
21. Check the engine references only the shared framework
22. Report a plug-in's own failure as a failed open
23. Pin the save's pin release and name its workers
24. Reject an ICC curve that evaluates to a non-finite value
25. Fail a raw open before reading when no decoder exists
26. Label plug-in rows and probes as plug-ins
27. Write whole bands straight to the tiles
28. Clear the editor's documentation-comment warnings
29. Correct darkfoto's comments from the retired separation gate
30. Pin the application name the shipped app configures
31. Redirect the App suite's recovery root
32. Assert the scrub row's profiles, not its timings
33. Raise GuiVerify's window reliably, and name what holds the foreground
34. Show the pre-move .dfp fixtures predate phase 1b
35. Shard the imaging suites with TRX in CI and gate publishing on them
36. Document the 3a-2 API
37. Phase 3a-2 checkpoint and register

---

### Task 1: Branch and baseline

**Files:**
- Create: `T/app-sequence.sh`, `T/baseline.md`

**Interfaces:**
- Consumes: nothing.
- Produces: the §5.1 baseline Task 37 compares against (`T/baseline.md`, Contracts), and the two branches every later task commits on.

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Cut both branches and save the sequence script**

```bash
FW=C:/Repositories/Personal/darkraise-framework
DF=C:/Repositories/Personal/darkfoto
git -C "$FW" status --short -- src tests tools .github
git -C "$FW" switch -c feat/imaging-3a2 master
git -C "$FW" log --oneline -1
git -C "$DF" status --short | grep -v '^D  .claude/' | grep -v '^?? .superpowers/' | head -3
git -C "$DF" switch -c feat/imaging-3a2 main
git -C "$DF" log --oneline -1
mkdir -p C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2
```

Expected: the first status prints nothing; the framework log shows `55fe13a4` or later; the darkfoto status prints nothing besides the staged `.claude/agents/` deletions and the untracked `.superpowers/` folders it filters out (switching branches keeps both); the darkfoto log shows `db72bad4`. Save `T/app-sequence.sh` with the text in Global Constraints.

- [ ] **Step 2: Framework baseline**

Each as a background task, one at a time, watched with the Monitor tool:

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 3900 bash tools/test.sh --timeout 3600 2>&1 | tail -5
timeout 7200 bash tools/test-imaging.sh 2>&1 | tail -32
timeout 1800 bash tools/test-imaging.sh --project editor 2>&1 | tail -14
```

Expected: `tools/test.sh` reports 13,454 passed, 1 skipped, 0 failed (or more passed, never a failure); the imaging run prints 27 shard lines, every one `failed 0`, and `--- summary: 2787 tests in 27 shards`; the editor run prints 11 shard lines, every one `failed 0`, and `--- summary: 1903 tests in 11 shards`. Any failure is a finding about `master`, not this plan: stop and report it.

- [ ] **Step 3: darkfoto baseline**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/app-sequence.sh
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
timeout 900 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed):'
ls "$LOCALAPPDATA/darkfoto/recovery" | wc -l
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `1110`; the sequence green as Global Constraints defines it; Native `total: 29`, `failed: 0`, `skipped: 1`; Verification `total: 53`, `failed: 0`; a directory count (register row 38's evidence; Tasks 31 and 37 compare against it).

- [ ] **Step 4: GuiVerify, timing and gates**

With nothing else running, from `DF`:

```bash
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3
for i in 1 2 3; do timeout 300 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe tab-switch-timing | grep 'tab-switch median'; done
for i in 1 2 3; do timeout 900 tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench develop.scrub develop.scrub.detail | grep -E 'develop\.scrub'; done
for g in verify-format verify-register verify-licenses verify-startup-path verify-tolerances verify-aot; do timeout 1800 pwsh -NoProfile -File build/$g.ps1 > /dev/null 2>&1; echo "$g exit $?"; done
dotnet build-server shutdown
```

Expected: GuiVerify ends `57/57 passed`, exit 0; three `tab-switch median` lines; three pairs of `develop.scrub` and `develop.scrub.detail` lines; every gate `exit 0`. A GuiVerify failure here is a baseline finding: record it and stop.

- [ ] **Step 5: Record the baseline**

Write `T/baseline.md` with: both heads; the three framework suite summaries of Step 2; the darkfoto counts of Step 3 (list count, each namespace's `total`/`failed`, Native, Verification, the recovery directory count); GuiVerify's result; the three tab-switch medians and their median; the three `develop.scrub` and `develop.scrub.detail` values and each median; the six gate exits. Nothing is committed: both branches exist and both working trees are clean (`git -C "$FW" status --short -- src tests tools .github` prints nothing).

---

### Task 2: Pin darkfoto's menu bar as a snapshot

**Files:**
- Create: `DF/tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs`
- Create: `DF/tests/Darkfoto.App.Tests/Shell/Snapshots/menu-empty.txt`, `menu-masked.txt`, `menu-quickmask.txt` (recorded by Step 2, not typed)

**Interfaces:**
- Consumes: nothing.
- Produces: the menu snapshot (Contracts, "The menu snapshot") that Tasks 4 to 16 must keep green and Task 37 re-runs.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the snapshot test**

Create `DF/tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs`:

```csharp
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkfoto.App.Tests.Shell;

/// <summary>
/// The shipped window's whole menu bar, as text, in three states: nothing open, a masked layer selected, and
/// Quick Mask on. Spec §3.5 moves the editor's menus into the editor; these pin that darkfoto's bar keeps
/// every row, chord, check mark, separator and live label. Re-record only for an intended menu change, with
/// DARKFOTO_MENU_SNAPSHOT=record.
/// </summary>
public sealed class MenuSnapshotTests
{
    // Paste is enabled by whatever the machine's real clipboard holds (ClipboardService.HasContent over
    // the Win32 transport), so its enabled flag is environment, not menu structure.
    private static readonly HashSet<string> EnvironmentalEnablement = ["Paste"];

    [Fact]
    public void WithNothingOpen_TheMenuBarMatchesItsSnapshot()
    {
        using var fixture = ShellFixture.Build(post: action => action(), builderPost: action => action());

        AssertMatchesSnapshot("menu-empty.txt", Describe(fixture.Window.Menu));
    }

    [Fact]
    public async Task OverAMaskedLayer_AndInQuickMask_TheMenuBarMatchesItsSnapshots()
    {
        using var fixture = ShellFixture.Build(post: action => action(), builderPost: action => action());
        await fixture.OpenQuadrantPngAsync();
        var commands = fixture.Window.Commands;

        Assert.True(commands.CanExecute(CommandId.AddLayerMaskRevealAll));
        await commands.InvokeAsync(CommandId.AddLayerMaskRevealAll);
        AssertMatchesSnapshot("menu-masked.txt", Describe(fixture.Window.Menu));

        Assert.True(commands.CanExecute(CommandId.ToolQuickMask));
        await commands.InvokeAsync(CommandId.ToolQuickMask);
        AssertMatchesSnapshot("menu-quickmask.txt", Describe(fixture.Window.Menu));
    }

    internal static string Describe(Menu menu)
    {
        var text = new StringBuilder();
        foreach (var item in menu.Items)
            Append(text, item, depth: 0);
        return text.ToString();
    }

    private static void Append(StringBuilder text, MenuItem item, int depth)
    {
        text.Append(' ', depth * 2);
        if (item.IsSeparator)
        {
            text.Append("---\n");
            return;
        }

        string enabled =
            EnvironmentalEnablement.Contains(item.Text) ? "enabled?"
            : item.IsEnabled ? "enabled"
            : "disabled";
        text.Append(item.Text).Append(" | ").Append(item.ShortcutText ?? "").Append(" | ").Append(enabled);
        if (item.Icon == IconKind.Check || item.IsChecked)
            text.Append(" | checked");
        if (item.Command is not null)
            text.Append(" | bound");
        text.Append('\n');
        foreach (var child in item.Children)
            Append(text, child, depth + 1);
    }

    private static void AssertMatchesSnapshot(string name, string actual, [CallerFilePath] string here = "")
    {
        string path = Path.Combine(Path.GetDirectoryName(here)!, "Snapshots", name);
        if (Environment.GetEnvironmentVariable("DARKFOTO_MENU_SNAPSHOT") == "record")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
        }

        Assert.True(File.Exists(path), $"No snapshot at {path}; record it with DARKFOTO_MENU_SNAPSHOT=record.");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
    }
}
```

- [ ] **Step 2: Record the three snapshots, then check them**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
DARKFOTO_MENU_SNAPSHOT=record timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.MenuSnapshotTests | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.MenuSnapshotTests | grep -aE '^\s+(total|failed):'
grep -c '' tests/Darkfoto.App.Tests/Shell/Snapshots/menu-empty.txt
grep -E 'Disable Layer Mask|Unlink' tests/Darkfoto.App.Tests/Shell/Snapshots/menu-masked.txt
grep -E 'Edit in Quick Mask Mode .*checked' tests/Darkfoto.App.Tests/Shell/Snapshots/menu-quickmask.txt
grep -cE '^(File|Edit|Image|Layer|Select|Filter|View|Window|Help) ' tests/Darkfoto.App.Tests/Shell/Snapshots/menu-empty.txt
dotnet build-server shutdown
```

Expected: the build filter prints nothing; both runs `total: 2`, `failed: 0`; `menu-empty.txt` has more than 100 lines; the masked snapshot shows `Disable Layer Mask` and `Unlink`; the Quick Mask snapshot shows its row `checked`; nine top-level menus. If the masked snapshot still reads `Enable Layer Mask` or `Link`, the mask was not added to the selected layer: stop and report, because the snapshot would then not pin the live labels spec §3.5 names.

- [ ] **Step 3: Prove the snapshot can fail**

Change `"Clip to Layer Below"` to `"Clip To Layer Below"` in `DF/src/Darkfoto.App/Shell/MenuBarBuilder.cs`, rebuild the test project, run the class again (Step 2's third command) and expect `failed: 2`; then `git -C C:/Repositories/Personal/darkfoto checkout -- src/Darkfoto.App/Shell/MenuBarBuilder.cs`, rebuild, run again and expect `failed: 0`.

- [ ] **Step 4: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs
git add tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs tests/Darkfoto.App.Tests/Shell/Snapshots
git commit -m "test(shell): pin the menu bar as a snapshot" -- tests/Darkfoto.App.Tests/Shell/MenuSnapshotTests.cs tests/Darkfoto.App.Tests/Shell/Snapshots
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 3: Add ToolSelection and make ToolManager follow it

**Files:**
- Create: `FW/src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`
- Modify: `FW/src/Darkraise.Imaging.Editor/Tools/ToolManager.cs`
- Create: `FW/tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `ToolSelection`, the `ToolManager` constructor's `selection` parameter, `ToolManager.Dispose`, `ToolManager.RailGroups` (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`:

```csharp
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolSelectionTests
{
    private static ToolManager Over(ToolSelection selection) =>
        new(new CommandDispatcher(), ToolContextTests.EmptyContext(), selection: selection);

    [Fact]
    public void SelectingAToolInOneManager_SelectsItInEveryManagerOverTheSameSelection()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);
        int bChanges = 0;
        b.ActiveChanged += (_, _) => bChanges++;

        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Brush, selection.Selected);
        Assert.Equal(ToolId.Brush, a.Active.Id);
        Assert.Equal(ToolId.Brush, b.Active.Id);
        Assert.Equal(1, bChanges);
        Assert.NotSame(a.Active, b.Active);
    }

    [Fact]
    public void ManagersOverOneSelection_ShareItsOptionsAndSelectionModes()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);

        Assert.Same(selection.OptionsFor(ToolId.Brush), a.OptionsFor(ToolId.Brush));
        Assert.Same(a.OptionsFor(ToolId.Brush), b.OptionsFor(ToolId.Brush));
        Assert.Same(a.OptionsFor(ToolId.Crop), b.OptionsFor(ToolId.Crop));
        Assert.Same(a.SelectionModes, b.SelectionModes);
        Assert.Null(selection.OptionsFor(ToolId.Hand));
    }

    [Fact]
    public void AManagerBuiltLate_StartsOnTheSelectedTool()
    {
        var selection = new ToolSelection();
        Over(selection).Select(ToolId.Eraser);

        var late = Over(selection);

        Assert.Equal(ToolId.Eraser, late.Active.Id);
    }

    [Fact]
    public void TheVariantAGroupWasLastLeftOn_IsShared()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);

        a.Select(ToolId.PolygonLasso);
        a.Select(ToolId.Move);

        Assert.Equal(ToolId.PolygonLasso, b.CurrentInGroup("L"));
        b.SelectGroup("L");
        Assert.Equal(ToolId.PolygonLasso, a.Active.Id);
    }

    [Fact]
    public void ADisposedManager_StopsFollowing_AndReleasesItsCommands()
    {
        var selection = new ToolSelection();
        var dispatcher = new CommandDispatcher();
        var a = Over(selection);
        var b = new ToolManager(dispatcher, ToolContextTests.EmptyContext(), selection: selection);
        b.Attach();

        b.Dispose();
        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Move, b.Active.Id);
        Assert.False(dispatcher.IsRegistered(CommandId.ToolBrush));
        b.Dispose();
    }

    [Fact]
    public void ADisposedManager_IsNotKeptAliveByTheSelection()
    {
        var selection = new ToolSelection();
        var weak = DisposedManager(selection);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
        GC.KeepAlive(selection);
    }

    [Fact]
    public void AManagerWithNoSelection_KeepsItsOwn()
    {
        var a = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        var b = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());

        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Move, b.Active.Id);
        Assert.NotSame(a.OptionsFor(ToolId.Brush), b.OptionsFor(ToolId.Brush));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisposedManager(ToolSelection selection)
    {
        var manager = Over(selection);
        manager.Dispose();
        return new WeakReference(manager);
    }
}
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: errors naming `ToolSelection` and the `selection` parameter (CS0246, CS1739); the build does not produce the test executable.

- [ ] **Step 3: Add ToolSelection**

Create `FW/src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`:

```csharp
namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The tool state a session shares across its workspaces (spec §3.3, D-MA9; editor spec D-ED1): the selected
/// tool, the variant each rail group was last left on, every tool's options and the selection mode. Each
/// workspace's <see cref="ToolManager"/> follows it, so a tool selected in one workspace is selected in all,
/// and a workspace built late never overwrites an option a person already changed.
/// </summary>
public sealed class ToolSelection
{
    // One view-model per tool, never one shared between tools: FR-UI-04 keeps option values per tool, so a
    // shared instance would hand the eraser whatever size the brush was left at.
    private readonly Dictionary<ToolId, ToolOptionsViewModel> _options = new()
    {
        [ToolId.Brush] = new BrushOptionsViewModel(ToolId.Brush),
        [ToolId.Pencil] = new BrushOptionsViewModel(ToolId.Pencil),
        [ToolId.Eraser] = new BrushOptionsViewModel(ToolId.Eraser),
        [ToolId.Clone] = new CloneOptionsViewModel(),
        [ToolId.HealingBrush] = new CloneOptionsViewModel(ToolId.HealingBrush),
        [ToolId.SpotHeal] = new SpotHealOptionsViewModel(),
        [ToolId.Wand] = new WandOptionsViewModel(),
        [ToolId.Move] = new MoveOptionsViewModel(),
        [ToolId.Type] = new TextOptionsViewModel(),
        [ToolId.Shapes] = new ShapeOptionsViewModel(),
        [ToolId.Gradient] = new GradientOptionsViewModel(),
        [ToolId.PaintBucket] = new BucketOptionsViewModel(),
        [ToolId.Crop] = new CropOptionsViewModel(),
    };

    private readonly Dictionary<string, ToolId> _lastUsedInGroup = [];

    public ToolSelection()
    {
        foreach (var group in ToolManager.RailGroups)
            _lastUsedInGroup[group.Key] = group.Primary;
    }

    /// <summary>The tool every workspace has active. Move until something else is selected.</summary>
    public ToolId Selected { get; private set; } = ToolId.Move;

    /// <summary>FR-SEL-04's boolean mode, shared by every selection tool of every workspace.</summary>
    public SelectionModeState SelectionModes { get; } = new();

    /// <summary>Raised after <see cref="Selected"/> changes.</summary>
    public event EventHandler? SelectedChanged;

    /// <summary>The options of <paramref name="id"/>, or null for a tool that has none.</summary>
    public ToolOptionsViewModel? OptionsFor(ToolId id) => _options.GetValueOrDefault(id);

    /// <summary>The variant the rail group <paramref name="groupKey"/> was last left on, or null for an unknown key.</summary>
    public ToolId? LastUsedIn(string groupKey) => _lastUsedInGroup.TryGetValue(groupKey, out var id) ? id : null;

    public void Select(ToolId id)
    {
        if (Selected == id)
            return;
        Selected = id;
        foreach (var group in ToolManager.RailGroups)
            if (group.Variants.Contains(id))
                _lastUsedInGroup[group.Key] = id;
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads every tool's options from the host's settings (FR-UI-04).</summary>
    public void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var options in _options.Values)
            options.Load(settings);
    }

    /// <summary>Writes every tool's options into the host's settings (FR-UI-04).</summary>
    public void Persist(IEditorSettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var options in _options.Values)
            options.Persist(settings);
    }

    internal T Options<T>(ToolId id)
        where T : ToolOptionsViewModel => (T)_options[id];
}
```

- [ ] **Step 4: Make ToolManager follow it**

In `FW/src/Darkraise.Imaging.Editor/Tools/ToolManager.cs`:

1. Change `public sealed class ToolManager` to `public sealed class ToolManager : IDisposable`.
2. Replace the field `private readonly Dictionary<string, ToolId> _lastUsedInGroup = [];` with `private readonly ToolSelection _selection;`, replace `private bool _attached;` with `private bool _attached;` followed by a new line `private bool _disposed;`, and delete the line `private readonly SelectionModeState _modes = new();`.
3. Replace `public SelectionModeState SelectionModes => _modes;` with `public SelectionModeState SelectionModes => _selection.SelectionModes;`, and in its doc comment replace `Exposed here because the bar is built from <see cref="Active"/> and needs the same instance.` with `Exposed here because the bar is built from <see cref="Active"/> and needs the same instance; it is the session's (<see cref="ToolSelection"/>).`
4. Add a trailing constructor parameter after `Action<Action>? postToUi = null`:

```csharp
        Action<Action>? postToUi = null,
        // The session's, so every workspace's manager follows one selection (spec §3.3). Null gives the
        // manager a selection of its own, which is what a lone manager in a test wants.
        ToolSelection? selection = null
```

5. In the constructor body, replace `_context = context;` and `Rail = BuildRail();` with:

```csharp
        _context = context;
        _selection = selection ?? new ToolSelection();
        Rail = RailGroups;
```

6. In the controller switch, take each view-model from the selection instead of constructing it, and the selection modes from it:

```csharp
                ToolId.Brush => new BrushToolController(
                    id,
                    BrushToolKind.Brush,
                    _selection.Options<BrushOptionsViewModel>(id),
                    report,
                    onColorSettled
                ),
                ToolId.Pencil => new BrushToolController(
                    id,
                    BrushToolKind.Pencil,
                    _selection.Options<BrushOptionsViewModel>(id),
                    report,
                    onColorSettled
                ),
                ToolId.Eraser => new BrushToolController(id, BrushToolKind.Eraser, _selection.Options<BrushOptionsViewModel>(id), report),
                ToolId.Clone => new CloneToolController(id, _selection.Options<CloneOptionsViewModel>(id), report),
                ToolId.HealingBrush => new CloneToolController(
                    id,
                    _selection.Options<CloneOptionsViewModel>(id),
                    report,
                    BrushToolKind.HealingBrush
                ),
                ToolId.SpotHeal => new SpotHealToolController(id, _selection.Options<SpotHealOptionsViewModel>(id), report),
                ToolId.Eyedropper => new EyedropperToolController(),
                ToolId.MarqueeRect => new MarqueeToolController(id, ellipse: false, _selection.SelectionModes, report),
                ToolId.MarqueeEllipse => new MarqueeToolController(id, ellipse: true, _selection.SelectionModes, report),
                ToolId.Lasso => new LassoToolController(id, polygonal: false, _selection.SelectionModes, report),
                ToolId.PolygonLasso => new LassoToolController(id, polygonal: true, _selection.SelectionModes, report),
                ToolId.Wand => new WandToolController(id, _selection.Options<WandOptionsViewModel>(id), _selection.SelectionModes, report),
                ToolId.Move => new MoveToolController(id, _selection.Options<MoveOptionsViewModel>(id), report),
                ToolId.Type => new TypeToolController(id, _selection.Options<TextOptionsViewModel>(id), report),
                ToolId.Shapes => new ShapesToolController(id, _selection.Options<ShapeOptionsViewModel>(id), report),
                ToolId.Gradient => new GradientToolController(id, _selection.Options<GradientOptionsViewModel>(id), report),
                ToolId.PaintBucket => new PaintBucketToolController(id, _selection.Options<BucketOptionsViewModel>(id), report),
                ToolId.Crop => new CropToolController(id, _selection.Options<CropOptionsViewModel>(id), report, postToUi),
```

Keep the existing comments above the Brush, Pencil and MarqueeRect arms, but change the MarqueeRect comment's first line to `// One SelectionModeState shared across every selection tool, unlike the per-tool` (unchanged) and the Brush comment's `A view-model each, never one shared:` paragraph to end `...persisting another's. The view-models live on the session's ToolSelection.`

7. Replace the constructor's last four lines (`Active = _tools[ToolId.Move];` through the `_lastUsedInGroup` loop) with:

```csharp
        Active = _tools[_selection.Selected];
        Active.Activate(_context);
        _selection.SelectedChanged += OnSelectionChanged;
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (Active.Id == _selection.Selected)
            return;
        Active.Deactivate();
        Active = _tools[_selection.Selected];
        Active.Activate(_context);
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }
```

8. Replace the body of `Select(ToolId id)` with:

```csharp
    public void Select(ToolId id)
    {
        if (Active.Id == id)
            return;
        _selection.Select(id);
    }
```

9. Replace `public ToolId CurrentInGroup(string key) => _lastUsedInGroup.TryGetValue(key, out var id) ? id : Active.Id;` with `public ToolId CurrentInGroup(string key) => _selection.LastUsedIn(key) ?? Active.Id;`.
10. In `SelectGroup`, replace `Select(_lastUsedInGroup[key]);` with `Select(_selection.LastUsedIn(key) ?? group.Primary);`.
11. Above `private static ImmutableArray<ToolGroup> BuildRail() =>`, add:

```csharp
    /// <summary>The rail's groups, one list for every manager and for <see cref="ToolSelection"/>.</summary>
    internal static readonly ImmutableArray<ToolGroup> RailGroups = BuildRail();
```

12. After `Detach()`, add:

```csharp
    /// <summary>
    /// Releases the rail's commands, stops following the session's selection and releases every controller's
    /// hold on the shared options. Idempotent.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Detach();
        _selection.SelectedChanged -= OnSelectionChanged;
        foreach (var tool in _tools.Values)
            (tool as IDisposable)?.Dispose();
    }
```

- [ ] **Step 5: Run the tests and the tool namespace**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
E=tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.Tools.ToolSelectionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 900 $E --filter-namespace Darkraise.Imaging.Editor.Tests.Tools | grep -aE '^\s+(total|failed):|^failed '
timeout 900 $E --filter-namespace Darkraise.Imaging.Editor.Tests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `ToolSelectionTests` `total: 7`, `failed: 0`; both namespaces `failed: 0`.

- [ ] **Step 6: darkfoto still builds**

Run the darkfoto build from Global Constraints. Expected: it prints nothing.

- [ ] **Step 7: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/Tools/ToolManager.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs
git add src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/Tools/ToolManager.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs
git commit -m "feat(editor): share tool selection across managers"
```

---

### Task 4: Hold the tool selection on the session

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs`
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `FW/src/Darkraise.Imaging.Editor/Tools/CropToolController.cs`, `FW/src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs`
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, `FW/tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`

**Interfaces:**
- Consumes: `ToolSelection`, the `selection` parameter and `ToolManager.Dispose` (Task 3).
- Produces: `ImageEditorSession.ToolSelection`; the `EditorTestHost` constructor's `seedSettings` parameter (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

In `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`, change the constructor to `public EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null)` and make its first statement `seedSettings?.Invoke(Settings);` (before `Engine = …`).

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs` (add `using Darkraise.Imaging.Editor.Tools;`):

```csharp
    [Fact]
    public async Task TheSessionLoadsEveryToolOptionWhenItIsCreated()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { ToolOptions = s.ToolOptions with { Brush = new BrushOptions(37, 1, 1, 1) } })
        );

        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        Assert.Equal(37, brush.Size);
    }

    [Fact]
    public async Task DisposingTheSessionPersistsEveryToolOption()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 61;

        h.Session.Dispose();

        Assert.Equal(61, h.Settings.Current.ToolOptions.Brush.Size);
    }

    [Fact]
    public async Task BuildingAWorkspace_NeitherReloadsNorReplacesTheSessionsOptions()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 42;

        var workspace = h.AddWorkspace();

        Assert.Same(brush, workspace.Tools.OptionsFor(ToolId.Brush));
        Assert.Equal(42, brush.Size);
        Assert.Same(h.Session.ToolSelection.SelectionModes, workspace.Tools.SelectionModes);
    }
```

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs` (inside the class):

```csharp
    [Theory]
    [InlineData(ToolId.Crop)]
    [InlineData(ToolId.Type)]
    public void ADisposedManagersControllers_AreNotKeptAliveByTheSharedOptions(ToolId tool)
    {
        var selection = new ToolSelection();
        var weak = DisposedControllerOf(selection, tool);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
        GC.KeepAlive(selection.OptionsFor(tool));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisposedControllerOf(ToolSelection selection, ToolId tool)
    {
        var manager = Over(selection);
        manager.Select(tool);
        var controller = manager.Active;
        manager.Select(ToolId.Move);
        manager.Dispose();
        return new WeakReference(controller);
    }
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1061 for `ImageEditorSession.ToolSelection`.

- [ ] **Step 3: Release the controllers' option subscriptions**

In `FW/src/Darkraise.Imaging.Editor/Tools/CropToolController.cs`, change `public sealed class CropToolController : IToolController` to `public sealed class CropToolController : IToolController, IDisposable`, replace the comment above `_options.PropertyChanged += OnOptionsChanged;` with:

```csharp
        // Live, not gesture-scoped: FR-XFRM-01's "changing the preset re-fits the rect" must fire even
        // with no pointer gesture in progress, so this subscribes for the controller's whole lifetime.
        // The options belong to the session (ToolSelection) and outlive this controller, so Dispose,
        // which ToolManager.Dispose calls, unsubscribes.
```

and add after the constructor:

```csharp
    /// <summary>Stops following the session's crop options.</summary>
    public void Dispose() => _options.PropertyChanged -= OnOptionsChanged;
```

In `FW/src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs`, change `public sealed class TypeToolController : IToolController` to `public sealed class TypeToolController : IToolController, IDisposable`, append to the comment above `_options.PropertyChanged += OnOptionChanged;` the line `// The options are the session's and outlive this controller; Dispose unsubscribes.`, and add after the constructor:

```csharp
    /// <summary>Stops following the session's text options.</summary>
    public void Dispose() => _options.PropertyChanged -= OnOptionChanged;
```

- [ ] **Step 4: Put the selection on the session**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs` add `using Darkraise.Imaging.Editor.Tools;` if absent; in the constructor, after `DevelopPresets = options.DevelopPresets;`, add:

```csharp
        // Loaded once, here, rather than by each workspace: a workspace built after a person changed an
        // option would otherwise reload the saved value over the live one (spec §3.3).
        ToolSelection.Load(host.Settings.Current.ToolOptions);
```

Add the property after `public ColorPanelViewModel ColorModel { get; } = new();`:

```csharp
    /// <summary>The selected tool, its options and the selection mode, shared by every workspace (spec §3.3).</summary>
    public ToolSelection ToolSelection { get; } = new();
```

Replace `Dispose`'s summary and first statement:

```csharp
    /// <summary>Persists the tool options and releases the image commands and the colour wiring. Safe to call twice.</summary>
    public void Dispose()
    {
        ToolSelection.Persist(Host.Settings);
        _imageCommands.Detach();
```

- [ ] **Step 5: Stop the workspace loading options**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

1. In the `new ToolManager(` call, replace its last argument `postToUi` (the line after the CropToolController comment, just before `);` and `tools.Attach();`) with `postToUi,` followed by a new line `selection: session.ToolSelection`.
2. Delete these lines (after `var colorPanelAttachment = ColorPanelView.Attach(panels.ColorHost, colorModel);`):

```csharp
        // FR-UI-04. Hydrated before the options bar below binds to it, so the bar's first paint already
        // shows last session's values rather than the defaults every ToolOptionsViewModel is constructed
        // with.
        foreach (var id in Enum.GetValues<ToolId>())
            tools.OptionsFor(id)?.Load(host.Settings.Current.ToolOptions);
```

3. Replace the `toolOptionsAttachment` block with:

```csharp
        // The write half of FR-UI-04. The session loads and persists the options it shares (spec §3.3);
        // this persists them again at teardown so a host that disposes its settings store before the
        // session still keeps every option. Their values are live, so writing twice writes the same thing.
        var toolOptionsAttachment = new Attachment(() => session.ToolSelection.Persist(host.Settings));
```

4. In `_teardown`, replace `tools.Detach();` with `tools.Dispose();`.

- [ ] **Step 6: Run the tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
E=tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorSessionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.Tools.ToolSelectionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
```

Expected: the build filter prints nothing; `ImageEditorSessionTests` `total: 5`, `failed: 0`; `ToolSelectionTests` `total: 9`, `failed: 0`; every editor shard `failed 0`.

- [ ] **Step 7: darkfoto still builds and keeps its options**

Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkfoto
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1200 $A --filter-namespace Darkfoto.App.Tests.Tools | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: both `failed: 0`.

- [ ] **Step 8: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/ImageEditorSession.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs src/Darkraise.Imaging.Editor/Tools/CropToolController.cs src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): hold tool options on the session"
```

---

### Task 5: Let a workspace read its own document registry

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`

**Interfaces:**
- Consumes: nothing beyond Task 4's `EditorTestHost`.
- Produces: `ImageEditorWorkspace(ImageEditorSession, IEditorDocuments)`, `ImageEditorWorkspace.Documents`, `EditorTestHost.AddWorkspace(IEditorDocuments?)` and `EditorTestHost.OpenAsync(string, FakeEditorDocuments?)` (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

In `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`:

1. Replace `AddWorkspace()` with:

```csharp
    /// <summary>
    /// Adds a workspace over <paramref name="documents"/> (the host's own list when null) and follows that
    /// list's active document into it, as a host does (editor spec §10.5, spec D-MA9).
    /// </summary>
    public ImageEditorWorkspace AddWorkspace(IEditorDocuments? documents = null)
    {
        var registry = documents ?? Documents;
        var workspace = new ImageEditorWorkspace(Session, registry);
        workspace.Canvas.Width = 800;
        workspace.Canvas.Height = 600;
        registry.ActiveChanged += (_, _) => workspace.ActiveDocument = registry.Active;
        Workspace = workspace;
        return workspace;
    }
```

2. Change `OpenAsync(string path)` to `OpenAsync(string path, FakeEditorDocuments? into = null)`, its summary's last sentence to `It joins <paramref name="into"/>, or the host's own list when null.`, and `Documents.Add(document);` to `(into ?? Documents).Add(document);`.

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs` (add `using Darkraise.Imaging.Editor.Input;` and `using Darkraise.Imaging.Editor.Testing.Fakes;`):

```csharp
    [Fact]
    public async Task AWorkspaceOverItsOwnRegistry_ShowsAndActsOnThatRegistrysDocument()
    {
        await using var h = new EditorTestHost();
        var own = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(own);

        var elsewhere = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.Null(workspace.ActiveDocument);

        var mine = await h.OpenAsync(MinimalHostTests.Fixture(), own);
        Assert.Same(own, workspace.Documents);
        Assert.Same(mine, workspace.ActiveDocument);
        Assert.Same(mine, workspace.Canvas.Workspace);

        await h.Session.Commands.InvokeAsync(CommandId.SelectAll);
        for (int i = 0; i < 200 && !mine.Surface.Selection.HasSelection; i++)
            await Task.Delay(25, TestContext.Current.CancellationToken);

        Assert.True(mine.Surface.Selection.HasSelection);
        Assert.False(elsewhere.Surface.Selection.HasSelection);
    }
```

- [ ] **Step 2: Run it to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1729 (no two-argument constructor) and CS1061 (`Documents`).

- [ ] **Step 3: Take the registry in the constructor**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, replace the constructor's opening lines

```csharp
    public ImageEditorWorkspace(ImageEditorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
```

with

```csharp
    /// <summary>A workspace over the host's document list. Removed once every host passes its own (D-MA9).</summary>
    public ImageEditorWorkspace(ImageEditorSession session)
        : this(session, (session ?? throw new ArgumentNullException(nameof(session))).Host.Documents) { }

    /// <summary>
    /// A workspace over <paramref name="documents"/>: every registrar, coordinator, tool context and shortcut
    /// scope of this workspace reads that list's active document and no other (spec §3.3, D-MA9).
    /// </summary>
    public ImageEditorWorkspace(ImageEditorSession session, IEditorDocuments documents)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(documents);
        Documents = documents;
```

Then point every registry read at the parameter, and confirm none is left:

```bash
cd C:/Repositories/Personal/darkraise-framework
sed -i 's/host\.Documents/documents/g' src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs
grep -c 'host\.Documents' src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs
grep -cw 'documents' src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs
```

Expected: `0`, then at least `34` (the 31 reads, the parameter, its null check and the assignment).

Add the property after `public ImageEditorSession Session { get; }`:

```csharp
    /// <summary>The documents this workspace follows (D-MA9).</summary>
    public IEditorDocuments Documents { get; }
```

- [ ] **Step 4: Run the tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
E=tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorWorkspaceTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
```

Expected: the build filter prints nothing; `ImageEditorWorkspaceTests` `total: 3`, `failed: 0`; every editor shard `failed 0`.

- [ ] **Step 5: darkfoto still builds**

Run the darkfoto build from Global Constraints. Expected: it prints nothing (darkfoto still calls the one-argument constructor).

- [ ] **Step 6: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): give a workspace its own registry"
```

---

### Task 6: Reach the dispatcher and Export As through the workspace

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `ImageEditorWorkspace.Commands` and `ImageEditorWorkspace.ShowExportDialogAsync` (Contracts), forwarding to the session until Task 8 moves them.

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`:

```csharp
    [Fact]
    public async Task TheWorkspaceCarriesItsCommandsAndExportAs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Commands.IsRegistered(CommandId.ZoomFit));
        Assert.True(workspace.Commands.IsRegistered(CommandId.ImageSize));
        await workspace.ShowExportDialogAsync(TestContext.Current.CancellationToken);
        Assert.Empty(h.Errors);
    }
```

- [ ] **Step 2: Run it to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1061 for `Commands` and `ShowExportDialogAsync` on `ImageEditorWorkspace`.

- [ ] **Step 3: Add the two members**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, directly above `public EditorStatus Status => Session.Status;`, add:

```csharp
    /// <summary>
    /// The dispatcher this workspace's commands are registered on, and the one a host registers its own on and
    /// routes its menus and keys to (spec §3.3).
    /// </summary>
    public CommandDispatcher Commands => Session.Commands;

    /// <summary>File ▸ Export As… over this workspace's active document. With nothing open it does nothing.</summary>
    public Task ShowExportDialogAsync(CancellationToken ct = default) => Session.ShowExportDialogAsync(ct);
```

In the doc comment of `AvailabilityChanged`, replace `<see cref="ImageEditorSession.Commands"/>` with `<see cref="Commands"/>`.

- [ ] **Step 4: Run the test**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorWorkspaceTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `total: 4`, `failed: 0`.

- [ ] **Step 5: darkfoto still builds, then format and commit (framework)**

Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): reach commands through the workspace"
```

---

### Task 7: Move every caller onto the workspace's members

**Files:**
- Modify: `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, `MinimalHostTests.cs`, `WorkspaceKeyTests.cs`, `ImageEditorWorkspaceTests.cs`

**Interfaces:**
- Consumes: `ImageEditorWorkspace(ImageEditorSession, IEditorDocuments)` (Task 5), `ImageEditorWorkspace.Commands` and `ShowExportDialogAsync` (Task 6).
- Produces: nothing new; after this task nothing outside `ImageEditorSession.cs` and `ImageEditorWorkspace.cs` reads `ImageEditorSession.Commands`, `Status`, `ShowExportDialogAsync` or the one-argument workspace constructor, which Task 8 removes.

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Move darkfoto's shell**

In `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

1. In the `ShellWindow` record, replace `public CommandDispatcher Commands => Session.Commands;` with `public CommandDispatcher Commands => Workspace.Commands;`.
2. Replace

```csharp
        var operations = session.Operations;
        var commands = session.Commands;

        var workspace = new ImageEditorWorkspace(session);
```

with

```csharp
        var operations = session.Operations;

        var workspace = new ImageEditorWorkspace(session, shell.Documents);
        var commands = workspace.Commands;
```

3. Replace `var editorStatus = session.Status;` with `var editorStatus = workspace.Status;`.
4. Replace `showExportDialog ?? session.ShowExportDialogAsync,` with `showExportDialog ?? workspace.ShowExportDialogAsync,`.

Then confirm darkfoto reads none of the four any more:

```bash
cd C:/Repositories/Personal/darkfoto
grep -rnE 'session\.(Commands|Status|ShowExportDialogAsync)|Session\.Commands|new ImageEditorWorkspace\(session\)' src tests --include=*.cs
```

Expected: no output.

- [ ] **Step 2: Move the framework's tests**

In `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, replace the body of `AFaultingCommandIsReportedThroughTheHost` with:

```csharp
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Commands.Register(CommandId.Exit, () => Task.FromException(new InvalidOperationException("boom")));

        await workspace.Commands.InvokeAsync(CommandId.Exit);

        Assert.Equal(["Couldn't finish Exit: boom"], h.Errors);
```

and delete the last line of `DisposingReleasesTheColorWiring`, `Assert.False(h.Session.Commands.IsRegistered(CommandId.ImageSize));` (the image commands become the workspace's in Task 8, which tests their release there).

In `MinimalHostTests.cs`, replace `await h.Session.Commands.InvokeAsync(CommandId.Undo);` with `await workspace.Commands.InvokeAsync(CommandId.Undo);`.

In `WorkspaceKeyTests.cs`, replace both `h.Session.Status.Message` with `workspace.Status.Message`, and `await h.Session.Commands.InvokeAsync(CommandId.EnterDevelop);` with `await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);`.

In `ImageEditorWorkspaceTests.cs`, replace `await h.Session.Commands.InvokeAsync(CommandId.SelectAll);` with `await workspace.Commands.InvokeAsync(CommandId.SelectAll);`.

Then confirm the framework's tests read none of them outside the one-workspace guard test Task 8 deletes:

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -rnE 'Session\.(Commands|Status|ShowExportDialogAsync)' tests --include=*.cs
grep -rn 'new ImageEditorWorkspace(h.Session)' tests --include=*.cs
```

Expected: the first prints nothing; the second prints only the line in `ASessionHoldsOneWorkspace`.

- [ ] **Step 3: Run both repositories' affected suites**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):|^failed '
timeout 600 $A --filter-class Darkfoto.App.Tests.Shell.MenuSnapshotTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: both build filters print nothing; every editor shard `failed 0`; the Shell namespace and the snapshot `failed: 0`.

- [ ] **Step 4: Format and commit (one commit per repository)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs tests/Darkraise.Imaging.Editor.Tests/MinimalHostTests.cs tests/Darkraise.Imaging.Editor.Tests/WorkspaceKeyTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs"
csharpier format $F
git add $F
git commit -m "test(editor): reach commands through the workspace"
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Shell/ShellWindowBuilder.cs
git add src/Darkfoto.App/Shell/ShellWindowBuilder.cs
git commit -m "refactor(shell): route the editor through its workspace" -- src/Darkfoto.App/Shell/ShellWindowBuilder.cs
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 8: Give each workspace its own dispatcher, status and commands

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify (rewrite): `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`

**Interfaces:**
- Consumes: Task 7's migration (no caller left on the members this removes).
- Produces: per-workspace `Commands`, `Status`, image and colour commands and `ShowExportDialogAsync`; `ImageEditorSession.OpenWorkspaces`; the removal of `ImageEditorSession.Commands`, `Status`, `ReportUnavailable`, `Workspace`, `ShowExportDialogAsync` and the one-argument workspace constructor (Contracts).

**Items:** 31, 34, 36

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

In `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`, replace the fact `ASessionHoldsOneWorkspace` with:

```csharp
    [Fact]
    public async Task ASessionHoldsSeveralWorkspaces_EachWithItsOwnDispatcherAndStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.NotSame(a.Commands, b.Commands);
            Assert.NotSame(a.Status, b.Status);
            Assert.True(a.Commands.IsRegistered(CommandId.ImageSize));
            Assert.True(b.Commands.IsRegistered(CommandId.ImageSize));
            Assert.Equal(new[] { a, b }, h.Session.OpenWorkspaces);

            a.Dispose();

            Assert.Equal(new[] { b }, h.Session.OpenWorkspaces);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    [Fact]
    public async Task DisposingAWorkspace_ReleasesItsImageAndColorCommands()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        CommandId[] owned = [.. ImageCommandRegistrar.Registered, CommandId.SwapColors, CommandId.ResetColors];
        foreach (var id in owned)
            Assert.True(workspace.Commands.IsRegistered(id), $"{id} is not held before Dispose");

        workspace.Dispose();

        foreach (var id in owned)
            Assert.False(workspace.Commands.IsRegistered(id), $"{id} is still held after Dispose");
    }

    [Fact]
    public async Task AWorkspacesUnavailableCommand_SaysWhyOnItsOwnStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.False(a.TryHandleKey(KeyChord.Parse("Ctrl+Z")));

            Assert.Equal(Unavailable.Message(CommandId.Undo, "with no picture open"), a.Status.Message);
            Assert.Equal("", b.Status.Message);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }
```

`KeyChord` is in `Darkraise.Win32UI.Controls`, which the file already imports.

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1061 for `ImageEditorSession.OpenWorkspaces`.

- [ ] **Step 3: Rewrite the session**

Replace the whole of `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs` with:

```csharp
using System.ComponentModel;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The editor's application-wide half (editor spec D-ED1; spec §3.3, D-MA9): the operation tracker a host's
/// progress cell reads, the tool colours and the Color panel's model, the selected tool and its options, the
/// clipboard and the develop presets. Everything that acts on a document — commands, shortcuts, status and
/// the unavailable-command report — belongs to each <see cref="ImageEditorWorkspace"/>, so a session can hold
/// several.
/// </summary>
public sealed class ImageEditorSession : IDisposable
{
    private readonly List<ImageEditorWorkspace> _workspaces = [];

    private ImageEditorSession(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        Engine = engine;
        Host = host;
        Clipboard = options.Clipboard;
        DevelopPresets = options.DevelopPresets;

        // Loaded once, here, rather than by each workspace: a workspace built after a person changed an
        // option would otherwise reload the saved value over the live one (spec §3.3).
        ToolSelection.Load(host.Settings.Current.ToolOptions);

        // Hoisted above every engine call site that reports progress: opening, saving and exporting
        // join pasting and filling in the status bar's one progress cell (v0.32, B1). Each is begun
        // short, so it shows only when it runs past the tracker's reveal delay.
        Operations = new OperationTracker(TimeProvider.System);

        // FR-UI-17. The Color panel and the tools it feeds are kept in step in both directions: a
        // colour chosen in the panel is what the brush paints, and an eyedropper sample shows up in
        // the panel. ColorPanelViewModel.SyncFrom is silent by design — it never re-raises
        // ColorsChanged — so the tool-rail-to-panel direction alone cannot loop; the per-property
        // check below only guards against redundant round-trips on the other direction.
        ToolColors.PropertyChanged += OnToolColorsChanged;
        ColorModel.ColorsChanged += OnColorPanelColorsChanged;
    }

    public static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        return new ImageEditorSession(engine, host, options);
    }

    public EngineRuntime Engine { get; }

    public EditorHost Host { get; }

    public OperationTracker Operations { get; }

    public ToolColorState ToolColors { get; } = new();

    public ColorPanelViewModel ColorModel { get; } = new();

    /// <summary>The selected tool, its options and the selection mode, shared by every workspace (spec §3.3).</summary>
    public ToolSelection ToolSelection { get; } = new();

    public ClipboardService Clipboard { get; }

    public DevelopPresetStore DevelopPresets { get; }

    /// <summary>The workspaces built over this session and not yet disposed, in construction order.</summary>
    internal IReadOnlyList<ImageEditorWorkspace> OpenWorkspaces => _workspaces;

    internal void Attach(ImageEditorWorkspace workspace) => _workspaces.Add(workspace);

    internal void Detach(ImageEditorWorkspace workspace) => _workspaces.Remove(workspace);

    /// <summary>Persists the tool options and releases the colour wiring. Safe to call twice.</summary>
    public void Dispose()
    {
        ToolSelection.Persist(Host.Settings);
        ToolColors.PropertyChanged -= OnToolColorsChanged;
        ColorModel.ColorsChanged -= OnColorPanelColorsChanged;
    }

    // Compared PER PROPERTY, not as a joint pair: Foreground and Background below are written
    // as two separate statements, each raising its own PropertyChanged synchronously, so a
    // joint "both must already match" check would see the just-written property paired with
    // the other one still holding its pre-write value — a false mismatch that pushes that
    // stale value into the panel until the second write corrects it a moment later.
    private void OnToolColorsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolColorState.Foreground) && ColorModel.Foreground.Rgba == ToolColors.Foreground)
            return;
        if (e.PropertyName == nameof(ToolColorState.Background) && ColorModel.Background.Rgba == ToolColors.Background)
            return;
        ColorModel.SyncFrom(ToolColors.Foreground, ToolColors.Background);
    }

    private void OnColorPanelColorsChanged(ColorRgba foreground, ColorRgba background)
    {
        if (ToolColors.Foreground != foreground)
            ToolColors.Foreground = foreground;
        if (ToolColors.Background != background)
            ToolColors.Background = background;
    }
}
```

If Step 5's build reports a type the rewritten file no longer resolves, add back the one `using` the original file had for it.

- [ ] **Step 4: Build the workspace's own dispatcher, status and commands**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

1. Delete the one-argument constructor Task 5 added (its summary and the `: this(…) { }` line).
2. Replace

```csharp
        Documents = documents;
        if (session.Workspace is not null)
            throw new InvalidOperationException("This session already has a workspace; a session holds one (editor spec §10.2).");
        Session = session;
        session.Workspace = this;
        var host = session.Host;
        var commands = session.Commands;
        var operations = session.Operations;
        var postToUi = host.Post;

        var canvas = new CanvasControl();
        var editorStatus = session.Status;
```

with

```csharp
        Documents = documents;
        Session = session;
        var host = session.Host;
        var operations = session.Operations;
        var postToUi = host.Post;

        var canvas = new CanvasControl();
        var editorStatus = new EditorStatus();

        // Assigned below, once the reasons it reports exist; until then a refusal says nothing (v0.32, D75).
        Action<CommandId>? reportUnavailable = null;

        // Without an onError, CommandDispatcher.InvokeAsync catches a faulting handler and DISCARDS it
        // (the shortcut path throws the returned Task away), so a command that fails reports nothing at
        // all: the person presses the key and gets silence, which reads as "it worked". Refusals a
        // handler can predict are still reported by that handler, on the status bar; this is the
        // backstop for the ones it cannot, and it uses the same Error dialog as every other unexpected
        // failure in the host's window.
        var commands = new CommandDispatcher(
            (id, ex) => host.ReportError($"Couldn't finish {id}: {ex.Message}"),
            id => reportUnavailable?.Invoke(id)
        );

        // The Image menu's commands and the two colour commands are this workspace's (spec §3.3, D-MA9):
        // they act on this workspace's active document, and two workspaces register the same ids on two
        // dispatchers. The colours they act on stay the session's.
        var imageCommands = new ImageCommandRegistrar(
            commands,
            documents,
            host.DialogHost,
            host.ReportError,
            message => postToUi(() => editorStatus.Message = message)
        );
        imageCommands.Attach();
        commands.Register(
            CommandId.SwapColors,
            () =>
            {
                session.ColorModel.Swap();
                return Task.CompletedTask;
            }
        );
        commands.Register(
            CommandId.ResetColors,
            () =>
            {
                session.ColorModel.ResetToDefaults();
                return Task.CompletedTask;
            }
        );
```

3. Replace `session.ReportUnavailable = id => postToUi(() => editorStatus.Message = Unavailable.Message(id, ReasonUnavailable(id)));` with `reportUnavailable = id => postToUi(() => editorStatus.Message = Unavailable.Message(id, ReasonUnavailable(id)));`.
4. In the `new ShortcutManager(` call, replace `id => session.ReportUnavailable?.Invoke(id),` with `id => reportUnavailable?.Invoke(id),`.
5. After `Canvas = canvas;`, add `Commands = commands;` and `Status = editorStatus;`.
6. At the end of the `_teardown` lambda, after `activeToolAttachment.Dispose();`, add:

```csharp
            imageCommands.Detach();
            commands.Unregister(CommandId.SwapColors);
            commands.Unregister(CommandId.ResetColors);
            session.Detach(this);
```

7. After the `_teardown = () => { … };` statement (the constructor's last), add:

```csharp

        // Last, so a constructor that throws leaves the session without a half-built workspace.
        session.Attach(this);
```

8. Replace Task 6's two forwarders and `public EditorStatus Status => Session.Status;` with:

```csharp
    /// <summary>
    /// This workspace's dispatcher: its commands, and the host's, are registered here, and a host routes its
    /// menus and keys for this workspace to it (spec §3.3, editor spec D-ED4).
    /// </summary>
    public CommandDispatcher Commands { get; }

    /// <summary>What this workspace has to say on the host's status line; a host shows the active workspace's.</summary>
    public EditorStatus Status { get; }

    /// <summary>
    /// File ▸ Export As… over this workspace's active document. Builds a fresh ExportAsViewModel at the moment
    /// the command runs, never at construction — the active document can (and normally does) change between
    /// the two. initialColorMode/initialMetadata are seeded from the host's settings ONCE, when the view-model
    /// is built, per ExportAsViewModel's own remarks: seeding on every preference change instead would let an
    /// edit made on the Preferences ▸ Export page rewrite the choice on an export dialog a person already has
    /// open. With nothing open it does nothing.
    /// </summary>
    public async Task ShowExportDialogAsync(CancellationToken ct = default)
    {
        if (Documents.Active is not { } workspace)
            return;

        var host = Session.Host;
        var surface = workspace.Surface;
        long canvasPixels = surface.CanvasSize.Width * (long)surface.CanvasSize.Height;
        var exportDefaults = host.Settings.Current.ExportDefaults;
        var vm = new ExportAsViewModel(
            surface.Export,
            canvasPixels,
            initialColorMode: exportDefaults.ColorMode,
            initialMetadata: exportDefaults.Metadata,
            // A fresh store per dialog open, same as the view-model itself: ExportPresetStore's own
            // remarks say constructing one never touches the filesystem, so this costs nothing when
            // Export As is never opened, and Load()/Save() both go through the one export-presets.json
            // path the application name gives its default constructor argument, which is what makes a
            // saved preset survive an app restart.
            presetStore: new ExportPresetStore()
        );

        // The document's own base name, not ExportAsDialog's placeholder "export" (its own
        // DefaultFileName remarks) — exporting photo.jpg should suggest photo.png, not export.png.
        // The extension and filter both come from vm.SelectedOption at the moment the picker actually
        // opens, which tracks whatever format the person has chosen in the dialog by then, not the
        // format the dialog started with.
        string baseName = ExportBaseName(workspace);
        Task<string?> PickExportPath(string? _, CancellationToken pickCt) =>
            host.PickExportPath(
                Path.ChangeExtension(baseName, vm.SelectedOption.Extension),
                ExportFilterFor(vm.SelectedOption),
                pickCt
            );

        await ExportAsDialog
            .ShowAsync(host.DialogHost(), vm, PickExportPath, host.ReportError, Session.Operations, ct)
            .ConfigureAwait(true);
    }

    /// <summary>
    /// The name Export As… suggests for <paramref name="workspace"/>, before the chosen format's
    /// extension is appended: the file name it was opened from, or its display title (already
    /// "Untitled-N" for a document with no path) when it has none.
    /// </summary>
    private static string ExportBaseName(EditorDocument workspace) =>
        Path.GetFileNameWithoutExtension(workspace.FilePath ?? workspace.DisplayTitle);

    /// <summary>
    /// The Export As… picker's filter, built from the format the person chose rather than reused from
    /// Save's own .dfp-only <c>SaveFilter</c> — Export reaches the flat formats, and a browser filtered to
    /// <c>*.dfp</c> would hide every one of them from view and mislabel the picker as a project save.
    /// </summary>
    private static string ExportFilterFor(ExportFormatOption option) =>
        $"{option.Label} (*{option.Extension})|*{option.Extension}";
```

9. Confirm nothing reads a removed member:

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -nE 'session\.(Workspace|ReportUnavailable|Commands|Status)\b' src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs
```

Expected: no output.

- [ ] **Step 5: Run the editor suite**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorWorkspaceTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
```

Expected: the build filter prints nothing; `ImageEditorWorkspaceTests` `total: 6`, `failed: 0`; every editor shard `failed 0`.

- [ ] **Step 6: darkfoto still builds and behaves**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/app-sequence.sh
dotnet build-server shutdown
```

Expected: the build filter prints nothing; the sequence green as Global Constraints defines it, `MenuSnapshotTests` included (in the `Shell` namespace).

- [ ] **Step 7: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): let a session hold several workspaces"
```

---

### Task 9: Remove EditorHost.Documents

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/EditorHost.cs`
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Modify: `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`

**Interfaces:**
- Consumes: Task 8 (nothing reads `EditorHost.Documents` any more).
- Produces: `EditorHost` without `Documents` (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Confirm the member is unread**

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -rnE '[hH]ost\.Documents' src tests --include=*.cs
```

Expected: no output.

- [ ] **Step 2: Remove it and its two initializers**

In `FW/src/Darkraise.Imaging.Editor/EditorHost.cs`, delete

```csharp
    /// <summary>The open documents and which is active; the host owns both.</summary>
    public required IEditorDocuments Documents { get; init; }

```

and change the record's summary first sentence to `What an application gives the editor (editor spec §3.2, §10.3): its settings, how to report, where dialogs open, and the window services the editor's keys and layout need; each workspace takes its documents itself (spec D-MA9).`

Delete the line `Documents = Documents,` from `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs` and the line `Documents = shell.Documents,` from `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`.

- [ ] **Step 3: Build and run**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-namespace Darkraise.Imaging.Editor.Tests | grep -aE '^\s+(total|failed):|^failed '
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.MenuSnapshotTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: both build filters print nothing; both runs `failed: 0`.

- [ ] **Step 4: Format and commit (one commit per repository)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/EditorHost.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs"
csharpier format $F
git add $F
git commit -m "refactor(editor): drop the host's document list"
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Shell/ShellWindowBuilder.cs
git commit -m "refactor(shell): stop passing documents to the host" -- src/Darkfoto.App/Shell/ShellWindowBuilder.cs
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 10: Prove two workspaces on one session stay apart

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Create: `FW/tests/Darkraise.Imaging.Editor.Tests/SeveralWorkspacesTests.cs`

**Interfaces:**
- Consumes: Tasks 3 to 9.
- Produces: `EditorTestHost.Workspaces` (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Let the test host hold several workspaces**

In `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`:

1. After `public ImageEditorWorkspace? Workspace { get; private set; }`, add:

```csharp
    /// <summary>Every workspace <see cref="AddWorkspace"/> built, in order; all are disposed with the host.</summary>
    public List<ImageEditorWorkspace> Workspaces { get; } = [];
```

2. In `AddWorkspace`, after `Workspace = workspace;`, add `Workspaces.Add(workspace);`.
3. In `DisposeAsync`, replace `Workspace?.Dispose();` with `foreach (var workspace in Workspaces) workspace.Dispose();`.

- [ ] **Step 2: Write the tests**

Create `FW/tests/Darkraise.Imaging.Editor.Tests/SeveralWorkspacesTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Spec §3.3 and §5.2: two workspaces on one session, each over a one-document registry, the shape the
/// modder's tabs take. Each act goes through a different registrar's commands, so a closure still reading
/// another registry would land on the wrong picture here.
/// </summary>
public sealed class SeveralWorkspacesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(ImageEditorWorkspace Workspace, EditorDocument Document)> TabAsync(EditorTestHost h)
    {
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        var document = await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        Assert.Same(document, workspace.ActiveDocument);
        return (workspace, document);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25, Ct);
        Assert.True(condition());
    }

    [Fact]
    public async Task EachWorkspacesCommands_ActOnItsOwnDocument()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.RotateCanvas90Cw);
        await UntilAsync(() => docA.Surface.History.CanUndo);
        Assert.False(docB.Surface.History.CanUndo);

        await b.Commands.InvokeAsync(CommandId.SelectAll);
        await UntilAsync(() => docB.Surface.Selection.HasSelection);
        Assert.False(docA.Surface.Selection.HasSelection);

        int layersB = docB.Surface.Layers.Rows.Length;
        await a.Commands.InvokeAsync(CommandId.NewLayer);
        await UntilAsync(() => docA.Surface.Layers.Rows.Length == layersB + 1);
        Assert.Equal(layersB, docB.Surface.Layers.Rows.Length);
    }

    [Fact]
    public async Task EachWorkspacesUndo_AndAvailability_FollowItsOwnHistory()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.NewLayer);
        await UntilAsync(() => docA.Surface.History.CanUndo);

        Assert.True(a.Commands.CanExecute(CommandId.Undo));
        Assert.False(b.Commands.CanExecute(CommandId.Undo));

        await b.Commands.InvokeAsync(CommandId.Undo);
        Assert.True(docA.Surface.History.CanUndo);

        await a.Commands.InvokeAsync(CommandId.Undo);
        await UntilAsync(() => !docA.Surface.History.CanUndo);
        Assert.False(docB.Surface.History.CanRedo);
    }

    [Fact]
    public async Task EachWorkspacesRefusals_ReachOnlyItsOwnStatus()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, _) = await TabAsync(h);

        Assert.False(a.Commands.CanExecute(CommandId.UngroupLayers));
        await a.Commands.InvokeAsync(CommandId.UngroupLayers);

        Assert.NotEqual("", a.Status.Message);
        Assert.Equal("", b.Status.Message);
    }

    [Fact]
    public async Task EnteringDevelopInOneWorkspace_LeavesTheOtherInLayers()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.EnterDevelop);
        await a.DevelopSessions.DrainForTest();

        Assert.True(a.DevelopSessions.IsDeveloping(docA));
        Assert.False(b.DevelopSessions.IsDeveloping(docB));
        Assert.True(b.TryHandleKey(KeyChord.Parse("B")));
        Assert.False(a.TryHandleKey(KeyChord.Parse("B")));
    }

    [Fact]
    public async Task AToolSelectedInOneWorkspace_IsSelectedInEvery()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, _) = await TabAsync(h);

        Assert.True(a.TryHandleKey(KeyChord.Parse("B")));
        await a.Shortcuts.LastInvocation!;

        Assert.Equal(ToolId.Brush, a.Tools.Active.Id);
        Assert.Equal(ToolId.Brush, b.Tools.Active.Id);
        Assert.NotSame(a.Tools.Active, b.Tools.Active);
        Assert.Same(b.Tools.Active, b.Canvas.ActiveTool);
    }

    [Fact]
    public async Task AToolOptionChangedInOneWorkspace_IsKeptByAWorkspaceBuiltLater()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var brush = Assert.IsType<BrushOptionsViewModel>(a.Tools.OptionsFor(ToolId.Brush));
        brush.Size = 77;

        var (late, _) = await TabAsync(h);

        Assert.Same(brush, late.Tools.OptionsFor(ToolId.Brush));
        Assert.Equal(77, brush.Size);
    }

    [Fact]
    public async Task DisposingOneWorkspace_LeavesTheOthersWorking()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        a.Dispose();
        a.Tools.Select(ToolId.Eraser);
        h.Session.ToolSelection.Select(ToolId.Brush);

        Assert.Equal(ToolId.Brush, b.Tools.Active.Id);
        await b.Commands.InvokeAsync(CommandId.RotateCanvas90Cw);
        await UntilAsync(() => docB.Surface.History.CanUndo);
        Assert.Equal(new[] { b }, h.Session.OpenWorkspaces);
    }
}
```

- [ ] **Step 3: Run them**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.SeveralWorkspacesTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `total: 7`, `failed: 0`; every editor shard `failed 0`. A failing fact here is a finding about Tasks 3 to 9 (most likely a closure still reading another workspace's state): fix it in `ImageEditorWorkspace.cs`, name the fix in the report, and add the file to the commit.

- [ ] **Step 4: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/SeveralWorkspacesTests.cs"
csharpier format $F
git add $F
git commit -m "test(editor): keep two workspaces apart"
```

---

### Task 11: Add ShowDevelop and optional develop presets to the session options

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/EditorHost.cs` (`EditorSessionOptions`)
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`

**Interfaces:**
- Consumes: Task 8's session.
- Produces: `EditorSessionOptions.ShowDevelop`, the optional `EditorSessionOptions.DevelopPresets`, `ImageEditorSession.ShowDevelop` and the refusing `ImageEditorSession.DevelopPresets` (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs` (add `using Darkraise.Imaging.Develop;`, `using Darkraise.Imaging.Editor.Testing.Fakes;` and `using Darkraise.Win32UI.Controls;` if absent):

```csharp
    private static EditorHost BareHost(Window window) =>
        new()
        {
            Settings = new FakeEditorSettingsStore(),
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = action => action(),
        };

    private static ClipboardService FakeClipboard() => new(new FakeClipboardTransport(), new FakeClipboardPort());

    [Fact]
    public async Task ShowingDevelop_WithoutAPresetStore_IsRefused()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        using var window = new Window();

        var ex = Assert.Throws<ArgumentException>(() =>
            ImageEditorSession.Create(engine, BareHost(window), new EditorSessionOptions { Clipboard = FakeClipboard() })
        );
        Assert.Contains("DevelopPresets", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HidingDevelop_NeedsNoPresetStore()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        using var window = new Window();

        using var session = ImageEditorSession.Create(
            engine,
            BareHost(window),
            new EditorSessionOptions { Clipboard = FakeClipboard(), ShowDevelop = false }
        );

        Assert.False(session.ShowDevelop);
        Assert.Throws<InvalidOperationException>(() => session.DevelopPresets);
    }

    [Fact]
    public async Task DevelopIsShownByDefault()
    {
        await using var h = new EditorTestHost();

        Assert.True(h.Session.ShowDevelop);
        Assert.NotNull(h.Session.DevelopPresets);
    }
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS9035 (the required `DevelopPresets` is not set) and CS0117/CS1061 for `ShowDevelop`.

- [ ] **Step 3: Make the presets optional and add the switch**

In `FW/src/Darkraise.Imaging.Editor/EditorHost.cs`, replace

```csharp
    /// <summary>The develop preset folder, already seeded by the host.</summary>
    public required DevelopPresetStore DevelopPresets { get; init; }
```

with

```csharp
    /// <summary>
    /// The develop preset folder, already seeded by the host. Required while <see cref="ShowDevelop"/> is true
    /// (spec D-MA12); a host that hides Develop leaves it null.
    /// </summary>
    public DevelopPresetStore? DevelopPresets { get; init; }

    /// <summary>
    /// Whether the editor offers Develop: its panel, its Layers | Develop switch, its six commands and its menu
    /// rows (spec §3.4). True unless the host turns it off.
    /// </summary>
    public bool ShowDevelop { get; init; } = true;
```

In `FW/src/Darkraise.Imaging.Editor/ImageEditorSession.cs`:

1. Add the field `private readonly DevelopPresetStore? _developPresets;` after `private readonly List<ImageEditorWorkspace> _workspaces = [];`.
2. In the constructor, replace `DevelopPresets = options.DevelopPresets;` with:

```csharp
        _developPresets = options.DevelopPresets;
        ShowDevelop = options.ShowDevelop;
```

3. In `Create`, after the three `ThrowIfNull` lines, add:

```csharp
        if (options.ShowDevelop && options.DevelopPresets is null)
            throw new ArgumentException(
                "EditorSessionOptions.DevelopPresets is required while ShowDevelop is true (spec D-MA12).",
                nameof(options)
            );
```

4. Replace `public DevelopPresetStore DevelopPresets { get; }` with:

```csharp
    /// <summary>Whether this session's workspaces offer Develop (<see cref="EditorSessionOptions.ShowDevelop"/>).</summary>
    public bool ShowDevelop { get; }

    /// <summary>The develop preset folder. Only a session that shows Develop has one.</summary>
    public DevelopPresetStore DevelopPresets =>
        _developPresets ?? throw new InvalidOperationException("This session does not show Develop, so it has no develop preset store.");
```

- [ ] **Step 4: Run the tests, then the editor suite**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorSessionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
```

Expected: the build filter prints nothing; `ImageEditorSessionTests` `total: 8`, `failed: 0`; every editor shard `failed 0`.

- [ ] **Step 5: darkfoto still builds, then format and commit (framework)**

Run the darkfoto build from Global Constraints (it prints nothing: darkfoto sets `DevelopPresets` and leaves `ShowDevelop` at its default), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/EditorHost.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): add the ShowDevelop session option"
```

---

### Task 12: Let the panel region and paste-files work without Develop

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/PanelRegionView.cs`
- Modify: `FW/src/Darkraise.Imaging.Editor/PasteFilesCommand.cs`
- Test: `FW/tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`, `FW/tests/Darkraise.Imaging.Editor.Tests/PasteFilesCommandTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces: `PanelRegionView.Build(bool includeDevelop = true)` and the `PasteFilesCommand` constructor's `needsDevelopMessage` parameter (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`:

```csharp
    [Fact]
    public void WithoutDevelop_TheRegionHoldsNoDevelopGroup()
    {
        var region = PanelRegionView.Build(includeDevelop: false);

        Assert.Equal(5, region.Groups.Children.Count);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.DevelopGroup));
        Assert.Same(region.LayersGroup, region.Groups.Children[0]);
        Assert.Same(region.AdjustmentsGroup, region.Groups.Children[4]);
        Assert.False(region.DevelopGroup.Visible);
        Assert.Same(region.DevelopHost, region.DevelopGroup.Content);
    }

    [Fact]
    public void WithDevelop_TheDevelopGroupComesFirst()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(6, region.Groups.Children.Count);
        Assert.Same(region.DevelopGroup, region.Groups.Children[0]);
        Assert.Same(region.LayersGroup, region.Groups.Children[1]);
    }
```

Create `FW/tests/Darkraise.Imaging.Editor.Tests/PasteFilesCommandTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class PasteFilesCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACameraRawFile_ReportsTheHostsMessage_WhenOneIsGiven()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new NeedsDevelopException(@"C:\pics\a.arw") };
        var command = new PasteFilesCommand(port, needsDevelopMessage: "No Develop here.");

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.arw"], Ct);

        Assert.Equal(PasteFilesStatus.NothingPasted, outcome.Status);
        Assert.Equal(1, outcome.Failed);
        Assert.Equal("No Develop here.", outcome.FirstFailure);
    }

    [Fact]
    public async Task ACameraRawFile_ReportsTheEnginesMessage_ByDefault()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new NeedsDevelopException(@"C:\pics\a.arw") };
        var command = new PasteFilesCommand(port);

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.arw"], Ct);

        Assert.Contains("camera-raw", outcome.FirstFailure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherUnreadableFile_KeepsItsOwnMessage_EvenWithTheHostsMessageGiven()
    {
        var port = new FakePlaceSourcePort { LoadThrows = new UnsupportedFormatException("not an image") };
        var command = new PasteFilesCommand(port, needsDevelopMessage: "No Develop here.");

        var outcome = await command.ExecuteAsync(new FakeDocumentSurface(), [@"C:\pics\a.txt"], Ct);

        Assert.Equal("not an image", outcome.FirstFailure);
    }
}
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1739 for `includeDevelop` and `needsDevelopMessage`.

- [ ] **Step 3: Build the region without a Develop group**

In `FW/src/Darkraise.Imaging.Editor/PanelRegionView.cs`:

1. Change `public static PanelRegion Build()` to:

```csharp
    /// <param name="includeDevelop">
    /// False for a session that hides Develop (spec §3.4): the Develop group is built, so the record stays
    /// whole, but never joins the column and never shows.
    /// </param>
    public static PanelRegion Build(bool includeDevelop = true)
```

2. Replace `groups.AddPane("Develop", developHost, startOpen: true);` with:

```csharp
        if (includeDevelop)
            groups.AddPane("Develop", developHost, startOpen: true);
```

3. Replace the six `(Collapsible)groups.Children[n]` lines with:

```csharp
        int first = includeDevelop ? 1 : 0;
        var developGroup = includeDevelop
            ? (Collapsible)groups.Children[0]
            : new Collapsible
            {
                HeaderSize = CollapsibleHeaderSize.Large,
                Title = "Develop",
                Content = developHost,
                IsOpen = true,
            };
        var layersGroup = (Collapsible)groups.Children[first];
        var historyGroup = (Collapsible)groups.Children[first + 1];
        var colorGroup = (Collapsible)groups.Children[first + 2];
        var propertiesGroup = (Collapsible)groups.Children[first + 3];
        var adjustmentsGroup = (Collapsible)groups.Children[first + 4];
```

`developGroup.Visible = false;` below stays as it is.

- [ ] **Step 4: Let paste-files say the host's sentence for a raw file**

In `FW/src/Darkraise.Imaging.Editor/PasteFilesCommand.cs`:

1. Change the class declaration to:

```csharp
/// <param name="needsDevelopMessage">
/// What a camera raw file reports instead of the engine's own sentence, for a host that hides Develop and so
/// cannot offer the step the engine's sentence names (spec §3.4). Null keeps the engine's.
/// </param>
public sealed class PasteFilesCommand(
    IPlaceSourcePort sources,
    OperationTracker? operations = null,
    string? needsDevelopMessage = null
)
```

keeping the existing summary above it.

2. In the `catch (Exception ex) when (ex is FileFormatException or IOException or UnauthorizedAccessException)` block, replace `firstFailure ??= ex.Message;` with:

```csharp
                firstFailure ??= ex is NeedsDevelopException && needsDevelopMessage is not null ? needsDevelopMessage : ex.Message;
```

- [ ] **Step 5: Run the tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
E=tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.PanelRegionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.PasteFilesCommandTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; both `failed: 0`, `PasteFilesCommandTests` `total: 3`.

- [ ] **Step 6: darkfoto still builds, then format and commit (framework)**

Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/PanelRegionView.cs src/Darkraise.Imaging.Editor/PasteFilesCommand.cs tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs tests/Darkraise.Imaging.Editor.Tests/PasteFilesCommandTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): build panels and paste without Develop"
```

---

### Task 13: Hide Develop in a workspace when the session says so

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Create: `FW/tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs`

**Interfaces:**
- Consumes: `ImageEditorSession.ShowDevelop` (Task 11); `PanelRegionView.Build(includeDevelop)` and `needsDevelopMessage` (Task 12).
- Produces: `ImageEditorWorkspace.ShowsDevelop`, the refusing `DevelopSessions` and `DevelopCommands`, `ImageEditorWorkspace.DevelopHiddenRawMessage`, and the `EditorTestHost` constructor's `showDevelop` parameter (Contracts).

**Items:** 31

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

In `FW/tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`, add `public FakeClipboardTransport ClipboardTransport { get; } = new();` beside `Settings`, change the constructor to `public EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null, bool showDevelop = true)` and the `EditorSessionOptions` it builds to:

```csharp
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(ClipboardTransport, new FakeClipboardPort()),
                DevelopPresets = showDevelop
                    ? new DevelopPresetStore(Path.Combine(_dir.FullName, "Presets", "Develop"))
                    : null,
                ShowDevelop = showDevelop,
            }
```

Create `FW/tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §3.4: a session with ShowDevelop false builds no Develop anywhere in its workspaces.</summary>
public sealed class HiddenDevelopTests
{
    private static readonly CommandId[] DevelopCommands =
    [
        CommandId.EnterDevelop,
        CommandId.ExitDevelop,
        CommandId.CommitDevelop,
        CommandId.ResetDevelop,
        CommandId.ToggleDevelopCompare,
        CommandId.ToggleDevelopCrop,
    ];

    [Fact]
    public async Task WithDevelopHidden_TheWorkspaceBuildsNoDevelop()
    {
        await using var h = new EditorTestHost(showDevelop: false);
        var workspace = h.AddWorkspace();

        Assert.False(workspace.ShowsDevelop);
        foreach (var id in DevelopCommands)
            Assert.False(workspace.Commands.IsRegistered(id), $"{id} is registered");
        Assert.Throws<InvalidOperationException>(() => workspace.DevelopSessions);
        Assert.Throws<InvalidOperationException>(() => workspace.DevelopCommands);
        Assert.DoesNotContain(workspace.Panels.Groups.Children, c => ReferenceEquals(c, workspace.Panels.DevelopGroup));
    }

    [Fact]
    public async Task WithDevelopShown_TheWorkspaceRegistersEveryDevelopCommand()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.ShowsDevelop);
        foreach (var id in DevelopCommands)
            Assert.True(workspace.Commands.IsRegistered(id), $"{id} is not registered");
        Assert.Contains(workspace.Panels.Groups.Children, c => ReferenceEquals(c, workspace.Panels.DevelopGroup));
    }

    // The smallest TIFF the probe calls camera raw under a raw extension: II*\0, IFD0 at 8, one entry,
    // Make (0x010F, ASCII, 4 bytes inline "Sony"), no next IFD.
    private static readonly byte[] CameraRawHeader =
    [
        0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00,
        0x0F, 0x01, 0x02, 0x00, 0x04, 0x00, 0x00, 0x00, 0x53, 0x6F, 0x6E, 0x79,
        0x00, 0x00, 0x00, 0x00,
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PastingACameraRawFile_SaysDevelopIsNotShown_OnlyWhenItIsHidden(bool showDevelop)
    {
        await using var h = new EditorTestHost(showDevelop: showDevelop);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        string raw = Path.Combine(h.TempPath, "camera.arw");
        await File.WriteAllBytesAsync(raw, CameraRawHeader, TestContext.Current.CancellationToken);
        h.ClipboardTransport.Paths = [raw];

        Assert.True(workspace.Commands.CanExecute(CommandId.Paste));
        await workspace.Commands.InvokeAsync(CommandId.Paste);

        if (showDevelop)
            Assert.Contains("camera-raw", workspace.Status.Message, StringComparison.Ordinal);
        else
            Assert.Equal(ImageEditorWorkspace.DevelopHiddenRawMessage, workspace.Status.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOptionsBarCarriesTheLayersDevelopSwitch_OnlyWhenDevelopIsShown(bool showDevelop)
    {
        await using var h = new EditorTestHost(showDevelop: showDevelop);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var commits = ToolOptionsBarViewDriver
            .ControlsForTest<Button>(workspace.Options)
            .Where(b => b.Text == ToolOptionsBarViewDriver.DevelopCommitText);

        Assert.Equal(showDevelop, commits.Any());
    }

    [Fact]
    public async Task WithDevelopHidden_UndoAndToolChordsStillWork()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(showDevelop: false);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
        await workspace.Shortcuts.LastInvocation!;
        Assert.Equal(ToolId.Brush, workspace.Tools.Active.Id);

        await workspace.Commands.InvokeAsync(CommandId.NewLayer);
        for (int i = 0; i < 200 && !document.Surface.History.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.True(workspace.Commands.CanExecute(CommandId.Undo));

        await workspace.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && document.Surface.History.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.False(document.Surface.History.CanUndo);
        Assert.Empty(h.Errors);
    }
}
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS1061 for `ShowsDevelop`.

- [ ] **Step 3: Skip every Develop site when the session hides it**

In `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

1. After `var postToUi = host.Post;`, add `bool showDevelop = session.ShowDevelop;`.
2. Replace `var panels = PanelRegionView.Build();` with `var panels = PanelRegionView.Build(includeDevelop: showDevelop);`.
3. Replace the `PanelLayoutController` construction and its id list with:

```csharp
        // Develop is a panel like any other here, even though only a Develop view ever shows it:
        // ApplyViewMode reads its saved collapse state on every entry, and a panel absent from this list is
        // a panel whose state nothing ever restores. A session that hides Develop has no such panel.
        string[] editorPanels =
        [
            PanelRegionView.LayersPanelId,
            PanelRegionView.HistoryPanelId,
            PanelRegionView.ColorPanelId,
            PanelRegionView.PropertiesPanelId,
            PanelRegionView.AdjustmentsPanelId,
        ];
        var panelLayout = new PanelLayoutController(
            host.Settings,
            showDevelop ? [PanelRegionView.DevelopPanelId, .. editorPanels] : [.. editorPanels]
        );
```

keeping the `// FR-UI-08.` comment above it.

4. Replace `panels.DevelopGroup.IsOpen = !panelLayout.IsCollapsed(PanelRegionView.DevelopPanelId);` with:

```csharp
        if (showDevelop)
            panels.DevelopGroup.IsOpen = !panelLayout.IsCollapsed(PanelRegionView.DevelopPanelId);
```

5. Replace the block from `developSessions = new DevelopSessionCoordinator(` through `developCommands.Attach();` (the coordinator, its `Attach`, its `RestoreAvailabilityChanged` subscription and the `DevelopCommandRegistrar`) with the same code inside one guard, keeping each original comment above the line it describes:

```csharp
        DevelopCommandRegistrar? developCommands = null;
        if (showDevelop)
        {
            var coordinator = new DevelopSessionCoordinator(
                documents,
                panels,
                panelLayout,
                canvas,
                session.DevelopPresets,
                host.ReportError,
                host.ReportWarning
            );
            coordinator.Attach();
            coordinator.RestoreAvailabilityChanged += RefreshAvailability;
            developSessions = coordinator;

            developCommands = new DevelopCommandRegistrar(
                commands,
                () => documents.Active,
                coordinator.SessionFor,
                new EditInEditorCommand(coordinator.ExitAfterCommit, host.ReportWarning, operations),
                canvas.InvalidateOverlay,
                coordinator.SetComparing,
                coordinator.SetCommitting,
                coordinator.ResetActive,
                coordinator.ToggleCropMode
            );
            developCommands.Attach();
        }
```

6. In the `ToolOptionsBarView.Build(` call, replace `new DocumentViewSwitch(documents, id => _ = commands.InvokeAsync(id))` with `showDevelop ? new DocumentViewSwitch(documents, id => _ = commands.InvokeAsync(id)) : null`.
7. In the `new ShortcutManager(` call, replace `() => developSessions.IsDeveloping(documents.Active) ? ShortcutScope.Develop : ShortcutScope.Canvas,` with `() => developSessions?.IsDeveloping(documents.Active) == true ? ShortcutScope.Develop : ShortcutScope.Canvas,`.
8. In the `ClipboardCommandRegistrar` construction, replace `new PasteFilesCommand(new EnginePlaceSourcePort(session.Engine.Documents), operations),` with:

```csharp
            new PasteFilesCommand(
                new EnginePlaceSourcePort(session.Engine.Documents),
                operations,
                needsDevelopMessage: showDevelop ? null : DevelopHiddenRawMessage
            ),
```

9. Replace `DevelopCommands = developCommands;` and `DevelopSessions = developSessions;` with `_developCommands = developCommands;` and `_developSessions = developSessions;`.
10. In `_teardown`, replace `developCommands.Detach();` with `developCommands?.Detach();` and `developSessions.Dispose();` with `developSessions?.Dispose();`.
11. Add the fields after `private readonly Action _teardown;`:

```csharp
    private readonly DevelopCommandRegistrar? _developCommands;
    private readonly DevelopSessionCoordinator? _developSessions;
```

12. Replace `public DevelopCommandRegistrar DevelopCommands { get; }` and `public DevelopSessionCoordinator DevelopSessions { get; }` with:

```csharp
    /// <summary>What a camera raw file pasted into a workspace that hides Develop reports (spec §3.4).</summary>
    public const string DevelopHiddenRawMessage = "Camera raw files need Develop, which this application does not show.";

    /// <summary>Whether this workspace offers Develop (<see cref="EditorSessionOptions.ShowDevelop"/>).</summary>
    public bool ShowsDevelop => _developSessions is not null;

    /// <summary>The Develop commands. A workspace that hides Develop has none and refuses the read.</summary>
    public DevelopCommandRegistrar DevelopCommands => _developCommands ?? throw DevelopHidden();

    /// <summary>The develop sessions of this workspace's documents. A workspace that hides Develop has none.</summary>
    public DevelopSessionCoordinator DevelopSessions => _developSessions ?? throw DevelopHidden();

    private static InvalidOperationException DevelopHidden() =>
        new("This workspace does not show Develop (EditorSessionOptions.ShowDevelop is false).");
```

13. Confirm no Develop site is left unguarded:

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -nE 'developSessions\.|developCommands\.' src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs
```

Expected: exactly one line, `developCommands.Attach();` inside the `if (showDevelop)` block (every other read is `developSessions?.`, `developCommands?.` or through the `coordinator` local).

- [ ] **Step 4: Run the tests and the editor suite**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.HiddenDevelopTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 bash tools/test-imaging.sh --project editor --no-build 2>&1 | tail -14
```

Expected: the build filter prints nothing; `total: 7`, `failed: 0`; every editor shard `failed 0`. If the raw-paste row with Develop shown reports another message, the probe did not read `CameraRawHeader` as camera raw: read `CodecRegistry.ReadIfd0Markers`, adjust the header and say so in the report.

- [ ] **Step 5: darkfoto still builds and keeps Develop**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Develop | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; both `failed: 0` (the menu snapshot included).

- [ ] **Step 6: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): hide Develop when the session asks"
```

---

### Task 14: Build the editor's menus in the editor

**Files:**
- Create: `FW/src/Darkraise.Imaging.Editor/EditorMenuItem.cs` (`EditorMenuItem`, `EditorMenuSource`)
- Create: `FW/src/Darkraise.Imaging.Editor/EditorMenus.cs`
- Create: `FW/tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`

**Interfaces:**
- Consumes: `ImageEditorWorkspace.Commands`, `IsChecked`, `CommandLabel` and `ShowsDevelop` (Tasks 8, 13).
- Produces: `EditorMenuItem`, `EditorMenuSource`, `EditorMenus.Build`, `EditorMenus.Project`, `EditorMenus.Refresh`, `EditorMenus.PanelsMenuText` (Contracts).

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `FW/tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorMenusTests
{
    private static EditorMenuSource Source(
        CommandDispatcher? commands = null,
        Func<CommandId, bool>? isChecked = null,
        Func<CommandId, string?>? label = null,
        bool showDevelop = true
    ) => new(commands ?? new CommandDispatcher(), id => id == CommandId.Undo ? "Ctrl+Z" : null, isChecked, label, showDevelop);

    private static EditorMenuItem Find(ImmutableArray<EditorMenuItem> menus, string menu, string item) =>
        menus.Single(m => m.Text == menu).Children.Single(c => c.Text == item);

    [Fact]
    public void TheEditorBuildsItsSixMenusAndThePanelsGroup_InOrder()
    {
        var menus = EditorMenus.Build(Source());

        Assert.Equal(["Edit", "Image", "Layer", "Select", "Filter", "View", EditorMenus.PanelsMenuText], menus.Select(m => m.Text));
        Assert.All(menus, m => Assert.NotEmpty(m.Children));
    }

    [Fact]
    public void ThePanelsGroup_HoldsTheFivePanelToggles()
    {
        var panels = EditorMenus.Build(Source()).Single(m => m.Text == EditorMenus.PanelsMenuText);

        Assert.Equal(["Layers", "History", "Color", "Properties", "Adjustments"], panels.Children.Select(c => c.Text));
        Assert.Equal(
            [
                CommandId.TogglePanelLayers,
                CommandId.TogglePanelHistory,
                CommandId.TogglePanelColor,
                CommandId.TogglePanelProperties,
                CommandId.TogglePanelAdjustments,
            ],
            panels.Children.Select(c => c.Command!.Value)
        );
    }

    [Fact]
    public void ARow_CarriesItsChord_ItsAvailability_AndItsCheck()
    {
        var commands = new CommandDispatcher();
        bool layersShowing = true;
        var before = EditorMenus.Build(Source(commands, id => id == CommandId.TogglePanelLayers && layersShowing));
        commands.Register(CommandId.Undo, () => Task.CompletedTask);
        layersShowing = false;
        var after = EditorMenus.Build(Source(commands, id => id == CommandId.TogglePanelLayers && layersShowing));

        Assert.Equal("Ctrl+Z", Find(before, "Edit", "Undo").ShortcutText);
        Assert.False(Find(before, "Edit", "Undo").IsEnabled);
        Assert.True(Find(after, "Edit", "Undo").IsEnabled);
        Assert.True(Find(before, EditorMenus.PanelsMenuText, "Layers").IsChecked);
        Assert.False(Find(after, EditorMenus.PanelsMenuText, "Layers").IsChecked);
        Assert.False(Find(before, "Edit", "Redo").IsChecked);
    }

    [Fact]
    public void TheLayerMaskPairsLabels_ComeFromTheSource()
    {
        var plain = EditorMenus.Build(Source());
        var live = EditorMenus.Build(
            Source(label: id => id == CommandId.ToggleLayerMaskEnabled ? "Disable Layer Mask" : id == CommandId.ToggleLayerMaskLinked ? "Unlink" : null)
        );

        var plainMask = plain.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        var liveMask = live.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        Assert.Contains(plainMask.Children, c => c.Text == "Enable Layer Mask");
        Assert.Contains(plainMask.Children, c => c.Text == "Link");
        Assert.Contains(liveMask.Children, c => c.Text == "Disable Layer Mask" && c.Command == CommandId.ToggleLayerMaskEnabled);
        Assert.Contains(liveMask.Children, c => c.Text == "Unlink" && c.Command == CommandId.ToggleLayerMaskLinked);
    }

    [Fact]
    public void TheDevelopRows_AreLeftOut_WhenDevelopIsHidden()
    {
        var shown = EditorMenus.Build(Source()).Single(m => m.Text == "Image").Children;
        var hidden = EditorMenus.Build(Source(showDevelop: false)).Single(m => m.Text == "Image").Children;

        Assert.Contains(shown, c => c.Command == CommandId.EnterDevelop);
        Assert.Contains(shown, c => c.Command == CommandId.CommitDevelop);
        Assert.DoesNotContain(hidden, c => c.Command is CommandId.EnterDevelop or CommandId.CommitDevelop);
        Assert.Equal(shown.Length - 2, hidden.Length);
    }

    [Fact]
    public void AHostCommandRow_IsEnabledOnlyOnceTheHostRegistersIt()
    {
        var commands = new CommandDispatcher();
        Assert.False(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);

        commands.Register(CommandId.Preferences, () => Task.CompletedTask);

        Assert.True(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);
    }

    [Fact]
    public void Project_RendersACheckAsTheCheckIcon_AndBindsOnlyRegisteredCommands()
    {
        var commands = new CommandDispatcher();
        commands.Register(CommandId.TogglePanelLayers, () => Task.CompletedTask);
        var panels = EditorMenus.Build(Source(commands, id => id == CommandId.TogglePanelLayers)).Single(m => m.Text == EditorMenus.PanelsMenuText);

        var item = EditorMenus.Project(panels, commands);

        var layers = item.Children.Single(c => c.Text == "Layers");
        var history = item.Children.Single(c => c.Text == "History");
        Assert.Equal(IconKind.Check, layers.Icon);
        Assert.Null(history.Icon);
        Assert.NotNull(layers.Command);
        Assert.Null(history.Command);
    }

    [Fact]
    public void Refresh_RewritesALiveLabelAndItsAvailability_ButSkipsARowWhoseTextMoved()
    {
        var commands = new CommandDispatcher();
        var items = EditorMenus.Build(Source(commands)).Select(m => EditorMenus.Project(m, commands)).ToList();
        commands.Register(CommandId.ToggleLayerMaskEnabled, () => Task.CompletedTask);
        commands.Register(CommandId.Undo, () => Task.CompletedTask);
        items[0].Children[0].Text = "Something Else";
        var fresh = EditorMenus.Build(Source(commands, label: id => id == CommandId.ToggleLayerMaskEnabled ? "Disable Layer Mask" : null));

        EditorMenus.Refresh(fresh, items, commands);

        var mask = items.Single(i => i.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        var toggle = mask.Children.Single(c => c.Text == "Disable Layer Mask");
        Assert.True(toggle.IsEnabled);
        Assert.NotNull(toggle.Command);
        Assert.Equal("Something Else", items[0].Children[0].Text);
        Assert.False(items[0].Children[0].IsEnabled);
    }

    [Fact]
    public async Task BuildingFromAWorkspace_ReadsItsPanelsAndItsDevelop()
    {
        await using var shown = new EditorTestHost();
        await using var hidden = new EditorTestHost(showDevelop: false);
        var withDevelop = shown.AddWorkspace();
        var withoutDevelop = hidden.AddWorkspace();

        var menus = EditorMenus.Build(withDevelop, _ => null);
        var plain = EditorMenus.Build(withoutDevelop, _ => null);

        Assert.Equal(
            withDevelop.IsChecked(CommandId.TogglePanelLayers),
            Find(menus, EditorMenus.PanelsMenuText, "Layers").IsChecked
        );
        Assert.True(Find(menus, EditorMenus.PanelsMenuText, "Layers").IsEnabled);
        Assert.Contains(menus.Single(m => m.Text == "Image").Children, c => c.Command == CommandId.EnterDevelop);
        Assert.DoesNotContain(plain.Single(m => m.Text == "Image").Children, c => c.Command == CommandId.EnterDevelop);
    }
}
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head
```

Expected: CS0246 for `EditorMenuSource`, `EditorMenuItem` and `EditorMenus`.

- [ ] **Step 3: Add the row and source records**

Create `FW/src/Darkraise.Imaging.Editor/EditorMenuItem.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// One menu row as the editor describes it (spec §3.5): a headless mirror of
/// <see cref="Darkraise.Win32UI.Controls.MenuItem"/>, property for property, which
/// <see cref="EditorMenus.Project"/> turns into the control. <see cref="IsChecked"/> renders as the check icon.
/// </summary>
public sealed record EditorMenuItem(
    string Text,
    CommandId? Command,
    string? ShortcutText,
    bool IsEnabled,
    bool IsChecked,
    bool IsSeparator,
    ImmutableArray<EditorMenuItem> Children
)
{
    public static EditorMenuItem Separator() => new("", null, null, true, false, true, []);

    public bool HasChildren => !Children.IsDefaultOrEmpty;
}

/// <summary>
/// What <see cref="EditorMenus.Build(EditorMenuSource)"/> reads: availability from <see cref="Commands"/>, the
/// chord text a host shows, checked state and live labels (both optional, so a test can build a menu without a
/// workspace), and whether Develop's rows belong in the tree.
/// </summary>
public sealed record EditorMenuSource(
    CommandDispatcher Commands,
    Func<CommandId, string?> ShortcutText,
    Func<CommandId, bool>? IsChecked = null,
    Func<CommandId, string?>? CommandLabel = null,
    bool ShowDevelop = true
);
```

- [ ] **Step 4: Add EditorMenus**

Create `FW/src/Darkraise.Imaging.Editor/EditorMenus.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The editor's menus (spec §3.5, D-MA4, D-MA11): Edit, Image, Layer, Select, Filter and View, and the Panels
/// group, built from a workspace's commands. A host splices them into its own bar beside its File, Window and
/// Help, and refreshes them through <see cref="Refresh"/> whenever the workspace raises
/// <see cref="ImageEditorWorkspace.AvailabilityChanged"/>.
/// </summary>
public static class EditorMenus
{
    /// <summary>The text of the Panels group, the last menu <see cref="Build(EditorMenuSource)"/> returns.</summary>
    public const string PanelsMenuText = "Panels";

    // The rows whose text follows live state (the first selected layer's mask). Refresh rewrites their text;
    // every other row's text is fixed, so a text that differs there means the two trees no longer line up.
    private static readonly CommandId[] LiveLabels = [CommandId.ToggleLayerMaskEnabled, CommandId.ToggleLayerMaskLinked];

    /// <summary>The menus over <paramref name="workspace"/>, with the chord text <paramref name="shortcutText"/> gives.</summary>
    public static ImmutableArray<EditorMenuItem> Build(ImageEditorWorkspace workspace, Func<CommandId, string?> shortcutText)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(shortcutText);
        return Build(
            new EditorMenuSource(workspace.Commands, shortcutText, workspace.IsChecked, workspace.CommandLabel, workspace.ShowsDevelop)
        );
    }

    /// <summary>
    /// The menus over <paramref name="source"/>. A row bound to a command nothing registered — a host command
    /// such as Edit ▸ Preferences… before the host registers it — is present and disabled.
    /// </summary>
    public static ImmutableArray<EditorMenuItem> Build(EditorMenuSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        EditorMenuItem Bound(string text, CommandId command) =>
            new(
                source.CommandLabel?.Invoke(command) ?? text,
                command,
                source.ShortcutText(command),
                source.Commands.CanExecute(command),
                source.IsChecked?.Invoke(command) ?? false,
                IsSeparator: false,
                Children: []
            );

        // Present, correctly labelled, unbound and disabled: doc 12 keeps the menu structure stable across
        // milestones, so a later feature shows its row rather than appearing in a later release.
        static EditorMenuItem Future(string text) => new(text, null, null, false, false, false, Children: []);

        static EditorMenuItem Menu(string text, params EditorMenuItem[] children) =>
            new(text, null, null, true, false, false, [.. children]);

        var separator = EditorMenuItem.Separator();

        var edit = Menu(
            "Edit",
            Bound("Undo", CommandId.Undo),
            Bound("Redo", CommandId.Redo),
            separator,
            Bound("Cut", CommandId.Cut),
            Bound("Copy", CommandId.Copy),
            Bound("Copy Merged", CommandId.CopyMerged),
            Bound("Paste", CommandId.Paste),
            separator,
            Bound("Fill…", CommandId.Fill),
            separator,
            Bound("Free Transform", CommandId.FreeTransform),
            separator,
            Bound("Preferences…", CommandId.Preferences)
        );

        EditorMenuItem[] develop = source.ShowDevelop
            ? [Bound("Develop", CommandId.EnterDevelop), Bound("Edit in Editor", CommandId.CommitDevelop)]
            : [];

        var image = Menu(
            "Image",
            [
                Bound("Image Size…", CommandId.ImageSize),
                Bound("Canvas Size…", CommandId.CanvasSize),
                Bound("Crop", CommandId.Crop),
                .. develop,
                Bound("Reveal All", CommandId.RevealAll),
                separator,
                Bound("Rotate Canvas 90° CW", CommandId.RotateCanvas90Cw),
                Bound("Rotate Canvas 90° CCW", CommandId.RotateCanvas90Ccw),
                Bound("Rotate Canvas 180°", CommandId.RotateCanvas180),
                Bound("Rotate Canvas Arbitrary…", CommandId.RotateCanvasArbitrary),
                separator,
                Bound("Flip Canvas Horizontal", CommandId.FlipCanvasHorizontal),
                Bound("Flip Canvas Vertical", CommandId.FlipCanvasVertical),
            ]
        );

        var layer = Menu(
            "Layer",
            Bound("New Layer", CommandId.NewLayer),
            Menu(
                "New Adjustment Layer",
                Bound("Curves", CommandId.NewAdjustmentCurves),
                Bound("Levels", CommandId.NewAdjustmentLevels),
                Bound("Hue/Saturation", CommandId.NewAdjustmentHueSaturation),
                Bound("Brightness/Contrast", CommandId.NewAdjustmentBrightnessContrast),
                Bound("Exposure", CommandId.NewAdjustmentExposure),
                Bound("Vibrance", CommandId.NewAdjustmentVibrance),
                Bound("Color Balance", CommandId.NewAdjustmentColorBalance),
                Bound("Black & White", CommandId.NewAdjustmentBlackAndWhite),
                Bound("Invert", CommandId.NewAdjustmentInvert)
            ),
            Bound("Duplicate Layer", CommandId.DuplicateLayer),
            Bound("Delete Layer", CommandId.DeleteLayer),
            separator,
            Bound("Clip to Layer Below", CommandId.ClipToBelow),
            separator,
            Menu(
                "Transform",
                Bound("Distort", CommandId.Distort),
                Bound("Perspective", CommandId.Perspective),
                separator,
                Bound("Rotate Layer 90° CW", CommandId.RotateLayer90Cw),
                Bound("Rotate Layer 90° CCW", CommandId.RotateLayer90Ccw),
                Bound("Rotate Layer 180°", CommandId.RotateLayer180),
                separator,
                Bound("Flip Layer Horizontal", CommandId.FlipLayerHorizontal),
                Bound("Flip Layer Vertical", CommandId.FlipLayerVertical)
            ),
            separator,
            Menu(
                "Layer Mask",
                Bound("Reveal All", CommandId.AddLayerMaskRevealAll),
                Bound("Hide All", CommandId.AddLayerMaskHideAll),
                Bound("From Selection", CommandId.AddLayerMaskFromSelection),
                separator,
                Bound("Delete", CommandId.DeleteLayerMask),
                Bound("Apply", CommandId.ApplyLayerMask),
                separator,
                // The text given here is the one shown with no masked layer selected; the workspace's
                // CommandLabel replaces it from the first selected row's mask state.
                Bound("Enable Layer Mask", CommandId.ToggleLayerMaskEnabled),
                Bound("Link", CommandId.ToggleLayerMaskLinked)
            ),
            separator,
            Bound("Group Layers", CommandId.GroupLayers),
            Bound("Ungroup Layers", CommandId.UngroupLayers),
            Bound("Merge Down", CommandId.MergeDown),
            Bound("Merge Visible", CommandId.MergeVisible),
            Bound("Flatten Image", CommandId.Flatten),
            separator,
            Bound("Rasterize Layer", CommandId.Rasterize)
        );

        var select = Menu(
            "Select",
            Bound("All", CommandId.SelectAll),
            Bound("Deselect", CommandId.Deselect),
            Bound("Reselect", CommandId.ReselectLast),
            Bound("Inverse", CommandId.InvertSelection),
            separator,
            Bound("Edit in Quick Mask Mode", CommandId.ToolQuickMask),
            separator,
            Future("Save Selection…"),
            Future("Load Selection…")
        );

        var filter = Menu("Filter", Future("Blur…"), Future("Sharpen…"), Future("Noise…"), Future("Distort…"));

        var view = Menu(
            "View",
            Bound("Zoom In", CommandId.ZoomIn),
            Bound("Zoom Out", CommandId.ZoomOut),
            Bound("Fit on Screen", CommandId.ZoomFit),
            Bound("Actual Pixels", CommandId.ZoomActual),
            separator,
            Bound("Extras", CommandId.ToggleExtras),
            Bound("Rulers", CommandId.ToggleRulers),
            Bound("Guides", CommandId.ToggleGuides),
            Bound("Grid", CommandId.ToggleGrid)
        );

        // D-MA11: the panel show/hide rows, a group of their own so each host places them where it keeps
        // window rows. A row is checked only while its panel is on screen (the workspace's IsChecked).
        var panels = Menu(
            PanelsMenuText,
            Bound("Layers", CommandId.TogglePanelLayers),
            Bound("History", CommandId.TogglePanelHistory),
            Bound("Color", CommandId.TogglePanelColor),
            Bound("Properties", CommandId.TogglePanelProperties),
            Bound("Adjustments", CommandId.TogglePanelAdjustments)
        );

        return [edit, image, layer, select, filter, view, panels];
    }

    /// <summary>
    /// Builds the framework control for <paramref name="row"/> and its children. A row whose command the
    /// dispatcher does not hold gets no command; <see cref="Refresh"/> binds it on the first refresh that sees
    /// the command registered.
    /// </summary>
    public static MenuItem Project(EditorMenuItem row, CommandDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (row.IsSeparator)
            return MenuItem.Separator();

        var item = new MenuItem
        {
            Text = row.Text,
            ShortcutText = row.ShortcutText,
            IsEnabled = row.IsEnabled,
            Icon = row.IsChecked ? IconKind.Check : null,
            Command =
                row.Command is { } id && dispatcher.IsRegistered(id)
                    ? new RelayCommand(() => _ = dispatcher.InvokeAsync(id))
                    : null,
        };
        foreach (var child in row.Children)
            item.Children.Add(Project(child, dispatcher));
        return item;
    }

    /// <summary>
    /// Copies a freshly built tree's volatile state — enabled, checked, a live label and a command registered
    /// since the build — onto controls <see cref="Project"/> built from an earlier tree. Nothing structural
    /// changes: no row is added, removed or reordered, so an open dropdown and the keyboard focus survive.
    /// </summary>
    public static void Refresh(ImmutableArray<EditorMenuItem> rows, List<MenuItem> items, CommandDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(dispatcher);

        // Walked in parallel by index because both trees come from the same deterministic builder. A text
        // that differs on a fixed-label row means the walk has desynchronised, and skipping is the safe
        // failure: a stale enabled flag the next refresh repairs, never a command bound off the wrong row,
        // which no later refresh would revisit.
        int shared = Math.Min(rows.Length, items.Count);
        for (int i = 0; i < shared; i++)
        {
            var row = rows[i];
            var item = items[i];
            if (row.IsSeparator != item.IsSeparator)
                continue;
            bool liveLabel = row.Command is { } labelled && Array.IndexOf(LiveLabels, labelled) >= 0;
            if (row.Text != item.Text && !liveLabel)
                continue;
            item.Text = row.Text;
            item.IsEnabled = row.IsEnabled;
            item.Icon = row.IsChecked ? IconKind.Check : null;
            if (item.Command is null && row.Command is { } id && dispatcher.IsRegistered(id))
                item.Command = new RelayCommand(() => _ = dispatcher.InvokeAsync(id));
            Refresh(row.Children, item.Children, dispatcher);
        }
    }
}
```

- [ ] **Step 5: Run the tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.EditorMenusTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `total: 9`, `failed: 0`.

- [ ] **Step 6: Confirm the editor's tree matches darkfoto's today**

Every row of `EditorMenus.Build` must equal the matching row of darkfoto's current `MenuBarBuilder` (Task 16 swaps one for the other and Task 2's snapshot must not move):

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -oE 'Bound\("[^"]+", CommandId\.[A-Za-z0-9]+\)|Future\("[^"]+"\)' src/Darkraise.Imaging.Editor/EditorMenus.cs | sort > /tmp/editor-rows.txt
sed -n '/var edit = Menu(/,/var panels = context/p' C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Shell/MenuBarBuilder.cs | grep -oE 'Bound\("[^"]+", CommandId\.[A-Za-z0-9]+\)|Future\("[^"]+"\)' | sort > /tmp/darkfoto-rows.txt
diff /tmp/darkfoto-rows.txt /tmp/editor-rows.txt
```

Expected: the only lines are `>` lines for the five Panels rows (`Bound("Layers", CommandId.TogglePanelLayers)` and its four siblings, which darkfoto builds from `PanelToggle` records instead). Any other difference is a transcription error in Step 4: fix it.

- [ ] **Step 7: darkfoto still builds, then format and commit (framework)**

Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging.Editor/EditorMenuItem.cs src/Darkraise.Imaging.Editor/EditorMenus.cs tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs"
csharpier format $F
git add $F
git commit -m "feat(editor): build the editor's menus"
```

---

### Task 15: Use the editor's menu row in darkfoto

**Files:**
- Modify: `DF/src/Darkfoto.App/Shell/MenuBarModel.cs` (remove `MenuItemModel`)
- Modify: every darkfoto file naming `MenuItemModel` (the rename below finds them)

**Interfaces:**
- Consumes: `EditorMenuItem` (Task 14).
- Produces: darkfoto's menu code typed on `EditorMenuItem` (no new name).

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Remove darkfoto's record**

In `DF/src/Darkfoto.App/Shell/MenuBarModel.cs`, delete the summary and the whole `public sealed record MenuItemModel(…) { … }` declaration (the doc comment starting `Headless mirror of Darkraise.Win32UI.Controls.MenuItem`, the record, its `Separator()` and its `HasChildren`), and add `using Darkraise.Imaging.Editor;` to the file's usings.

- [ ] **Step 2: Rename every use and add the namespace where it is missing**

```bash
cd C:/Repositories/Personal/darkfoto
grep -rlw MenuItemModel src tests --include=*.cs | xargs sed -i 's/\bMenuItemModel\b/EditorMenuItem/g'
for f in $(grep -rlw EditorMenuItem src tests --include=*.cs); do
  grep -q '^using Darkraise.Imaging.Editor;' "$f" || sed -i '0,/^using /s//using Darkraise.Imaging.Editor;\nusing /' "$f"
done
grep -rnw MenuItemModel src tests --include=*.cs
```

Expected: the last command prints nothing.

- [ ] **Step 3: Build and run the menu tests**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
for c in MenuBarTests MenuBarViewTests MenuLiveStateTests MenuSnapshotTests; do timeout 600 $A --filter-class Darkfoto.App.Tests.Shell.$c | grep -aE '^\s+(total|failed):'; done
dotnet build-server shutdown
```

Expected: the build filter prints nothing (a `CS0246` for `EditorMenuItem` means Step 2's `using` landed inside a block: move it to the file's using list); every class `failed: 0`.

- [ ] **Step 4: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F=$(git status --short -- src tests | awk '{print $2}')
csharpier format $F
git commit -m "refactor(shell): type menus on the editor's row" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 16: Splice the editor's menus into darkfoto's bar

**Files:**
- Modify (rewrite): `DF/src/Darkfoto.App/Shell/MenuBarBuilder.cs`
- Modify: `DF/src/Darkfoto.App/Shell/MenuBarModel.cs` (`MenuContext`, `PanelToggle`)
- Modify: `DF/src/Darkfoto.App/Shell/MenuBarView.cs`, `DF/src/Darkfoto.App/Shell/MenuBarRefresher.cs`
- Modify: `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`
- Modify: `DF/tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`, `MenuBarViewTests.cs`; `DF/tests/Darkfoto.GuiVerify/Checks/LiveMenuRowsCheck.cs`

**Interfaces:**
- Consumes: `EditorMenus`, `EditorMenuSource` (Task 14); `EditorMenuItem` in darkfoto (Task 15).
- Produces: `MenuContext(Func<CommandId, string?> ShortcutText, string LogFolderPath, Func<CommandId, bool>? IsChecked = null, Func<CommandId, string?>? CommandLabel = null)` in darkfoto; `PanelToggle` removed.

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Rewrite the builder over the editor's menus**

Replace the whole of `DF/src/Darkfoto.App/Shell/MenuBarBuilder.cs` with:

```csharp
// src/Darkfoto.App/Shell/MenuBarBuilder.cs
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;

namespace Darkfoto.App.Shell;

/// <summary>
/// darkfoto's menu bar. File, Window and Help are darkfoto's; Edit, Image, Layer, Select, Filter and View are
/// the editor's (spec §3.5, <see cref="EditorMenus"/>), spliced between File and Window, and the editor's
/// Panels group heads the Window menu, where those rows have always been (spec D-MA11).
/// </summary>
public static class MenuBarBuilder
{
    public static MenuBarModel Build(CommandDispatcher dispatcher, MenuContext context)
    {
        EditorMenuItem Bound(string text, CommandId command) =>
            new(
                text,
                command,
                context.ShortcutText(command),
                dispatcher.CanExecute(command),
                IsChecked: false,
                IsSeparator: false,
                Children: []
            );

        // Present, correctly labelled, unbound and disabled: doc 12 keeps the menu structure stable across
        // milestones, so an M2+ feature shows its row rather than appearing in a later release.
        static EditorMenuItem Future(string text) => new(text, null, null, false, false, false, Children: []);

        static EditorMenuItem Menu(string text, params EditorMenuItem[] children) =>
            new(text, null, null, true, false, false, [.. children]);

        var separator = EditorMenuItem.Separator();

        var file = Menu(
            "File",
            Bound("New…", CommandId.NewDocument),
            Bound("Open…", CommandId.Open),
            Future("New from Clipboard"), // FR-INT-03, Stage 7
            separator,
            Bound("Save", CommandId.Save),
            Bound("Save As…", CommandId.SaveAs),
            Bound("Export As…", CommandId.ExportAs),
            separator,
            Bound("Close", CommandId.CloseDocument),
            Bound("Exit", CommandId.Exit)
        );

        var editor = EditorMenus.Build(
            new EditorMenuSource(dispatcher, context.ShortcutText, context.IsChecked, context.CommandLabel)
        );
        var panels = editor.Single(m => m.Text == EditorMenus.PanelsMenuText);

        var window = Menu(
            "Window",
            [.. panels.Children, separator, Bound("Keyboard Shortcuts", CommandId.ShowShortcutCheatSheet)]
        );

        var help = Menu(
            "Help",
            Bound("Open Log Folder", CommandId.OpenLogFolder),
            Bound("Keyboard Shortcuts", CommandId.ShowShortcutCheatSheet),
            separator,
            Bound("About darkfoto", CommandId.ShowAbout)
        );

        return new MenuBarModel([file, .. editor.Where(m => m.Text != EditorMenus.PanelsMenuText), window, help]);
    }
}
```

- [ ] **Step 2: Reshape the context**

In `DF/src/Darkfoto.App/Shell/MenuBarModel.cs`, delete `public sealed record PanelToggle(string Text, CommandId Command, bool IsVisible);` and replace the `MenuContext` record and its summary with:

```csharp
/// <summary>
/// Everything the builder needs that is not the dispatcher. The shortcut lookup is a delegate rather than a
/// direct ShortcutTable reference so the builder stays testable without the table's content; the shell
/// composes it from the effective map through <see cref="KeyChordText.Format"/>. Checked state and live labels
/// are the workspace's (<see cref="Darkraise.Imaging.Editor.ImageEditorWorkspace.IsChecked"/>,
/// <see cref="Darkraise.Imaging.Editor.ImageEditorWorkspace.CommandLabel"/>), read on every build.
/// </summary>
public sealed record MenuContext(
    Func<CommandId, string?> ShortcutText,
    string LogFolderPath,
    Func<CommandId, bool>? IsChecked = null,
    Func<CommandId, string?>? CommandLabel = null
)
{
    public static MenuContext ForTests() => new(_ => null, LogFolderPath: "");
}
```

- [ ] **Step 3: Let the view and the refresher use the editor's projection**

In `DF/src/Darkfoto.App/Shell/MenuBarView.cs`, replace `menu.Items.Add(Project(top, dispatcher));` with `menu.Items.Add(EditorMenus.Project(top, dispatcher));`, delete the private `Project` method, and add `using Darkraise.Imaging.Editor;`.

In `DF/src/Darkfoto.App/Shell/MenuBarRefresher.cs`, replace the body of `Refresh` and delete `Apply`:

```csharp
    public void Refresh()
    {
        var model = MenuBarBuilder.Build(dispatcher, sampleContext());
        EditorMenus.Refresh(model.TopLevel, menu.Items, dispatcher);
        menu.Invalidate();
    }
```

add `using Darkraise.Imaging.Editor;`, change the summary's `<see cref="MenuBarView.Project"/>` to `<see cref="EditorMenus.Project"/>`, and append to the class summary a paragraph:

```csharp
/// <para>The walk itself is the editor's (<see cref="EditorMenus.Refresh"/>), which also rewrites the two
/// Layer Mask rows' live labels, so nothing here or in the shell writes a row's text.</para>
```.

- [ ] **Step 4: Feed the context from the workspace and drop the shell's label rewrite**

In `DF/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

1. Replace the whole `MenuContext CurrentMenuContext() => new(PanelToggles: [ … ], ShortcutText: ShortcutTextFor, LogFolderPath: logFolderPath, QuickMaskOn: workspace.IsChecked(CommandId.ToolQuickMask));` expression with:

```csharp
        MenuContext CurrentMenuContext() =>
            new(
                ShortcutText: ShortcutTextFor,
                LogFolderPath: logFolderPath,
                IsChecked: workspace.IsChecked,
                CommandLabel: workspace.CommandLabel
            );
```

and replace its comment with `// Sampled on every build rather than captured once: checked state and the Layer Mask labels are read live from the workspace, so a context built at composition would pin them to their startup values for the window's lifetime — the same latch that once left Undo permanently greyed.`

2. Replace

```csharp
        // Declared ahead of the menu because RefreshMenu and RefreshMaskMenuRows, below, read them; each
        // is assigned once its control exists.
        MenuBarRefresher? menuRefresher = null;
        MenuItem? toggleMaskEnabledItem = null;
        MenuItem? toggleMaskLinkedItem = null;
```

with

```csharp
        // Declared ahead of the menu because RefreshMenu, below, reads it; assigned once the control exists.
        MenuBarRefresher? menuRefresher = null;
```

3. Delete everything from the comment `// The two Layer ▸ Layer Mask rows whose LABEL, not just their enabled state, depends on the` through the closing brace of `void RefreshMaskMenuRows()` (the `layerMaskMenu` lookup, the two assignments and the function with its long comment).
4. Replace the body of `RefreshMenu` with `menuRefresher?.Refresh();` and its comment with `// The single choke point for "re-sync the menu bar with live state". The editor reaches it through AvailabilityChanged, subscribed just below.`

Then confirm nothing writes a row's text in the shell:

```bash
cd C:/Repositories/Personal/darkfoto
grep -nE 'RefreshMaskMenuRows|toggleMask|PanelToggle|QuickMaskOn' src/Darkfoto.App/Shell/*.cs
```

Expected: no output.

- [ ] **Step 5: Move the tests onto the new context**

In `DF/tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`:

1. Replace the helper with:

```csharp
    private static MenuContext Context(Func<CommandId, bool>? isChecked = null) =>
        new(id => id == CommandId.NewDocument ? "Ctrl+N" : null, LogFolderPath: @"C:\logs", IsChecked: isChecked);
```

2. In `EditClipboardRows_RenderTheirShortcutHint_UnderTheRealComposition`, delete the `[],` line from the `new MenuContext(` call.
3. In `WindowMenu_HostsPanelToggles_WithCheckedStateFromTheContext`, replace the `var context = Context(new PanelToggle(…), new PanelToggle(…));` statement with `var context = Context(id => id == CommandId.TogglePanelLayers);`.
4. In `WindowMenu_PanelToggle_CarriesItsOwnCommand`, `PanelToggleRow_IsNotASeparator` and `PanelToggleRow_Enablement_TracksCanExecute_InBothDirections`, replace each `Context(new PanelToggle(…)…)` with `Context()`.
5. Rename `WindowMenu_WithNoPanelToggles_DoesNotOpenOnASeparator` to `WindowMenu_OpensOnThePanelRows_NotASeparator` and add `Assert.Equal("Layers", window.Children[0].Text);` as its last line.
6. In `Model_ProjectsOntoTheFrameworkMenuItem_WithNoTranslation`, replace `Context(new PanelToggle("Layers", CommandId.TogglePanelLayers, IsVisible: true))` with `Context(id => id == CommandId.TogglePanelLayers)`.
7. In `Select_OffersQuickMask_CheckedWhileItIsOn`, replace `MenuContext.ForTests() with { QuickMaskOn = true, }` with `MenuContext.ForTests() with { IsChecked = id => id == CommandId.ToolQuickMask }`.

In `DF/tests/Darkfoto.App.Tests/Shell/MenuBarViewTests.cs`, delete the `[],` line from `ContextFromRealShortcuts`'s `new MenuContext(` call.

In `DF/tests/Darkfoto.GuiVerify/Checks/LiveMenuRowsCheck.cs`, replace the `IsPanelShowing` local, the comment under it and the whole `var context = MenuContext.ForTests() with { PanelToggles = … };` statement with `var context = MenuContext.ForTests();`; replace the class summary's `<para><b>Panel-toggle rows are covered too.</b> …</para>` paragraph with `<para><b>Panel-toggle rows are covered too</b>: the editor's Panels group always carries them (spec §3.5).</para>`; and delete `using System.Collections.Immutable;` if nothing else in the file names `ImmutableArray`.

```bash
cd C:/Repositories/Personal/darkfoto
grep -rnE 'PanelToggle\b|QuickMaskOn' src tests --include=*.cs
```

Expected: no output.

- [ ] **Step 6: Build and prove the bar unchanged**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 600 $A --filter-class Darkfoto.App.Tests.Shell.MenuSnapshotTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; the snapshot `total: 2`, `failed: 0` (unchanged since Task 2: no row, chord, check, separator or live label moved); the Shell namespace `failed: 0`. A snapshot failure is a finding: read the diff in the failure message and fix the builder, never re-record.

- [ ] **Step 7: GuiVerify's live menu rows**

With nothing else running:

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe live-menu-rows | tail -3
```

Expected: exit 0 (GuiVerify's exit code is its failure count; a name that matched no check exits with its own nonzero code, which is a finding about this step, not the menus).

- [ ] **Step 8: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F="src/Darkfoto.App/Shell/MenuBarBuilder.cs src/Darkfoto.App/Shell/MenuBarModel.cs src/Darkfoto.App/Shell/MenuBarView.cs src/Darkfoto.App/Shell/MenuBarRefresher.cs src/Darkfoto.App/Shell/ShellWindowBuilder.cs tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs tests/Darkfoto.App.Tests/Shell/MenuBarViewTests.cs tests/Darkfoto.GuiVerify/Checks/LiveMenuRowsCheck.cs"
csharpier format $F
git commit -m "feat(shell): splice the editor's menus into the bar" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 17: Close the editor's open test and tidy rows

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`, `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`
- Modify: `FW/src/Darkraise.Imaging.Editor/ImageCommandRegistrar.cs`
- Modify: `DF/tests/Darkfoto.App.Tests/Shell/ShellWindowDisposalTests.cs`

**Interfaces:**
- Consumes: Tasks 8 and 9 (the workspace owns the image commands).
- Produces: nothing.

**Items:** 32, 34, 36

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Pin each part's dock position and a second Dispose (rows 32, 36)**

Append to `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs` (add `using Darkraise.Win32UI.Layout;`):

```csharp
    [Fact]
    public async Task CreateViewDocksEachPartWhereItBelongs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var dock = Assert.IsType<DockLayout>(workspace.CreateView().Layout);

        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.Options.Root));
        Assert.Equal(DockPosition.Right, dock.GetDockPosition(workspace.Panels.Pane));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.Rail.Root));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.RulerLeft));
        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.RulerTop));
        Assert.Equal(DockPosition.Fill, dock.GetDockPosition(workspace.Canvas));
    }

    [Fact]
    public async Task DisposingAWorkspaceTwiceIsHarmless()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Dispose();
        workspace.Dispose();

        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(workspace.Commands.IsRegistered(CommandId.ImageSize));
    }
```

- [ ] **Step 2: Check the colour wiring in both directions (row 34)**

In `FW/tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, replace `DisposingReleasesTheColorWiring` with:

```csharp
    [Fact]
    public async Task DisposingReleasesTheColorWiring()
    {
        await using var h = new EditorTestHost();
        var red = new ColorRgba(200, 10, 10, 255);
        var green = new ColorRgba(10, 200, 10, 255);
        var blue = new ColorRgba(10, 10, 200, 255);

        h.Session.ToolColors.Foreground = red;
        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);
        h.Session.ColorModel.ApplySample(green);
        Assert.Equal(green, h.Session.ToolColors.Foreground);

        h.Session.Dispose();

        h.Session.ToolColors.Foreground = blue;
        Assert.Equal(green, h.Session.ColorModel.Foreground.Rgba);
        h.Session.ColorModel.ApplySample(red);
        Assert.Equal(blue, h.Session.ToolColors.Foreground);
    }
```

- [ ] **Step 3: Tidy the image registrar (row 34)**

In `FW/src/Darkraise.Imaging.Editor/ImageCommandRegistrar.cs`:

1. Move `private readonly List<CommandId> _bound = [];` from between `Attach()` and the `Detach()` summary to directly after the `Registered` array.
2. In the class summary, replace `Each acts on the active document's edit port and needs no canvas, which is why the session rather than a workspace owns them (editor spec §10.10).` with `Each acts on the active document's edit port and needs no canvas; each workspace owns its own, over its own document registry (spec §3.3, D-MA9).`

- [ ] **Step 4: Pin darkfoto's ShellWindow forwarders (row 36)**

Append to `DF/tests/Darkfoto.App.Tests/Shell/ShellWindowDisposalTests.cs` (inside the class):

```csharp
    [Fact]
    public void TheForwardersReadTheEditorsOwnMembers()
    {
        using var fixture = ShellFixture.Build();
        var w = fixture.Window;

        Assert.Same(w.Workspace.Canvas, w.Canvas);
        Assert.Same(w.Workspace.Commands, w.Commands);
        Assert.Same(w.Workspace.Shortcuts, w.Shortcuts);
        Assert.Same(w.Workspace.Panels, w.Panels);
        Assert.Same(w.Workspace.Tools, w.Tools);
        Assert.Same(w.Workspace.SelectionCommands, w.SelectionCommands);
        Assert.Same(w.Workspace.ClipboardCommands, w.ClipboardCommands);
        Assert.Same(w.Workspace.DevelopCommands, w.DevelopCommands);
        Assert.Same(w.Workspace.DevelopSessions, w.DevelopSessions);
        Assert.Same(w.Workspace.Rail, w.Rail);
        Assert.Same(w.Workspace.Options, w.Options);
        Assert.Same(w.Session.ColorModel, w.ColorModel);
        Assert.Same(w.Session.ToolColors, w.ToolColors);
        Assert.Same(w.Workspace.QuickMask, w.QuickMask);
        Assert.Same(w.Workspace.ColorPanelAttachment, w.ColorPanelAttachment);
    }
```

- [ ] **Step 5: Prove the dock assertions can fail, then run everything**

Temporarily change `Dock(Panels.Pane, DockPosition.Right);` in `FW/src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs` (`CreateView`) to `Dock(Panels.Pane, DockPosition.Left);`, build the editor tests, run `CreateViewDocksEachPartWhereItBelongs` and expect it to fail; then `git -C C:/Repositories/Personal/darkraise-framework checkout -- src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`.

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
E=tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorWorkspaceTests | grep -aE '^\s+(total|failed):|^failed '
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.ImageEditorSessionTests | grep -aE '^\s+(total|failed):|^failed '
timeout 600 $E --filter-class Darkraise.Imaging.Editor.Tests.ImageCommandRegistrarTests | grep -aE '^\s+(total|failed):|^failed '
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.ShellWindowDisposalTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: both build filters print nothing; every class `failed: 0`; `ImageEditorWorkspaceTests` `total: 8`.

- [ ] **Step 6: Format and commit (one commit per repository)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs src/Darkraise.Imaging.Editor/ImageCommandRegistrar.cs"
csharpier format $F
git add $F
git commit -m "test(editor): pin dock positions and colour wiring"
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Shell/ShellWindowDisposalTests.cs
git commit -m "test(shell): pin the ShellWindow forwarders" -- tests/Darkfoto.App.Tests/Shell/ShellWindowDisposalTests.cs
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 18: Correct the engine's stale comments and document two contracts

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Kernels/DepthConvertKernel.cs`, `FW/src/Darkraise.Imaging/Kernels/ColorConvertKernel.cs`, `FW/src/Darkraise.Imaging/Formats/CodecRegistry.cs`, `FW/src/Darkraise.Imaging/Recovery/StorageHygiene.cs` (comments)
- Modify: `FW/src/Darkraise.Imaging/ImagingProcess.cs`, `FW/src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs` (doc comments)
- Modify: `FW/tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs` (dead property)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 14, 21, 26, 48

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: The four comment nits (rows 14, 21)**

1. `src/Darkraise.Imaging/Kernels/DepthConvertKernel.cs:8`: delete the line `// Hands its delta to recordDelta for the calling command's deferred ownership handoff.` (lines 37-40 say it in full).
2. `src/Darkraise.Imaging/Kernels/ColorConvertKernel.cs:11`: replace `delta goes to <c>recordDelta</c> rather than` with `delta goes to <paramref name="recordDelta"/> rather than`.
3. `src/Darkraise.Imaging/Formats/CodecRegistry.cs:65`: replace `// EngineRuntime runs this before it allocates anything, so a rejected list leaves nothing behind.` with `// Static, so a rejected plug-in list is refused before any runtime resource exists.`
4. `src/Darkraise.Imaging/Recovery/StorageHygiene.cs:151`: replace `// this deletion — a no-op in shipping builds (DARKFOTO_MARKS unset), same as every other mark.` with `// this deletion — a no-op unless the application's marks variable (ApplicationPaths.MarksVariable) is set, same as every other mark.`

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -rn 'DARKFOTO_' src/Darkraise.Imaging
grep -n 'MarksVariable' src/Darkraise.Imaging/ApplicationPaths.cs
```

Expected: the first prints nothing; the second prints the member's declaration (if it prints nothing, name the member `ApplicationPaths` actually has for the marks variable instead, found with `grep -n MARKS src/Darkraise.Imaging/ApplicationPaths.cs`).

- [ ] **Step 2: Remove the dead fixture property (row 14)**

In `tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs`, delete the `EngineNames` property (lines 15-17: its summary or comment line and the declaration), then confirm nothing used it: `grep -rn 'EngineNames' tests src` prints nothing.

- [ ] **Step 3: Document Configure's hook reload (row 26)**

In `src/Darkraise.Imaging/ImagingProcess.cs`, append to the summary of `Configure`, before `</summary>`:

```csharp
    /// <para>
    /// A name different from the current one makes this call re-read the application's verification
    /// variables (<c>&lt;NAME&gt;_MARKS</c>, <c>_CRASHPOINT</c>, <c>_FAULT</c>) at once, and nothing re-reads
    /// them afterwards: a hook variable set in-process after Configure is ignored. Set them before calling
    /// this, or arm the hooks through <c>VerificationHooks.ResetForTests</c>. Configuring the name already in
    /// effect re-reads nothing, so under the default name the hooks still load on first use.
    /// </para>
```

- [ ] **Step 4: Document the flattened copy's memory (row 48)**

In `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`, in the summary of `WriteFlattened`, after `revision's pixels as <see cref="ExportService.FlattenToRgba8"/> returns them.`, insert:

```csharp
    /// The image is Width × Height × 4 bytes, allocated while the save holds the pinned revision, its own
    /// WIC factory and the .dfp's buffers; budget about four bytes per document pixel on top of a plain save
    /// (64 MiB for a 4,096-pixel square texture, 800 MB at the engine's 200-megapixel limit).
```

- [ ] **Step 5: Build, run the touched namespaces, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
timeout 900 $I --filter-class Darkraise.Imaging.Tests.Formats.PreMoveDfpTests | grep -aE '^\s+(total|failed):|^failed '
timeout 900 $I --filter-namespace Darkraise.Imaging.Tests.Runtime | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
F="src/Darkraise.Imaging/Kernels/DepthConvertKernel.cs src/Darkraise.Imaging/Kernels/ColorConvertKernel.cs src/Darkraise.Imaging/Formats/CodecRegistry.cs src/Darkraise.Imaging/Recovery/StorageHygiene.cs src/Darkraise.Imaging/ImagingProcess.cs src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs"
csharpier format $F
git add $F
git commit -m "docs(imaging): correct stale comments and contracts"
```

Expected: the build filter prints nothing; both runs `failed: 0`.

---

### Task 19: Require the application name on the engine's internals

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Memory/ScratchFile.cs`, `FW/src/Darkraise.Imaging/Scheduling/WorkerPool.cs`, `FW/src/Darkraise.Imaging/Recovery/StorageHygiene.cs`
- Modify: the imaging tests that construct them (`Recovery/HygieneTests.cs`, `Scheduling/WorkerPoolTests.cs`, `Kernels/TileJobsTests.cs`, `Memory/ScratchFileTests.cs`, `Memory/EvictionTests.cs`)
- Test: `FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing outside the engine (all three types are internal).

**Items:** 24

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs` (inside the class; add `using Darkraise.Imaging.Memory;`, `using Darkraise.Imaging.Recovery;` and `using Darkraise.Imaging.Scheduling;`):

```csharp
    [Fact]
    public void NoEngineInternalTakesTheApplicationNameAsAnOptionalArgument()
    {
        var types = new[] { typeof(ScratchFile), typeof(WorkerPool), typeof(StorageHygiene) };
        var parameters = types
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            .SelectMany(c => c.GetParameters())
            .Where(p => p.Name == "applicationName")
            .ToList();

        Assert.Equal(3, parameters.Count);
        Assert.DoesNotContain(parameters, p => p.IsOptional);
    }
```

Build the imaging tests and run the class: expect this fact to fail (`IsOptional` true for all three).

- [ ] **Step 2: Drop the defaults**

Delete ` = ImagingProcess.DefaultApplicationName` from the `applicationName` parameter of `ScratchFile`'s constructor (`Memory/ScratchFile.cs`), `WorkerPool`'s constructor (`Scheduling/WorkerPool.cs`) and `StorageHygiene`'s primary constructor (`Recovery/StorageHygiene.cs`). `EngineRuntime` already passes the name to all three (`EngineRuntime.cs:62`, `:71`, `:75`).

- [ ] **Step 3: Pass the name at every test construction**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS7036" | awk '!s[$0]++'
```

Expected: CS7036 at each construction of the three types in the five test files the Files list names (about 24 sites). At each, add `ImagingProcess.DefaultApplicationName` as the last constructor argument (add `using Darkraise.Imaging;` where a file lacks it). Rebuild until the command prints nothing.

- [ ] **Step 4: Run, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
for ns in Architecture Recovery Scheduling Kernels Memory; do timeout 1800 $I --filter-namespace Darkraise.Imaging.Tests.$ns | grep -aE '^\s+(total|failed):|^failed '; done
dotnet build-server shutdown
F=$(git status --short -- src tests | awk '{print $2}')
csharpier format $F
git add $F
git commit -m "refactor(imaging): require the application name"
```

Expected: the build filter prints nothing; every namespace `failed: 0`.

---

### Task 20: Configure the application name and the hooks under one lock

**Files:**
- Modify: `FW/src/Darkraise.Imaging/ImagingProcess.cs`, `FW/src/Darkraise.Imaging/Diagnostics/VerificationHooks.cs`
- Create: `FW/tests/Darkraise.Imaging.Tests/Runtime/ConfigureTests.cs`

**Interfaces:**
- Consumes: Task 18's `Configure` doc.
- Produces: nothing new.

**Items:** 25

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 3 = 4

- [ ] **Step 1: Write the post-condition test**

Create `tests/Darkraise.Imaging.Tests/Runtime/ConfigureTests.cs`. It renames the whole process, so it runs in a collection with parallelization off (xUnit runs such a collection alone, after the parallel ones): an engine built by another test while the name is `cfg-agree` would otherwise take that name and lock a session directory under `%LOCALAPPDATA%\cfg-agree`, the row-38 leak again.

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

[CollectionDefinition(nameof(ConfigureTests), DisableParallelization = true)]
public sealed class ConfigureTestsCollection;

[Collection(nameof(ConfigureTests))]
public sealed class ConfigureTests
{
    [Fact]
    public void AfterConfigure_TheNameAndTheHooksAgree()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-cfg-").FullName;
        string marks = Path.Combine(dir, "marks.log");
        Environment.SetEnvironmentVariable("CFG_AGREE_MARKS", marks);
        try
        {
            ImagingProcess.Configure("cfg-agree");

            Assert.Equal("cfg-agree", ImagingProcess.ApplicationName);
            VerificationHooks.Mark("probe");
            Assert.True(File.Exists(marks), "the hooks did not follow the configured name");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CFG_AGREE_MARKS", null);
            ImagingProcess.Configure(ImagingProcess.DefaultApplicationName);
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
```

It passes before the change (it pins the ordering the change must keep); a deterministic red test for the race is not possible, because it needs two `Configure` calls interleaved inside the reload.

- [ ] **Step 2: Publish the name only after the hooks follow it, under one lock**

In `src/Darkraise.Imaging/ImagingProcess.cs`, add `private static readonly Lock s_gate = new();` after `private static string s_applicationName = DefaultApplicationName;`, and replace the body of `Configure` with:

```csharp
        ApplicationPaths.Validate(applicationName);
        // One lock for the exchange and the reload: two concurrent calls with different names would
        // otherwise leave the name and the hooks' prefix pointing at different applications. The hooks go
        // first, so a reader that sees the new name finds the hooks already on it.
        lock (s_gate)
        {
            if (string.Equals(s_applicationName, applicationName, StringComparison.Ordinal))
                return;
            Diagnostics.VerificationHooks.UseApplicationName(applicationName);
            Volatile.Write(ref s_applicationName, applicationName);
        }
```

In `src/Darkraise.Imaging/Diagnostics/VerificationHooks.cs`, wrap the bodies of `UseApplicationName` and of both `ResetForTests` overloads in `lock (s_gate) { … }` (a `System.Threading.Lock` is re-entrant, so the two-argument overload's call into the one-argument overload under the lock is safe). `Mark` keeps its own `lock (s_gate)`; the lock order is always `ImagingProcess.s_gate` then `VerificationHooks.s_gate`, and nothing takes them the other way round.

- [ ] **Step 3: Run the hooks' and the runtime's tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
timeout 900 $I --filter-namespace Darkraise.Imaging.Tests.Runtime | grep -aE '^\s+(total|failed):|^failed '
timeout 900 $I --filter-namespace Darkraise.Imaging.Tests.Diagnostics | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $I --filter-namespace Darkraise.Imaging.Tests.Recovery | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; all three `failed: 0`.

- [ ] **Step 4: darkfoto still builds, then format and commit (framework)**

Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging/ImagingProcess.cs src/Darkraise.Imaging/Diagnostics/VerificationHooks.cs tests/Darkraise.Imaging.Tests/Runtime/ConfigureTests.cs"
csharpier format $F
git add $F
git commit -m "fix(imaging): configure the name and hooks atomically"
```

---

### Task 21: Check the engine references only the shared framework

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 18

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Replace the name-prefix check**

A public-key-token check would not close row 18: `System.Drawing.Common` and the `System.Text.Json` NuGet package are signed with the same Microsoft keys as the shared framework. The check that does is "the assembly ships in the running shared framework", which `Darkraise.Imaging.Editor.Tests`' `EditorAssemblyTests` already uses for the editor.

In `tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`, replace the body of `ReferencesOnlyDotNet` (the name-prefix filter on `System`, `System.`, `Microsoft.Win32.` and `netstandard`) with:

```csharp
        var names = Imaging.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();

        Assert.NotEmpty(names);
        Assert.Empty(names.Where(name => !IsInSharedFramework(name)));
```

and add beside it:

```csharp
    // The running shared framework's directory, not a name prefix: a NuGet package named System.* (System.Drawing.Common)
    // carries the same public key token as the framework's own assemblies, so neither prefix nor token tells them apart.
    private static bool IsInSharedFramework(string assemblyName) =>
        File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), assemblyName + ".dll"));

    [Theory]
    [InlineData("System.Runtime", true)]
    [InlineData("netstandard", true)]
    [InlineData("System.Collections.Immutable", true)]
    [InlineData("System.Drawing.Common", false)]
    public void TheSharedFrameworkCheck_RefusesANuGetPackageNamedSystem(string name, bool expected) =>
        Assert.Equal(expected, IsInSharedFramework(name));
```

(`RuntimeEnvironment` is in `System.Runtime.InteropServices`, which the file already imports.)

- [ ] **Step 2: Run, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Architecture.ImagingAssemblyTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
csharpier format tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git add tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git commit -m "test(imaging): check references against the runtime"
```

Expected: the build filter prints nothing; `failed: 0`.

---

### Task 22: Report a plug-in's own failure as a failed open

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Formats/CodecRegistry.cs` (`Sniff`), `FW/src/Darkraise.Imaging/Formats/DocumentManager.Open.cs` (the plug-in decode)
- Modify: `FW/src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs` (docs)
- Test: `FW/tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the plug-in failure rule (Contracts): an exception from `Probe` or `Decode` other than `OperationCanceledException` and `FileFormatException` reaches the caller as a `FileFormatException` naming the plug-in's `FormatId`, with the original as `InnerException`.

**Items:** 46

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Append to `tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs` (inside the class):

```csharp
    private sealed class FaultyPlugin(bool probeThrows) : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Plugin;
        public string FormatId => "faulty";
        public ImmutableArray<string> Extensions { get; } = [".gi"];
        public bool AdvertisesEncode => false;

        public bool Probe(ReadOnlySpan<byte> header, string extension) =>
            probeThrows ? throw new InvalidOperationException("probe bug") : header.StartsWith(GiMagic);

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
            throw new InvalidOperationException("decode bug");
    }

    [Fact]
    public async Task AProbeThatThrows_FailsTheProbeAsAFormatError_AndSkipsLaterPlugins()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(new FaultyPlugin(probeThrows: true), gi);
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            var ex = await Assert.ThrowsAsync<FileFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("faulty", ex.Message, StringComparison.Ordinal);
            Assert.Equal(0, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADecodeThatThrows_FailsTheOpenAsAFormatError()
    {
        await using var engine = NewEngine(new FaultyPlugin(probeThrows: false));
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            var ex = await Assert.ThrowsAsync<FileFormatException>(() => engine.Documents.OpenAsync(path, ct: Ct));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("faulty", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
```

Build and run `PluginProbeTests`: expect these two to fail with `InvalidOperationException` (`Assert.ThrowsAsync` reports the type it got).

- [ ] **Step 2: Wrap the probe**

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs`, replace in `Sniff`

```csharp
        foreach (var plugin in _plugins)
            if (plugin.Format == FileFormat.Plugin && plugin.Probe(header, extension))
                return new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, NeedsDevelop: false, plugin.FormatId);
```

with

```csharp
        foreach (var plugin in _plugins)
        {
            if (plugin.Format != FileFormat.Plugin)
                continue;
            if (ProbeOrFail(plugin, header, extension))
                return new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, NeedsDevelop: false, plugin.FormatId);
        }
```

and add after `Sniff`:

```csharp
    // A plug-in is host code: its bug must reach every host as a failed open (a FileFormatException, which
    // every host already reports), not as an exception type a host's open path never expected.
    private static bool ProbeOrFail(IImageCodecPlugin plugin, ReadOnlySpan<byte> header, string extension)
    {
        try
        {
            return plugin.Probe(header, extension);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException))
        {
            throw new FileFormatException($"The '{plugin.FormatId}' plug-in failed while probing the file.", ex);
        }
    }
```

- [ ] **Step 3: Wrap the decode**

In `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs`, replace `plugin.Decode(bytes, sink, ct);` (inside `using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))` in the `if (plugin is not null)` branch) with:

```csharp
                    try
                    {
                        plugin.Decode(bytes, sink, ct);
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException))
                    {
                        throw new FileFormatException(
                            $"The '{plugin.FormatId}' plug-in failed while decoding the file.",
                            ex
                        );
                    }
```

- [ ] **Step 4: Say so in the plug-in contract**

In `src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs`:

1. In `Probe`'s summary, replace `it must not throw, because a throw fails the open and skips every plug-in registered after it.` with `it should not throw: a throw fails the open with a <see cref="FileFormatException"/> naming this plug-in, and skips every plug-in registered after it.`
2. Replace `Decode`'s summary with:

```csharp
    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read. Any other exception fails the open too,
    /// reaching the caller as a <see cref="FileFormatException"/> naming this plug-in, with the original as
    /// its inner exception; cancellation stays an <see cref="OperationCanceledException"/>.</summary>
```

- [ ] **Step 5: Run, check darkfoto, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
timeout 900 $I --filter-class Darkraise.Imaging.Tests.Formats.PluginProbeTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $I --filter-namespace Darkraise.Imaging.Tests.Formats | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; both `failed: 0`. Run the darkfoto build from Global Constraints (it prints nothing) and `Darkfoto.Engine.Native.Tests` (`total: 29`, `failed: 0`, `skipped: 1`: its WebP plug-in throws only `MalformedFileException`). Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging/Formats/CodecRegistry.cs src/Darkraise.Imaging/Formats/DocumentManager.Open.cs src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs"
csharpier format $F
git add $F
git commit -m "fix(imaging): report plug-in failures as format errors"
```

---

### Task 23: Pin the save's pin release and name its workers

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 47, 49

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Name the concurrency test's worker need (row 49)**

In `TheCallback_RunsOnAnEngineWorker_OverThePinnedRevision_WhileAnEditLandsMidSave`, replace `await using var engine = NewEngine();` with:

```csharp
        // Two workers at least: the save's Background worker blocks inside the callback on a Refine-lane
        // command, and that command needs a second worker to run on.
        await using var engine = NewEngine(workers: 2);
```

- [ ] **Step 2: Pin the release on the callback's failure paths (row 47)**

Append inside the class (add `using Darkraise.Imaging.Scheduling;` if absent; `engine.Workers` is internal and visible to this assembly, `HangGuard.Timeout` is in `Darkraise.Imaging.Tests`):

```csharp
    // TrySetException runs before the save job's finally, so the test waits for a Background job queued
    // behind the save on the one worker: it can only start once the save job has fully returned.
    private static async Task AfterTheSaveJobReturnsAsync(EngineRuntime engine)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Workers.Enqueue(EngineJob.FromAction(JobLane.Background, _ => done.SetResult()));
        await done.Task.WaitAsync(HangGuard.Timeout, Ct);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("io")]
    [InlineData("cancel")]
    public async Task AFailingCallback_ReleasesThePinnedRevision(string failure)
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { Enabled = false },
            }
        );
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        var revision = doc.CurrentRevision;
        int refs = revision.RefCount;
        int refsInsideCallback = 0;
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                engine.Documents.SaveAsync(
                    doc,
                    path,
                    Writing(
                        (_, _) =>
                        {
                            refsInsideCallback = revision.RefCount;
                            throw failure switch
                            {
                                "refusal" => new SaveRefusedException("Too large."),
                                "io" => new IOException("The disk is full."),
                                _ => new OperationCanceledException(),
                            };
                        }
                    ),
                    ct: Ct
                )
            );
            await AfterTheSaveJobReturnsAsync(engine);

            Assert.Equal(refs + 1, refsInsideCallback);
            Assert.Equal(refs, revision.RefCount);
        }
        finally
        {
            File.Delete(path);
        }
    }
```

These pass today and fail if the save job's `finally { pinned.Release(); }` is removed.

- [ ] **Step 3: Prove it can fail, run, format and commit**

Temporarily comment out `pinned.Release();` in `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`, build the imaging tests, run `--filter-class Darkraise.Imaging.Tests.Formats.FlattenedSaveTests` and expect the three new rows to fail; restore with `git -C C:/Repositories/Personal/darkraise-framework checkout -- src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`.

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.FlattenedSaveTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
csharpier format tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
git add tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
git commit -m "test(imaging): pin the save's pin release"
```

Expected: the build filter prints nothing; `failed: 0`.

---

### Task 24: Reject an ICC curve that evaluates to a non-finite value

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Color/IccProfileReader.cs`
- Test: `FW/tests/Darkraise.Imaging.Tests/Color/IccProfileReaderTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the owner's ruling for row 9 (Contracts, "Hostile ICC curves").

**Items:** 9

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Imaging.Tests/Color/IccProfileReaderTests.cs` (inside the class; `System.Buffers.Binary` is already imported):

```csharp
    // para-type1.icc's three TRC tags share one parametricCurveType payload. Patching the green tag's
    // function to 0 and its exponent to -1.0 makes the sample at x = 0 Pow(0, -1) = +Infinity.
    private static byte[] WithGreenCurvePayload(string fixture, params (int At, uint Value)[] patches)
    {
        byte[] bytes = IccFixtures.Bytes(fixture);
        int tagCount = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(128));
        for (int i = 0; i < tagCount; i++)
        {
            int entry = 132 + (i * 12);
            if (BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry)) != 0x67545243) // gTRC
                continue;
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry + 4));
            foreach (var (at, value) in patches)
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset + at), value);
            return bytes;
        }
        throw new InvalidOperationException($"{fixture} has no green curve tag.");
    }

    [Fact]
    public void AParametricCurveWithANegativeExponent_IsAMalformedProfile()
    {
        byte[] hostile = WithGreenCurvePayload("para-type1.icc", (8, 0u), (12, 0xFFFF0000u));

        var ex = Assert.Throws<MalformedFileException>(() => IccProfileReader.Read(hostile));
        Assert.Contains("non-finite", ex.Message, StringComparison.Ordinal);
    }
```

Build and run `IccProfileReaderTests`: expect this fact to fail (no exception is thrown).

- [ ] **Step 2: Reject the profile**

In `src/Darkraise.Imaging/Color/IccProfileReader.cs`, in `ReadToneCurve`, replace

```csharp
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)evaluate((float)i / TabulatedToneCurve.Samples);
```

with

```csharp
        for (int i = 0; i < samples.Length; i++)
        {
            float sample = (float)evaluate((float)i / TabulatedToneCurve.Samples);
            // A hostile parametric curve (a negative exponent, or one large enough to overflow) yields an
            // infinite sample and then NaN pixels. The profile is malformed, as an unreadable header is:
            // both embedded-profile readers catch that and open the document as sRGB.
            if (!float.IsFinite(sample))
                throw new MalformedFileException("An ICC tone curve evaluates to a non-finite value.");
            samples[i] = sample;
        }
```

- [ ] **Step 3: Run, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-namespace Darkraise.Imaging.Tests.Color | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
F="src/Darkraise.Imaging/Color/IccProfileReader.cs tests/Darkraise.Imaging.Tests/Color/IccProfileReaderTests.cs"
csharpier format $F
git add $F
git commit -m "fix(imaging): reject non-finite ICC tone curves"
```

Expected: the build filter prints nothing; `failed: 0`.

---

### Task 25: Fail a raw open before reading when no decoder exists

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Formats/DocumentManager.Open.cs` (`OpenRawAsync`)
- Test: `FW/tests/Darkraise.Imaging.Tests/Formats/RawDecoderSeamTests.cs`, `FW/tests/Darkraise.Imaging.Tests/Formats/DfpDevelopRoundTripTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 10

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Imaging.Tests/Formats/RawDecoderSeamTests.cs`, beside the existing no-decoder fact:

```csharp
    [Fact]
    public async Task WithNoDecoder_ARawOpenFailsBeforeTheFileIsRead()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        string missing = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-missing-{Guid.NewGuid():N}.arw");

        await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Documents.OpenRawAsync(missing, ct: TestContext.Current.CancellationToken)
        );
    }
```

Build and run `RawDecoderSeamTests`: expect it to fail with `FileNotFoundException` (the file is read before the decoder is checked).

- [ ] **Step 2: Check the decoder first**

In `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs`, in `OpenRawAsync`, after `ArgumentNullException.ThrowIfNull(path);`, add:

```csharp
            // Before the read and the hash: a build with no raw decoder refuses without touching the file.
            var decoder =
                _runtime.RawDecoder
                ?? throw new CodecUnavailableException("No camera raw decoder is available in this build.");
```

and inside `using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))` delete the three-line `var decoder = _runtime.RawDecoder ?? throw new CodecUnavailableException(…);` statement (the `color = decoder.DecodeCameraSpace(bytes, sink, ct);` line stays).

- [ ] **Step 3: Drop the dead arguments of the no-decoder .dfp fact**

In `tests/Darkraise.Imaging.Tests/Formats/DfpDevelopRoundTripTests.cs`, add beside the existing `RawDocumentWith` overloads:

```csharp
    private static DevelopTestHarness RawDocumentWith(RawCameraColor camera, bool withRawDecoder) =>
        RawDocumentWith(camera, withRawDecoder, "C:/photos/IMG_0001.ARW", new string('a', 64));
```

and in `ARawSectionWithNoPersistedCamera_AndNoDecoder_TakesTheUnusableCameraExit`, replace the four-argument call `RawDocumentWith(ACorpusShapedCamera(), withRawDecoder: false, "C:/photos/IMG_0001.ARW", new string('a', 64))` with `RawDocumentWith(ACorpusShapedCamera(), withRawDecoder: false)` (the helper that writes the manifest takes its own path and hash, so the seeded pair never reached the file).

- [ ] **Step 4: Run, check darkfoto, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
timeout 900 $I --filter-class Darkraise.Imaging.Tests.Formats.RawDecoderSeamTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $I --filter-class Darkraise.Imaging.Tests.Formats.DfpDevelopRoundTripTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
F="src/Darkraise.Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Imaging.Tests/Formats/RawDecoderSeamTests.cs tests/Darkraise.Imaging.Tests/Formats/DfpDevelopRoundTripTests.cs"
csharpier format $F
git add $F
git commit -m "fix(imaging): refuse a raw open before reading it"
```

Expected: the build filter prints nothing; both `failed: 0`.

---

### Task 26: Label plug-in rows and probes as plug-ins

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Formats/FormatTypes.cs` (`CodecSource`), `FW/src/Darkraise.Imaging/Formats/CodecRegistry.cs`
- Test: `FW/tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs`, `FW/tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`

**Interfaces:**
- Consumes: Task 22's `Sniff`.
- Produces: `CodecSource.Plugin` (Contracts).

**Items:** 10

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Make the tests expect the plug-in label**

Change `CodecSource.BuiltIn` to `CodecSource.Plugin` in the assertions about plug-in rows and plug-in probes: `tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs:38` and `:83`, and `tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs:94` (read each line first: change only an assertion about a row or probe result a plug-in produced; `PsdCodecTests.cs:257` and `OpenAsyncTests.cs:263,268` are genuinely built-in and stay). Build: expect CS0117 (`CodecSource` has no `Plugin`).

- [ ] **Step 2: Add the member and use it**

In `src/Darkraise.Imaging/Formats/FormatTypes.cs`, append `Plugin,` after `WicStoreExtension,` in `CodecSource` (appended, so the existing values keep their numbers), with the doc comment `/// <summary>Decoded by a host's <see cref="IImageCodecPlugin"/>.</summary>` above it.

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs`:

1. In `Compose`, change the plug-in rows' `CodecSource.BuiltIn,` (the `new CodecDescriptor(` inside `plugins.Select(`) to `CodecSource.Plugin,`.
2. In `Sniff`, change the plug-in probe's `new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, …)` to `CodecSource.Plugin`, and the RIFF/WebP probe's `new ProbeResult(FileFormat.WebP, CodecSource.BuiltIn, NeedsDevelop: false)` to `CodecSource.Plugin` (WebP decodes only through a plug-in since phase 1a; without one the open fails with `CodecUnavailableException`).

Then search for any other reader that compares against `BuiltIn`:

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -rn 'CodecSource\.' src ../darkfoto/src --include=*.cs | grep -v 'FormatTypes.cs'
```

Expected: only the `CodecRegistry.cs` construction sites (no `src` code reads `Source`).

- [ ] **Step 3: Run, check darkfoto, format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-namespace Darkraise.Imaging.Tests.Formats | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `failed: 0` (a failing WebP test that asserts `BuiltIn` on a WebP probe is the same relabel: change it and name it in the report). Run the darkfoto build from Global Constraints (it prints nothing), then:

```bash
cd C:/Repositories/Personal/darkraise-framework
F=$(git status --short -- src tests | awk '{print $2}')
csharpier format $F
git add $F
git commit -m "fix(imaging): label plug-in codecs as plug-ins"
```

---

### Task 27: Write whole bands straight to the tiles

**Files:**
- Modify: `FW/src/Darkraise.Imaging/Formats/Ingest/TileRasterSink.cs`
- Test: `FW/tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing (the sink's output is byte-identical).

**Items:** 10

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the characterization tests**

Append to `tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkTests.cs` (inside the class; `BandLoop` and `NewStore` are its helpers):

```csharp
    [Theory]
    [InlineData(300, 600, 600)]
    [InlineData(256, 512, 512)]
    [InlineData(300, 700, 256)]
    [InlineData(300, 700, 100)]
    public void WholeBandsInFewCalls_WriteTheTilesTheBandLoopWrites(int width, int height, int rowsPerCall)
    {
        var format = TileFormat.Bgra8;
        int stride = width * format.BytesPerPixel;
        var pixels = new byte[stride * height];
        new Random(width + height + rowsPerCall).NextBytes(pixels);
        var store = NewStore();
        var expected = BandLoop(store, new SizeI(width, height), format, pixels, stride, out var expectedDelta);
        using var sink = new TileRasterSink(store);
        sink.Begin(new SizeI(width, height), format);
        for (int y = 0; y < height; y += rowsPerCall)
        {
            int rows = Math.Min(rowsPerCall, height - y);
            sink.WriteRows(y, rows, pixels.AsSpan(y * stride, rows * stride), stride);
        }
        var actual = sink.Complete(out var actualDelta);
        try
        {
            for (int ty = 0; ty * 256 < height; ty++)
            for (int tx = 0; tx * 256 < width; tx++)
            {
                using var a = expected.ReadTile(new TileIndex(tx, ty));
                using var b = actual.Surface.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs");
            }
        }
        finally
        {
            expectedDelta.ReleaseAfters();
            actualDelta.ReleaseAfters();
        }
    }
```

Run `TileRasterSinkTests` now: all rows pass (they pin today's output; the change must keep it).

- [ ] **Step 2: Pass an aligned whole band straight through**

In `src/Darkraise.Imaging/Formats/Ingest/TileRasterSink.cs`, replace the row loop at the end of `WriteRows`

```csharp
        for (int row = 0; row < rowCount; row++)
        {
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
            _bandFill++;
            _nextRow++;
            if (_bandFill == BandRows)
                Flush();
        }
```

with

```csharp
        int row = 0;
        while (row < rowCount)
        {
            // A whole tile-aligned band from a decoder that already holds the rows contiguously at the
            // image's own stride goes straight to the tiles: the copy into _band would only be read back.
            // A padded stride keeps the copy, because WriteBands derives the width from the stride.
            if (_bandFill == 0 && stride == _stride && rowCount - row >= BandRows)
            {
                SurfaceIngest.WriteBands(_writer, pixels.Slice(row * stride, BandRows * stride), _bandY, BandRows, stride, _format);
                _bandY += BandRows;
                _nextRow += BandRows;
                row += BandRows;
                continue;
            }

            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
            _bandFill++;
            _nextRow++;
            row++;
            if (_bandFill == BandRows)
                Flush();
        }
```

Update the class summary's last sentence to `…exactly the calls every decoder made before the seam, so a decoded surface is byte-identical to what it was; a whole aligned band skips the band buffer.`

- [ ] **Step 3: Run the sink, the open paths and the raw tests**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
I=tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
timeout 900 $I --filter-class Darkraise.Imaging.Tests.Formats.TileRasterSinkTests | grep -aE '^\s+(total|failed):|^failed '
timeout 1800 $I --filter-namespace Darkraise.Imaging.Tests.Formats | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
dotnet build-server shutdown
```

Expected: both build filters print nothing; both imaging runs `failed: 0`; Native `total: 29`, `failed: 0`, `skipped: 1` (its raw and WebP decodes feed whole bands through this path).

- [ ] **Step 4: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F="src/Darkraise.Imaging/Formats/Ingest/TileRasterSink.cs tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkTests.cs"
csharpier format $F
git add $F
git commit -m "perf(imaging): write whole decoded bands directly"
```

---

### Task 28: Clear the editor's documentation-comment warnings

**Files:**
- Modify: the editor source files the documentation build names (best-effort list below)

**Interfaces:**
- Consumes: Tasks 3 to 17 (the editor's final shape).
- Produces: nothing.

**Items:** 43

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: List the warnings**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj -c Release -v q -nologo -p:GenerateDocumentationFile=true -p:TreatWarningsAsErrors=false 2>&1 | grep -oE '[A-Za-z0-9_./\\-]+\.cs\([0-9]+,[0-9]+\): warning CS(1574|0419|1734|1587|1572|1573|1580|1584|1658)[^[]*' | awk '!s[$0]++' > C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/doc-warnings.txt
wc -l < C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/doc-warnings.txt
dotnet build-server shutdown
```

Expected: a count near 40 (17 CS1574 and 23 others were counted in phase 2b; Tasks 3 to 17 may have moved a few). CS1591 (a public member with no comment) is not part of this row and is not listed.

- [ ] **Step 2: Fix each warning by its kind**

Read `doc-warnings.txt` and fix every line, using this inspection (best effort, not a compiler result) as the guide:

- **CS1574, a cref naming a darkfoto type the editor cannot see:** `ChoicePromptDialog` at `Dialogs/RotateArbitraryDialog.cs` (3 sites), `Dialogs/TextPromptDialog.cs` (3) and `Dialogs/ExportAsDialog.View.cs` (1); `OpenRouter.OpenAsync` at `PlaceFileCommand.cs`. Replace each `<see cref="…"/>` with `<c>…</c>` text naming the same thing ("darkfoto's ChoicePromptDialog").
- **CS1574, a cref the file cannot resolve:** `ImmutableArray{T}` at `Panels/PropertiesPanelView.cs` (write `System.Collections.Immutable.ImmutableArray{T}`); `PaintsOverlay` at `Tools/ShapesToolController.cs` (write `IToolController.PaintsOverlay`).
- **CS0419, an ambiguous cref to an overloaded member:** `ApplyView` at `Canvas/CanvasControl.cs` (2 sites, write `ApplyView(CanvasViewState)`); `ExportAsDialog.ExportAsync` at `Dialogs/ImageSizeDialog.cs` (name the overload's parameter types).
- **CS1734, a paramref to a name that is not a parameter:** `validate` at `Dialogs/TextPromptDialog.cs` and `editInEditor` at `Panels/DevelopPanelView.cs` (write `<c>validate</c>` / `<c>editInEditor</c>`, or `<paramref>` the parameter actually meant).
- **CS1587, a doc comment on a positional record parameter:** the `ToolContext(...)` parameter list in `Tools/IToolController.cs` (14 blocks), `ToolRailView.cs` (2) and `Tools/TypeToolController.cs` (1). Move each block's text into a `<param name="…">` tag in the record's own summary comment, and delete the `///` lines from inside the parameter list.
- **Anything else listed:** fix it the way the compiler message says.

Change no code, only comments.

- [ ] **Step 3: Rebuild until the list is empty**

Repeat Step 1's command. Expected: `0`. Then build normally (the documentation file stays off; spec §12.4 of the editor design turns it on only when the editor ships its XML docs):

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-namespace Darkraise.Imaging.Editor.Tests.Tools | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `failed: 0`.

- [ ] **Step 4: Format and commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
F=$(git status --short -- src | awk '{print $2}')
csharpier format $F
git add $F
git commit -m "docs(editor): resolve documentation-comment warnings"
```

---

### Task 29: Correct darkfoto's comments from the retired separation gate

**Files:**
- Modify: `DF/tests/Darkfoto.App.Tests/AssemblyRefInspectorNegativeTests.cs`
- Modify: `DF/tests/Directory.Build.props`, `DF/tests/Darkfoto.Verification.Core/CrashInjectionRunner.cs`, `DF/tests/Darkfoto.Verification.Core/SessionPlayer.cs`, `DF/tests/Darkfoto.Verification.Tests/Recovery/CrashInjectionAttribute.cs` (comments)
- Modify: `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, `DF/tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs`, `DF/tests/Darkfoto.Verification.Tests/AssemblyRefInspectorTests.cs` (the unused `check-refs` command)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 16

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Make the negative-direction test prove the Win32UI reference again**

In `DF/tests/Darkfoto.App.Tests/AssemblyRefInspectorNegativeTests.cs`, replace the summary with:

```csharp
/// <summary>
/// Proves AssemblyRefInspector is not vacuous in the positive direction: Darkfoto.App genuinely uses a
/// Darkraise.Win32UI type (see Program.cs), so the inspector must report that reference. An inspector bug
/// that reported no references for every assembly would otherwise go unnoticed.
/// </summary>
```

and change `AssemblyRefInspector.HasReferenceWithPrefix(appAssembly, "Darkraise"),` to `AssemblyRefInspector.HasReferenceWithPrefix(appAssembly, "Darkraise.Win32UI"),` (the bare `"Darkraise"` prefix is now satisfied by `Darkraise.Imaging` alone).

- [ ] **Step 2: Correct the four stale comments**

1. `DF/tests/Directory.Build.props`: replace `Darkfoto.Engine is [assembly: SupportedOSPlatform("windows")]).` with `Darkraise.Imaging is [assembly: SupportedOSPlatform("windows")]).`
2. `DF/tests/Darkfoto.Verification.Core/CrashInjectionRunner.cs:61-62`: replace `// ScanAsync/RecoverAsync. Darkraise-free: it references no UI/framework project and locates the victim dll` / `// by path, so Verification.Core and Engine.Tests stay Darkraise-free at compile time (NFR-18).` with `// ScanAsync/RecoverAsync. It references no UI project and locates the victim dll by path, so the harness` / `// never links Darkraise.Win32UI.`
3. `DF/tests/Darkfoto.Verification.Core/SessionPlayer.cs`: replace `// sketch). Darkraise-free: the caller supplies the EngineRuntime, so this type touches only the` / `// engine's public surface.` with `// sketch). The caller supplies the EngineRuntime, so this type touches only the engine's public surface.`
4. `DF/tests/Darkfoto.Verification.Tests/Recovery/CrashInjectionAttribute.cs:5-8`: replace the four comment lines with:

```csharp
// The crash-injection suite spawns a Darkraise-built dfverify.dll victim and is slow, so the commit job
// excludes it from the Verification.Tests run (--filter-not-trait "Category=CrashInjection"). Trait
// exclusion is not a skip: the tests are simply not collected there.
```

- [ ] **Step 3: Remove the unused check-refs command**

`check-refs` has no caller outside historical docs (`grep -rn check-refs DF --include=*.ps1 --include=*.yml --include=*.cs` names only `DfverifyProgram.cs`). In `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs`:

1. Delete the dispatch arm `"check-refs" => CheckRefs(rest, stdout), // implemented in Task 15`.
2. Delete the whole `private static int CheckRefs(string[] rest, TextWriter stdout)` method.
3. In the usage string, delete `check-refs|`.
4. In `SmokeEngine`, replace `// Stage 0: codec/lcms2/libwebp init lands with the engine in Stage 2/5; here we prove the AOT exe runs.` with `// Proves the AOT exe runs.`

Then delete `AssemblyRefInspector.ReferencesNamed` (its only caller was `CheckRefs`) from `DF/tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs`, and its fact `ReferencesNamed_ReturnsOnlyTheListedReferencesPresent` from `DF/tests/Darkfoto.Verification.Tests/AssemblyRefInspectorTests.cs`.

```bash
cd C:/Repositories/Personal/darkfoto
grep -rnE 'NFR-18|Darkraise-free|check-refs|ReferencesNamed|lcms2' src tests build .github --include=*.cs --include=*.props --include=*.ps1 --include=*.yml
```

Expected: no output.

- [ ] **Step 4: Build, run and prove the inspector test can fail**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.AssemblyRefInspectorNegativeTests | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-class Darkfoto.Verification.Tests.AssemblyRefInspectorTests | grep -aE '^\s+(total|failed):'
timeout 300 tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe 2>&1 | head -2
dotnet build-server shutdown
```

Expected: the build filter prints nothing; both classes `failed: 0`; dfverify's usage line no longer lists `check-refs`. (The namespace of `AssemblyRefInspectorTests` is whatever its file declares; read it before running if the filter reports `total: 0`.) Then change the prefix in Step 1 to `"Darkraise.Win32UX"`, rebuild `tests/Darkfoto.App.Tests`, expect `failed: 1`, and restore it.

- [ ] **Step 5: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F="tests/Darkfoto.App.Tests/AssemblyRefInspectorNegativeTests.cs tests/Directory.Build.props tests/Darkfoto.Verification.Core/CrashInjectionRunner.cs tests/Darkfoto.Verification.Core/SessionPlayer.cs tests/Darkfoto.Verification.Tests/Recovery/CrashInjectionAttribute.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs tests/Darkfoto.Verification.Tests/AssemblyRefInspectorTests.cs"
csharpier format $(echo $F | tr ' ' '\n' | grep '\.cs$')
git commit -m "chore(tests): retire the separation-gate leftovers" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 30: Pin the application name the shipped app configures

**Files:**
- Modify: `DF/tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 22

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Write the fact**

Append inside `ApplicationNameTests` (its usings already include `Darkfoto.Verification`, `Darkraise.Imaging` and `Xunit`; `SmokeRunner` resolves through the `Darkfoto.App` namespace, as in `DiagnosticsTests.cs`):

```csharp
    // The module initializer already configured "darkfoto", so ThisProcess_RunsAsDarkfoto above cannot see
    // a typo in Program.cs. Running the shipped entry point's own configuration and reading the name back
    // can: a wrong literal there changes the name.
    [Fact]
    public void SmokeRunner_ConfiguresTheEngineWithTheNameDarkfotoProcessDeclares()
    {
        try
        {
            int exit = SmokeRunner.Run(["--verify-smoke"], new StringWriter());

            Assert.Equal(0, exit);
            Assert.Equal(DarkfotoProcess.ApplicationName, ImagingProcess.ApplicationName);
        }
        finally
        {
            DarkfotoProcess.Configure();
        }
    }
```

- [ ] **Step 2: Run it, prove it can fail, then commit**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Diagnostics.ApplicationNameTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `failed: 0`. Change `ImagingProcess.Configure("darkfoto");` in `DF/src/Darkfoto.App/Program.cs` to `ImagingProcess.Configure("darkfot");`, rebuild, run the class and expect `failed: 1`; restore it with `git -C C:/Repositories/Personal/darkfoto checkout -- src/Darkfoto.App/Program.cs`, rebuild, run again (`failed: 0`). Then:

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs
git commit -m "test(app): pin the shipped application name" -- tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 31: Redirect the App suite's recovery root

**Files:**
- Modify: `DF/tests/Darkfoto.App.Tests/TempHygieneInitializer.cs`
- Modify: `DF/tests/Darkfoto.App.Tests/Desktop/GuiVerifyGateTests.cs`
- Create: `DF/tests/Darkfoto.App.Tests/Diagnostics/TestRecoveryRootRedirectTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 38

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

Create `DF/tests/Darkfoto.App.Tests/Diagnostics/TestRecoveryRootRedirectTests.cs`:

```csharp
using Darkfoto.Verification;
using Darkraise.Imaging;
using Xunit;

namespace Darkfoto.App.Tests.Diagnostics;

public sealed class TestRecoveryRootRedirectTests
{
    [Fact]
    public async Task AnEngineHere_LocksItsSessionUnderTheSuitesRedirect_NotTheUsersProfile()
    {
        string name = DarkfotoProcess.ApplicationName;
        string realRoot = ApplicationPaths.DefaultRecoveryRoot(name);
        string? redirected = Environment.GetEnvironmentVariable(ApplicationPaths.RecoveryRootVariable(name));

        Assert.NotNull(redirected);
        Assert.Contains("darkfoto-test-recovery", redirected, StringComparison.Ordinal);

        string scratch = Directory.CreateTempSubdirectory("darkfoto-recoveryroot-").FullName;
        try
        {
            await using var engine = EngineRuntime.Create(
                new EngineOptions
                {
                    ScratchDirectory = scratch,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                }
            );

            Assert.True(Directory.Exists(Path.Combine(redirected, engine.SessionId)));
            Assert.False(Directory.Exists(Path.Combine(realRoot, engine.SessionId)));
        }
        finally
        {
            try
            {
                Directory.Delete(scratch, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
```

Build and run the class: expect it to fail at `Assert.NotNull(redirected)` (or at the `Contains`, if a GuiVerify type's guarded initializer ran first).

- [ ] **Step 2: Redirect it in the one initializer the suite already has**

Replace `DF/tests/Darkfoto.App.Tests/TempHygieneInitializer.cs`'s class (keep its usings, adding `using Darkraise.Imaging;`) with:

```csharp
/// <summary>
/// Sweeps darkfoto's stale <c>%TEMP%</c> leftovers once at assembly load, the same backstop
/// <c>Darkraise.Imaging.Tests.TestRecoveryRootInitializer</c> and <c>Darkfoto.GuiVerify</c>'s
/// <c>RecoveryRootInitializer</c> install, then points every engine this suite builds at a recovery root of
/// its own, so a test engine never locks a session directory under the person's real
/// <c>%LOCALAPPDATA%\darkfoto\recovery</c>. One initializer for both, because module-initializer order within
/// an assembly is not guaranteed and the sweep must read the inherited variable before it is replaced.
///
/// <para>
/// This suite is also the single largest producer of what the sweep collects: most call sites reach
/// <c>ShellComposition.Create()</c> without an <c>appDataDir</c>, and each one used to leave a
/// <c>darkfoto-shell-*</c> directory behind until <c>ShellComposition</c> started disposing the directory
/// it created.
/// </para>
/// </summary>
internal static class TempHygieneInitializer
{
    private static string? s_root;

    [ModuleInitializer]
    internal static void Sweep()
    {
        DarkfotoProcess.Configure();
        TempHygiene.SweepInBackground(DarkfotoProcess.TempHygiene);

        // "darkfoto-test-recovery" is one of DarkfotoProcess.TempHygiene's containers, so a later run's
        // sweep collects a root a crashed run left behind.
        string root = Path.Combine(Path.GetTempPath(), "darkfoto-test-recovery", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(ApplicationPaths.RecoveryRootVariable(DarkfotoProcess.ApplicationName), root);
        s_root = root;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => TryDeleteOwnRoot();
    }

    private static void TryDeleteOwnRoot()
    {
        if (s_root is not { Length: > 0 } root)
            return;
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
```

Confirm `darkfoto-test-recovery` is one of the containers: `grep -n 'darkfoto-test-recovery' DF/tests/Darkfoto.Verification.Core/DarkfotoProcess.cs` prints a line.

- [ ] **Step 3: Keep GuiVerify on its own root**

`GuiVerifyGateTests` starts GuiVerify as a child process, which would now inherit this suite's root; GuiVerify's own recovery check expects its harness root. In `DF/tests/Darkfoto.App.Tests/Desktop/GuiVerifyGateTests.cs`, after the `var psi = new ProcessStartInfo(exe) { … };` initializer, add:

```csharp
        // The suite's own recovery redirect (TempHygieneInitializer) is not GuiVerify's: its recovery check
        // expects the root its own initializer chooses.
        psi.Environment.Remove(ApplicationPaths.RecoveryRootVariable(DarkfotoProcess.ApplicationName));
```

adding `using Darkraise.Imaging;` and `using Darkfoto.Verification;` if absent.

- [ ] **Step 4: Run, and count the real root before and after**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
before=$(ls "$LOCALAPPDATA/darkfoto/recovery" | wc -l)
timeout 600 $A --filter-class Darkfoto.App.Tests.Diagnostics.TestRecoveryRootRedirectTests | grep -aE '^\s+(total|failed):'
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):'
after=$(ls "$LOCALAPPDATA/darkfoto/recovery" | wc -l)
echo "recovery dirs before=$before after=$after"
timeout 1800 $A --filter-namespace Darkfoto.App.Tests.Desktop | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the build filter prints nothing; the redirect test and the Shell namespace `failed: 0`; `after` equals `before` (row 38's acceptance: the Shell namespace builds dozens of engines); the Desktop namespace `failed: 0` alone (it opens a real window: nothing else running).

- [ ] **Step 5: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F="tests/Darkfoto.App.Tests/TempHygieneInitializer.cs tests/Darkfoto.App.Tests/Desktop/GuiVerifyGateTests.cs tests/Darkfoto.App.Tests/Diagnostics/TestRecoveryRootRedirectTests.cs"
csharpier format $F
git add $F
git commit -m "test(app): redirect the suite's recovery root" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 32: Assert the scrub row's profiles, not its timings

**Files:**
- Modify: `DF/tests/Darkfoto.Benchmarks/DevelopRawProfileScrubBench.cs`
- Modify: `DF/tests/Darkfoto.App.Tests/BenchmarkHarnessDevelopRawProfileScrubRowTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `DevelopRawProfileScrubBench.WithTablesProfileHasTables`, `NoTablesProfileHasTables`, `WithTablesProfileResolutions`, `NoTablesProfileResolutions` (test-only proof, darkfoto).

**Items:** 40

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Record what each pass resolved**

In `DF/tests/Darkfoto.Benchmarks/DevelopRawProfileScrubBench.cs`:

1. Beside `public double? NoTablesMeanMs { get; private set; }`, add:

```csharp
    /// <summary>
    /// Test-only proof that each measured pass developed through its own profile: the with-tables pass's
    /// profile carries colour tables, the without-tables pass's does not, and each pass's resolver was asked.
    /// </summary>
    public bool? WithTablesProfileHasTables { get; private set; }

    public bool? NoTablesProfileHasTables { get; private set; }

    public int? WithTablesProfileResolutions { get; private set; }

    public int? NoTablesProfileResolutions { get; private set; }
```

2. In `Measure()`, after `NoTablesMeanMs = withoutResult.Mean;`, add:

```csharp
        WithTablesProfileHasTables = withResult.ProfileHasTables;
        NoTablesProfileHasTables = withoutResult.ProfileHasTables;
        WithTablesProfileResolutions = withResult.ProfileResolutions;
        NoTablesProfileResolutions = withoutResult.ProfileResolutions;
```

3. Add two members at the end of `PassResult`: `double ExposureRange,` becomes `double ExposureRange,` followed by `bool ProfileHasTables,` and `int ProfileResolutions`.
4. In `RunPass`, append to the `return new PassResult(` arguments after `maxEv - minEv`:

```csharp
                maxEv - minEv,
                profile.HueSatMap1 is not null || profile.HueSatMap2 is not null || profile.LookTable is not null,
                resolver.Resolutions
```

5. Replace `FixedProfileResolver`'s `Resolve` expression body with a counting body:

```csharp
        private int _resolutions;

        public int Resolutions => Volatile.Read(ref _resolutions);

        public CameraProfileSelection? Resolve(
            string contentSha256Query,
            long? byteLength_,
            string? make,
            string? model
        )
        {
            if (!string.Equals(contentSha256Query, contentSha256, StringComparison.Ordinal))
                return null;
            Interlocked.Increment(ref _resolutions);
            return new CameraProfileSelection(profile, contentSha256, byteLength);
        }
```

- [ ] **Step 2: Assert the cause instead of the timing comparison**

In `DF/tests/Darkfoto.App.Tests/BenchmarkHarnessDevelopRawProfileScrubRowTests.cs`, replace the comment that begins `// The tables' cost is what this row exists to measure,` and the `Assert.True(row.WithTablesMeanMs!.Value > row.NoTablesMeanMs!.Value, …);` statement under it with:

```csharp
        // Each pass developed through its own profile: the with-tables pass a profile carrying colour tables,
        // the without-tables pass the stripped one, each asked of its own resolver. The tables' cost is a
        // reported number (the row's INFO line), not something a 2-step fixture can rank under load.
        Assert.True(row.WithTablesProfileHasTables);
        Assert.False(row.NoTablesProfileHasTables);
        Assert.True(row.WithTablesProfileResolutions > 0, "the with-tables pass never asked its resolver");
        Assert.True(row.NoTablesProfileResolutions > 0, "the without-tables pass never asked its resolver");
```

and update the class or method comment at its top that names the timing comparison (lines 20-24) to say it catches "a resolver that failed to resolve either profile, or resolved both to the same one" through these four values.

- [ ] **Step 3: Run it twice under load and once alone, and prove it can fail**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
A=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 900 $A --filter-class Darkfoto.App.Tests.BenchmarkHarnessDevelopRawProfileScrubRowTests | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `failed: 0`. If `…Resolutions > 0` fails, the pipeline does not ask the resolver once per pass: delete those two assertions, keep the `HasTables` pair, and say so in the report. Then, as a mutation, change `var withoutResult = RunPass(rawPath, withoutTables);` to `var withoutResult = RunPass(rawPath, withTables);`, rebuild and expect `failed: 1`; restore it.

- [ ] **Step 4: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F="tests/Darkfoto.Benchmarks/DevelopRawProfileScrubBench.cs tests/Darkfoto.App.Tests/BenchmarkHarnessDevelopRawProfileScrubRowTests.cs"
csharpier format $F
git commit -m "test(bench): assert the scrub row's profiles" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 33: Raise GuiVerify's window reliably, and name what holds the foreground

**Files:**
- Modify: `DF/tests/Darkfoto.GuiVerify/WindowCapture.cs`, `DF/tests/Darkfoto.GuiVerify/Native.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

**Items:** 41

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Add the three Win32 calls**

In `DF/tests/Darkfoto.GuiVerify/Native.cs`, beside `GetForegroundWindow`, add:

```csharp
    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BringWindowToTop(IntPtr hWnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetWindowText(IntPtr hWnd, [Out] char[] lpString, int nMaxCount);
```

- [ ] **Step 2: Retry the raise, then name the holder when it still fails**

In `DF/tests/Darkfoto.GuiVerify/WindowCapture.cs`, in `RaiseAndVerify`, replace

```csharp
        bool raised = Native.SetForegroundWindow(hwnd);
        IntPtr foreground = Native.GetForegroundWindow();
        if (foreground != hwnd)
            throw new CaptureUnreliableException(
                $"the host window 0x{hwnd:X} is not in the foreground — GetForegroundWindow returned "
                    + $"0x{foreground:X} and SetForegroundWindow returned {raised}. Anything overlapping "
                    + "the host would be captured instead of it, so no assertion about these pixels "
                    + "would mean what it says."
            );
```

with

```csharp
        bool raised = Native.SetForegroundWindow(hwnd);
        IntPtr foreground = Native.GetForegroundWindow();
        if (foreground != hwnd)
        {
            raised = ForceForeground(hwnd);
            foreground = Native.GetForegroundWindow();
        }
        if (foreground != hwnd)
            throw new CaptureUnreliableException(
                $"the host window 0x{hwnd:X} is not in the foreground — GetForegroundWindow returned "
                    + $"0x{foreground:X} ({Describe(foreground)}) and SetForegroundWindow returned {raised}, "
                    + "after one retry with a synthetic key and joined input. Anything overlapping the host "
                    + "would be captured instead of it, so no assertion about these pixels would mean what "
                    + "it says."
            );
```

and add after `RaiseAndVerify`:

```csharp
    // Windows grants SetForegroundWindow only to a process that received the last input event, among a few
    // other rules, and a test host launched minutes after the last keystroke has none of them. A synthetic
    // key makes this process the last to receive input; F24 has no binding, so unlike Alt it opens no menu in
    // whatever holds the foreground. Joining the holder's input queue is the documented second resort.
    private static bool ForceForeground(IntPtr hwnd)
    {
        const ushort VkF24 = 0x87;
        int size = Marshal.SizeOf<Native.INPUT>();
        var down = new Native.INPUT { type = Native.INPUT_KEYBOARD, ki = new Native.KEYBDINPUT { wVk = VkF24 } };
        var up = new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            ki = new Native.KEYBDINPUT { wVk = VkF24, dwFlags = Native.KEYEVENTF_KEYUP },
        };
        Native.SendInput(2, [down, up], size);
        if (Native.SetForegroundWindow(hwnd) && Native.GetForegroundWindow() == hwnd)
            return true;

        IntPtr holder = Native.GetForegroundWindow();
        uint holderThread = holder == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(holder, out _);
        uint thisThread = Native.GetCurrentThreadId();
        bool attached = holderThread != 0 && holderThread != thisThread && Native.AttachThreadInput(thisThread, holderThread, true);
        try
        {
            Native.BringWindowToTop(hwnd);
            return Native.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
                Native.AttachThreadInput(thisThread, holderThread, false);
        }
    }

    private static string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero)
            return "no window";
        Native.GetWindowThreadProcessId(window, out uint pid);
        var title = new char[256];
        int length = Native.GetWindowText(window, title, title.Length);
        string process;
        try
        {
            using var owner = System.Diagnostics.Process.GetProcessById((int)pid);
            process = owner.ProcessName;
        }
        catch (ArgumentException)
        {
            process = "exited";
        }
        return $"pid {pid} {process}, \"{new string(title, 0, Math.Max(length, 0))}\"";
    }
```

- [ ] **Step 3: Build, run GuiVerify alone, then the whole sequence**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/app-sequence.sh
dotnet build-server shutdown
```

With nothing else running. Expected: the build filter prints nothing; GuiVerify `57/57 passed` (or the count Task 1 recorded); in the sequence, `Darkfoto.App.Tests.Desktop` `failed: 0`. If Desktop still fails in the sequence, the exception now names the window holding the foreground: copy that text into the report as row 41's evidence, rerun Desktop alone, and continue (the row stays `verify` with that evidence; Task 37 records it).

- [ ] **Step 4: Format and commit (darkfoto)**

```bash
cd C:/Repositories/Personal/darkfoto
F="tests/Darkfoto.GuiVerify/WindowCapture.cs tests/Darkfoto.GuiVerify/Native.cs"
csharpier format $F
git commit -m "fix(guiverify): retry the foreground raise" -- $F
git show --stat HEAD | grep -c '\.claude/'
```

Expected: the last command prints `0`.

---

### Task 34: Show the pre-move .dfp fixtures predate phase 1b

**Files:**
- None committed (a throwaway darkfoto worktree under `T`, removed at the end; this is the one place a worktree is right, because the build needs darkfoto's own engine at `3a709ee8`, not the framework).

**Interfaces:**
- Consumes: nothing.
- Produces: row 12's evidence, recorded in Task 37.

**Items:** 12

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

- [ ] **Step 1: Build and run the fixtures' test at 3a709ee8**

`PreMoveDfpTests` did not exist at `3a709ee8`: it and its fixtures arrived in `e9583515`, the test's last edit is `9cc9ad60`. `Darkfoto.Engine.Tests` at `3a709ee8` references only darkfoto's own `Darkfoto.Engine` and `Darkfoto.Verification.Core`, never the framework, so the worktree builds that one project alone. The test files compile there: their only dependencies are `EngineRuntime` and `GpuMode` (in `Darkfoto.Engine` at `3a709ee8`, `src/Darkfoto.Engine/EngineOptions.cs:3`), the `Darkfoto.Engine.Gpu` namespace (`Gpu/ITileAccelerator.cs:4`), `Png.Decode` (`tests/Darkfoto.Verification.Core/Png.cs:10`) and `SystemFontDependentAttribute` (`tests/Darkfoto.Engine.Tests/Text/`), all present at that commit (`git grep`, 2026-10-07) (never `darkfoto.sln`, which needs a framework at a path the worktree does not have).

```bash
DF=C:/Repositories/Personal/darkfoto
WT=C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/df-3a709ee8
git -C "$DF" worktree add --detach "$WT" 3a709ee8
cd "$WT"
git checkout 9cc9ad60 -- tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs assets/verification/corpus/dfp-premove
stat -c '%s %n' assets/verification/corpus/dfp-premove/raster.dfp
timeout 900 dotnet build tests/Darkfoto.Engine.Tests/Darkfoto.Engine.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++' | head
timeout 900 tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Formats.PreMoveDfpTests 2>&1 | grep -aE '^\s+(total|failed):|^failed '
dotnet build-server shutdown
cd C:/Repositories/Personal/darkfoto
git worktree remove --force "$WT"
git worktree prune
git worktree list
```

Expected: `raster.dfp` is about 2,848 bytes (near 130 means an unsmudged LFS pointer: run `git -C "$WT" lfs checkout assets/verification/corpus/dfp-premove` and repeat); the build prints no error; the class `total: 5`, `failed: 0`; the last command lists only `DF` itself. A failing row is a finding: phase 1b's kernel change altered a document's bytes. Stop and report it.

- [ ] **Step 2: Record the evidence**

Write the result (the five rows, `3a709ee8`, the date) into `T/row12.md` for Task 37. Nothing is committed.

---

### Task 35: Shard the imaging suites with TRX in CI and gate publishing on them

**Files:**
- Modify: `FW/tools/test-imaging.sh`
- Modify: `FW/.github/workflows/ci.yml`, `FW/.github/workflows/publish.yml`

**Interfaces:**
- Consumes: nothing.
- Produces: `tools/test-imaging.sh --trx <dir>` and `--filter-not-trait <trait>` (Contracts).

**Items:** 19

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Teach the shard script a results directory and a trait filter**

In `FW/tools/test-imaging.sh`:

1. Extend the usage header (the lines `sed -n '2,10p'` prints) with:

```bash
#   tools/test-imaging.sh --trx <dir> ...                    also write one TRX file per shard into <dir>
#   tools/test-imaging.sh --filter-not-trait <Name=Value> ... leave out the tests carrying that trait
```

and change `-h|--help) sed -n '2,10p' "$0"; exit 0 ;;` to `sed -n '2,12p'`.

2. Change `TIMEOUT=1800; NOBUILD=""; PROJECT=imaging; SHARDS=()` to `TIMEOUT=1800; NOBUILD=""; PROJECT=imaging; SHARDS=(); TRX_DIR=""; EXTRA=()`, and add two arms to the argument `case`:

```bash
    --trx) TRX_DIR="$2"; shift 2 ;;
    --filter-not-trait) EXTRA+=(--filter-not-trait "$2"); shift 2 ;;
```

3. Before `RC=0; TOTAL=0`, add `[ -n "$TRX_DIR" ] && mkdir -p "$TRX_DIR"`.
4. The final guard `if [ -n "$LISTED" ] && [ "$TOTAL" -lt "$LISTED" ]; then` compares against the unfiltered listing, which a trait filter makes meaningless: change it to `if [ -n "$LISTED" ] && [ ${#EXTRA[@]} -eq 0 ] && [ "$TOTAL" -lt "$LISTED" ]; then`.
5. Replace `OUT=$(timeout "$TIMEOUT" "$EXE" --filter-namespace "$ns" 2>&1); SHARD_RC=$?` with:

```bash
  ARGS=(--filter-namespace "$ns" ${EXTRA[@]+"${EXTRA[@]}"})
  [ -n "$TRX_DIR" ] && ARGS+=(--report-trx --report-trx-filename "$ns.trx" --results-directory "$TRX_DIR")
  OUT=$(timeout "$TIMEOUT" "$EXE" "${ARGS[@]}" 2>&1); SHARD_RC=$?
```

- [ ] **Step 2: Prove the script locally**

```bash
cd C:/Repositories/Personal/darkraise-framework
R=C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/trx
timeout 900 bash tools/test-imaging.sh --no-build --trx "$R" --filter-not-trait "Category=SystemFontDependent" Darkraise.Imaging.Tests.Text 2>&1 | tail -3
ls "$R"
timeout 900 bash tools/test-imaging.sh --project editor --no-build --trx "$R/editor" Darkraise.Imaging.Editor.Tests.Tools 2>&1 | tail -3
ls "$R/editor"
```

Expected: each run ends with its summary and `failed 0`; the Text shard's total is lower than Task 1's Text shard by the `[SystemFontDependent]` rows of `TextRenderTests.cs` (left out by the trait filter); `Darkraise.Imaging.Tests.Text.trx` and `Darkraise.Imaging.Editor.Tests.Tools.trx` exist. If a shard whose every test carries the trait reports no total, make the script count a `total: 0` shard as passed and say so in the report.

- [ ] **Step 3: Use it in both workflows**

In `FW/.github/workflows/ci.yml`, replace the `Imaging tests` and `Imaging editor tests` steps and the `Upload test results` step with:

```yaml
      - name: Imaging tests
        shell: bash
        run: tools/test-imaging.sh --no-build --trx "$GITHUB_WORKSPACE/test-results/imaging" --filter-not-trait "Category=SystemFontDependent"

      - name: Imaging editor tests
        shell: bash
        run: tools/test-imaging.sh --project editor --no-build --trx "$GITHUB_WORKSPACE/test-results/editor"

      - name: Upload test results
        if: always()
        uses: actions/upload-artifact@v4
        with:
          name: test-results
          path: |
            tests/Darkraise.Tests/TestResults
            test-results
          if-no-files-found: ignore
```

In `FW/.github/workflows/publish.yml`:

1. Replace the bare `- uses: actions/checkout@v4` with:

```yaml
      - uses: actions/checkout@v4
        with:
          lfs: true # the imaging corpus shards read LFS fixtures
          fetch-depth: 0 # the tolerance gate compares against origin/master
```

2. Replace the `Imaging editor tests` step (and the two comment lines above it) with:

```yaml
      # Darkraise.Imaging and Darkraise.Imaging.Editor ship as packages below, so both suites run first,
      # one namespace shard per process (the corpus shards need gigabytes each).
      - name: Imaging tests
        shell: bash
        run: tools/test-imaging.sh --no-build --trx "$GITHUB_WORKSPACE/test-results/imaging" --filter-not-trait "Category=SystemFontDependent"

      - name: Imaging editor tests
        shell: bash
        run: tools/test-imaging.sh --project editor --no-build --trx "$GITHUB_WORKSPACE/test-results/editor"
```

3. In the `Upload test results` step, change `if: failure()` to `if: always()` and its `path:` to the two-line list above.

- [ ] **Step 4: Check the YAML and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
pwsh -NoProfile -Command "foreach (\$f in '.github/workflows/ci.yml','.github/workflows/publish.yml') { \$t = Get-Content -Raw \$f; if (\$t -match \"`t\") { throw \"tab in \$f\" }; \"\$f ok\" }"
git diff --stat -- tools .github
git add tools/test-imaging.sh .github/workflows/ci.yml .github/workflows/publish.yml
git commit -m "ci: shard imaging suites and gate publishing"
```

Expected: both files `ok` (no tab characters, which YAML refuses); three files changed. Whether the hosted runner has the memory for the corpus shards and resolves `timeout` to GNU coreutils under `shell: bash` is unverified until the owner pushes (Assumptions).

---

### Task 36: Document the 3a-2 API

**Files:**
- Modify: `FW/src/Darkraise.Imaging.Editor/README.md`
- Modify: `FW/CHANGELOG.md`

**Interfaces:**
- Consumes: Tasks 3 to 28.
- Produces: nothing.

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Bring the README's minimal host up to date**

In `FW/src/Darkraise.Imaging.Editor/README.md`:

1. Replace `One session holds one workspace in this version.` with `A session holds any number of workspaces; each takes its own document list (spec D-MA9).`
2. In the minimal host code block, delete the line `Documents = documents,          // IEditorDocuments: the open EditorDocuments and the active one`, and replace `var workspace = new ImageEditorWorkspace(session);` with `var workspace = new ImageEditorWorkspace(session, documents); // IEditorDocuments: this workspace's documents and the active one`.
3. Replace the sentence at line 67 that says the host `builds its menu from \`session.Commands\`, and mirrors \`session.Status\` in its status bar` with `builds its menu from \`EditorMenus.Build(workspace, shortcutText)\` and registers its own commands on \`workspace.Commands\`, and mirrors \`workspace.Status\` in its status bar`.
4. Add a section after the minimal host:

```markdown
## Several workspaces, Develop and menus

- **Several workspaces.** `new ImageEditorWorkspace(session, documents)` takes the documents that workspace
  shows; a tab-per-document host passes a one-document list per tab. Each workspace owns its dispatcher
  (`workspace.Commands`), shortcuts, status (`workspace.Status`), unavailable-command report and Export As
  (`workspace.ShowExportDialogAsync`); the host routes keys and menus to the active tab's workspace. The
  session keeps what is application-wide: the selected tool, the tool options and selection mode
  (`session.ToolSelection`, loaded once when the session is created and saved when it is disposed), the
  colours, the clipboard and the operation tracker.
- **Hiding Develop.** `new EditorSessionOptions { Clipboard = …, ShowDevelop = false }` needs no
  `DevelopPresets`: the workspaces build no Develop panel, switch, coordinator or commands, and a camera raw
  file pasted onto the canvas reports `ImageEditorWorkspace.DevelopHiddenRawMessage`. A host's own Open
  still meets `NeedsDevelopException` for a raw file and reports it.
- **Menus.** `EditorMenus.Build(workspace, shortcutText)` returns Edit, Image, Layer, Select, Filter, View and
  a `Panels` group (`EditorMenus.PanelsMenuText`) as `EditorMenuItem` trees; `EditorMenus.Project` makes the
  `Menu` controls and `EditorMenus.Refresh` re-reads enabled state, checks and the Layer Mask labels on every
  `AvailabilityChanged`. A row bound to a host command (Edit ▸ Preferences…) is enabled once the host
  registers that command on the workspace.
```

5. In the plug-in section (the one 3a-1 added, `## A host's own file formats`), add a sentence: `A plug-in whose Probe or Decode throws anything but cancellation or a FileFormatException fails the open with a FileFormatException naming its FormatId; its rows and probe results report CodecSource.Plugin.`

- [ ] **Step 2: Record the changes in the changelog**

In `FW/CHANGELOG.md`, under `## [Unreleased]`, add to `### Added`:

```markdown
- `Darkraise.Imaging.Editor`: several workspaces per session, each over its own `IEditorDocuments`
  (`ImageEditorWorkspace(session, documents)`) with its own `Commands`, `Status` and `ShowExportDialogAsync`;
  `ImageEditorSession.ToolSelection` shares the selected tool and its options across them.
- `Darkraise.Imaging.Editor`: `EditorSessionOptions.ShowDevelop` (default true) with optional `DevelopPresets`,
  and `ImageEditorWorkspace.ShowsDevelop`.
- `Darkraise.Imaging.Editor`: `EditorMenus`, `EditorMenuItem` and `EditorMenuSource`, the editor's own menus
  with a Panels group.
- `Darkraise.Imaging`: `CodecSource.Plugin`.
```

to `### Changed`:

```markdown
- `Darkraise.Imaging.Editor`: `ImageEditorSession.Commands`, `Status` and `ShowExportDialogAsync`,
  `EditorHost.Documents` and the one-argument `ImageEditorWorkspace` constructor are removed; their
  replacements are on the workspace.
- `Darkraise.Imaging`: a codec plug-in's own exception from `Probe` or `Decode` fails the open as a
  `FileFormatException`; plug-in catalogue rows and probe results report `CodecSource.Plugin`.
- `Darkraise.Imaging`: a raw open with no raw decoder is refused before the file is read; whole decoded bands
  skip the sink's band buffer.
```

and to `### Fixed`:

```markdown
- `Darkraise.Imaging`: an ICC profile whose tone curve evaluates to a non-finite value is malformed (the
  document opens as sRGB) instead of producing NaN pixels; `ImagingProcess.Configure` updates the name and the
  verification hooks under one lock.
```

- [ ] **Step 3: Commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor/README.md CHANGELOG.md
git commit -m "docs(imaging): describe the editor's second-host seams"
```

---

### Task 37: Phase 3a-2 checkpoint and register

**Files:**
- Create: `FW/docs/superpowers/notes/2026-10-07-imaging-3a2-checkpoint.md`
- Modify: `FW/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every task; `T/baseline.md` (Task 1), `T/row12.md` (Task 34).
- Produces: the checkpoint note (Contracts).

**Items:** 3, 9, 10, 12, 14, 16, 18, 19, 21, 22, 24, 25, 26, 31, 32, 34, 36, 38, 40, 41, 43, 46, 47, 48, 49

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: The Part A rule and formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git diff --stat master -- src/Darkraise src/Darkraise.Win32UI
csharpier check src/Darkraise.Imaging src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
cd C:/Repositories/Personal/darkfoto
csharpier check src tests
```

Expected: the diff prints nothing; both checks report no unformatted file.

- [ ] **Step 2: The framework's three suites**

Each as a background task watched with the Monitor tool, one at a time:

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 3900 bash tools/test.sh --timeout 3600 2>&1 | tail -5
timeout 7200 bash tools/test-imaging.sh 2>&1 | tail -32
timeout 1800 bash tools/test-imaging.sh --project editor 2>&1 | tail -16
```

Expected: `Darkraise.Tests` as Task 1 recorded; every imaging and editor shard `failed 0`, totals above Task 1's by the facts this plan added. Then confirm every export stayed byte-identical (spec §5.1):

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests | grep -aE '^\s+(total|failed|skipped):'
```

Expected: `failed: 0`, `skipped: 0` (a skip means a new Windows build, which 3a-1's rule handles: report it rather than re-record).

- [ ] **Step 3: darkfoto's suites, gates, GuiVerify and timing**

From `DF`, nothing else running:

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a2/app-sequence.sh
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
timeout 900 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed):'
for g in verify-format verify-register verify-licenses verify-startup-path verify-tolerances verify-aot; do timeout 1800 pwsh -NoProfile -File build/$g.ps1 > /dev/null 2>&1; echo "$g exit $?"; done
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3
for i in 1 2 3; do timeout 300 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe tab-switch-timing | grep 'tab-switch median'; done
for i in 1 2 3; do timeout 900 tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench develop.scrub develop.scrub.detail | grep -E 'develop\.scrub'; done
ls "$LOCALAPPDATA/darkfoto/recovery" | wc -l
dotnet build-server shutdown
```

Expected: the build filter prints nothing; every App namespace `failed: 0`, Desktop included (Task 33) — if Desktop still fails in the sequence, record the holder Task 33's message names; Native `29/0/1`; Verification `failed: 0` (one fewer fact than Task 1: Task 29 deleted `ReferencesNamed_…`); every gate `exit 0`; GuiVerify passes every check; the median of the three tab-switch medians and of each `develop.scrub` row within 5% of Task 1's (spec §5.1); the recovery count equal to Task 1's (row 38).

- [ ] **Step 4: Write the checkpoint note**

Create `FW/docs/superpowers/notes/2026-10-07-imaging-3a2-checkpoint.md` in the shape of `2026-10-07-imaging-3a1-checkpoint.md`: a heading and a summary naming this plan and the spec sections it covers (§3.3 to §3.5) and the register rows it closed; `## Heads` (both branches' heads and bases, and each branch's commit list); `## Results` (every row of Steps 1 to 3 against `T/baseline.md`, the timing medians side by side with their percentage, row 12's evidence from `T/row12.md`, the recovery count); `## What darkfoto needed` (each darkfoto commit and why); `## Open after 3a-2` (the owner's rows 7, 15, 20 and 44, and row 41 if Desktop still failed in the sequence).

- [ ] **Step 5: Set the register rows**

```bash
cd C:/Repositories/Personal/darkraise-framework
P=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts
R=docs/superpowers/registers/2026-10-05-imaging-programme.md
for id in 3 9 10 12 14 16 18 21 22 24 25 26 32 34 36 38 40 43 46 47 48 49; do bash $P/register set $R $id done --note "phase 3a-2, see docs/superpowers/notes/2026-10-07-imaging-3a2-checkpoint.md"; done
bash $P/register set $R 19 verify --note "3a-2 Task 35: workflows shard the imaging suites with TRX and gate publish; owed: one CI and one publish run after the owner pushes"
bash $P/register set $R 31 done --note "3a-2 Tasks 3-13; D-MA9's split held: tool selection and options on the session (ToolSelection), controllers per workspace; the session SaveAsync was replaced by DfpSaveOptions.WriteFlattened in 3a-1"
bash $P/register check $R
```

Then row 41: `done` with the note "3a-2 Task 33: Desktop passed in the sequence" if Step 3's sequence passed Desktop, otherwise `verify` with the note naming the holder Step 3 recorded. Expected: `register: 0 errors`.

- [ ] **Step 6: Commit (framework)**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -f docs/superpowers/notes/2026-10-07-imaging-3a2-checkpoint.md docs/superpowers/registers/2026-10-05-imaging-programme.md
git commit -m "docs(imaging): record phase 3a-2"
```
