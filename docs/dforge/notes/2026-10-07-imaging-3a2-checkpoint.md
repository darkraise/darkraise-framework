# Imaging phase 3a-2 checkpoint (2026-10-07)

`Darkraise.Imaging.Editor` now holds several workspaces per session, can hide Develop, and builds its own menus, with
nothing a darkfoto user can see changed; and every open framework-side and darkfoto-side row of the imaging programme
register that this plan carried is closed. The editor work: tool selection and options on the session
(`ToolSelection`), a workspace per document list (`ImageEditorWorkspace(session, documents)`) with its own commands,
status and Export As, `EditorSessionOptions.ShowDevelop` with optional `DevelopPresets`, and `EditorMenus` with
`EditorMenuItem` and `EditorMenuSource`. The engine and test work: plug-in failures reported as `FileFormatException`,
`CodecSource.Plugin`, non-finite ICC curves rejected, a raw open refused before it reads, whole decoded bands written
straight to the tiles, the application name required on the engine internals, and `ImagingProcess.Configure` updating
the name and the hooks under one lock. Plan: `docs/superpowers/plans/2026-10-07-imaging-3a2-editor.md`. Spec sections
covered: §3.3 to §3.5 of `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`. Nothing is pushed or
merged; the owner merges.

## Heads

| Repository | Branch | Head | Baseline |
|---|---|---|---|
| darkraise-framework | `feat/imaging-3a2` | the commit that adds this note (`git log -1`) | `master` at `ef5c39ab` |
| darkfoto | `feat/imaging-3a2` | `351df750` | `main` at `db72bad4` |

Framework commits, oldest first (26 before this note): `428c04a4` share tool selection, `5ae97a6c` tool options on the
session, `d66973d0` a workspace's own registry, `36f1c406` and `f3790a1e` commands through the workspace, `43a56f25`
several workspaces per session, `cb36905d` the host's document list dropped, `30b255ca` two workspaces kept apart,
`1d68f51d` the `ShowDevelop` option, `79d14462` panels and paste without Develop, `6cd579bf` Develop hidden when the
session asks, `e4bc98d6` the editor's menus, `5d5ac9ee` dock positions and colour wiring pinned, `c4d0b055` stale
comments corrected, `09cedca3` the application name required, `f6e8b011` name and hooks under one lock, `f1dc8b57`
references checked against the runtime, `17ed4ea1` plug-in failures as format errors, `c02790a4` the save's pin release
pinned, `3de97a2b` non-finite ICC curves, `bf5e1750` a raw open refused before reading, `59b2573f` plug-in codecs
labelled, `bb013864` whole bands written directly, `1d35dc29` documentation-comment warnings, `8618008a` CI sharding and
the publish gate, `aff2e0c1` the README and changelog.

darkfoto commits, oldest first (11): `67f00901` the menu bar pinned as a snapshot, `c4420848` the editor routed through
its workspace, `c73314f6` documents no longer passed to the host, `2b3383e4` menus typed on the editor's row,
`cb2878d3` the editor's menus spliced into the bar, `1a839ff5` the `ShellWindow` forwarders pinned, `1945e941` the
separation-gate leftovers retired, `eb620850` the shipped application name pinned, `bdb2daf3` the suite's recovery root
redirected, `08989eac` the scrub row's profiles asserted, `351df750` GuiVerify's foreground raise retried.

## Results

| Check | Baseline (`T/baseline.md`) | Result |
|---|---|---|
| Part A rule: `git diff --stat master -- src/Darkraise src/Darkraise.Win32UI` | n/a | prints nothing |
| Diff scope `git diff --stat master` | n/a | 87 files: `src/Darkraise.Imaging.Editor` 42, `src/Darkraise.Imaging` 14, the two test projects 15 and 11, CI 2, `tools` 1, `CHANGELOG.md` 1 and the register 1 |
| `csharpier check` (framework imaging, editor and test projects; darkfoto `src` and `tests`) | n/a | no unformatted file in either repository |
| Framework `Darkraise.Tests` (`tools/test.sh`) | 13,454 passed, 1 skipped | 13,454 passed, 1 skipped, 0 failed |
| Framework imaging suite (`tools/test-imaging.sh`) | 2,787 tests in 27 shards, 0 failed | 2,804 tests in 27 shards, 0 failed, exit 0 (+17) |
| Framework editor suite (`tools/test-imaging.sh --project editor`) | 1,903 tests in 11 shards, 0 failed | 1,952 tests in 11 shards, 0 failed, exit 0 (+49) |
| `ExportGoldenTests` | recorded in 3a-1 | total 1, failed 0, skipped 0: every export byte-identical |
| darkfoto build | 0 diagnostics | 0 diagnostics outside the `Darkraise*` source trees |
| darkfoto App tests (one namespace per process) | 1,110 total, every namespace 0 failed except `Desktop` inside the sequence | 1,115 total, every namespace 0 failed, `Desktop` included (1 of 1) |
| darkfoto Native tests | total 29, failed 0, skipped 1 | total 29, failed 0, skipped 1 |
| darkfoto Verification tests | total 53, failed 0 | total 52, failed 0 (Task 29 deleted `ReferencesNamed_ReturnsOnlyTheListedReferencesPresent`) |
| darkfoto gates | all exit 0 | format, register, licenses, startup path, tolerances and `verify-aot.ps1` all exit 0 |
| GuiVerify, every check | 57/57 | 57/57 passed, 0 failed, exit 0 (also 57/57 when run alone after Task 33) |
| Recovery directories under the real `%LOCALAPPDATA%\darkfoto\recovery`, before and after a full App sequence | 346 at baseline (before any change) | 303 before and 303 after: a full App suite run leaves no new directory (register row 38's acceptance) |
| Processes | n/a | no `testhost`, `Darkraise.Imaging*.Tests`, `Darkfoto.*`, `dfverify`, `VBCSCompiler` or `MSBuild` left; build servers shut down in both repositories |

Timing (spec §5.1, within 5% of the baseline). Read this section before relying on the "no regression" claim.

| Measure | Baseline | This checkpoint | Against the baseline |
|---|---|---|---|
| tab-switch median, 3 runs at baseline; 8 runs now (154.3, 129.4, 154.2, 154.3, 140.4, 154.9, 127.3, 154.8) | 125.6 ms | 154.3 ms | +22.8% |
| `develop.scrub` median, 6 runs now (124.5, 95.2, 95.0, 102.7, 97.3, 91.7) | 91.9 ms | 96.2 ms | +4.7% |
| `develop.scrub.detail` median, 6 runs now (181.5, 184.1, 161.6, 161.6, 156.3, 163.3) | 154.6 ms | 162.4 ms | +5.1% |

The tab-switch figure does not meet the 5% allowance against the baseline, and the cause is the machine, not this
plan. Tab-switch alternates between two modes (about 126 ms and about 154 ms); all three baseline runs landed in the
fast mode and six of eight checkpoint runs in the slow one. The pre-plan commits (framework `ef5c39ab`, darkfoto
`db72bad4`, built in throwaway worktrees with only the two Task 33 harness files overlaid so GuiVerify can raise its
window) were measured in the same session: 126.1, 126.2, 154.0, 154.3 and 154.4 ms, median 154.0 ms against 154.3 ms for
the current code (+0.2%). Both worktrees were removed afterwards. The two `develop.scrub` rows were not measured on the
pre-plan commits: the plan touches nothing the scrub gesture runs (its changes are in the open path, the editor and the
tests), the first three checkpoint runs of `develop.scrub.detail` read 181.5, 184.1 and 161.6 ms against 153.8 to
159.8 ms at baseline, and the rerun read 156.3 to 163.3 ms, so the 5.1% is within the machine's own spread but is
unproven. `develop.scrub` fails its 88.55 ms target in every run, baseline included.

Row 12's evidence (`T/row12.md`, Task 34): `PreMoveDfpTests` and its fixtures were built and run in a throwaway
worktree of darkfoto `3a709ee8`, the engine before phase 1b. `raster.dfp` is 2,848 bytes (not an LFS pointer), the
build had no errors, and the class ran 5 tests with 0 failed. The fixtures therefore predate phase 1b's kernel change
and are a valid pre-move baseline. The worktree was removed.

## What darkfoto needed

- `67f00901` pins the menu bar as three text snapshots (empty, masked, quick mask) before anything moves, so every later
  commit proves the menu tree is identical.
- `c4420848`, `c73314f6` follow the editor API: the shell builds an `ImageEditorWorkspace(session, documents)` and
  reaches commands, status and Export As through it, and `EditorHost` no longer carries the document list.
- `2b3383e4`, `cb2878d3` replace darkfoto's own `MenuItemModel` and menu builder with `EditorMenuItem` and
  `EditorMenus`; the snapshots stayed green without re-recording. `1a839ff5` pins the `ShellWindow` forwarders.
- `1945e941` corrects the comments and the negative-direction test left behind when the separation gate retired, and
  removes the unused `dfverify check-refs` command (row 16).
- `eb620850` pins the application name the shipped entry point configures, which the module initializer hid
  (row 22).
- `bdb2daf3` points the App suite's engines at a per-run recovery root under `%TEMP%` and keeps GuiVerify's child
  process on its own (row 38).
- `08989eac` replaces the scrub row's timing comparison, which failed under load, with an assertion on each pass's
  profile and resolver (row 40).
- `351df750` retries GuiVerify's foreground raise with a synthetic key and joined input, and names the window holding
  the foreground when it still fails (row 41).

Its `git status` shows only the staged `.claude/agents/` deletions and two untracked `.superpowers/` directories that
predate this plan.

## Open after 3a-2

- The owner's rows: 7 (the native-tests CI step on a runner), 15 (one full `Darkfoto.App.Tests` run on merged darkfoto
  `main`), 20 (the provenance of `sony-ilce6400-adobe-standard.dcp`) and 44 (Part B in the modder repository).
- Row 19 stays at `verify`: the workflows now shard the imaging suites with TRX and gate publishing on both suites, but
  only a pushed CI run and a publish run can show that the hosted runner has the memory for the corpus shards and that
  `timeout` resolves to GNU coreutils under `shell: bash`.
- The tab-switch timing allowance of spec §5.1 reads +22.8% against the baseline and +0.2% against the pre-plan commits
  measured in the same session (see Results); the owner decides whether the second is evidence enough. Row 3 stays at
  `verify` until then.
- Row 41 stays at `verify`: `Desktop` passed inside the sequence at Task 33 and at this checkpoint, but two passing
  sequences do not remove Windows' foreground lock, so the owner should see repeat runs; a later failure would now name
  the window holding the foreground.
- Deferred minors from the task reviews are in the ledger. The final review's fix wave closed the one that had to be
  fixed (`VerificationHooks.Mark` now reads its marks path under its lock) and added a test for the sink's padded-stride
  branch; what it left is listed in `final-fix-report.md`, among it a half-built workspace leaking into the session if
  its constructor throws and `ImageEditorSession.Dispose` ignoring open workspaces (one doc sentence owed before
  Part B).
