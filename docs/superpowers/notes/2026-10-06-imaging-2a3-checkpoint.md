# Imaging 2a-3 checkpoint

## Commits
- darkfoto branch `build/imaging-2a3` head: 6bb8ee86 (Release build, 0 errors, 0 warnings). Not merged, not pushed.
- BASELINE (darkfoto): 96dcb0ea (the end of phase 2a-2).
- Framework: master c2a6504b; its last source or test change is 1ab1f0a8 (see Step 3).

## What the phase did
- `Darkfoto.Editor` (src) holds the editor, 177 files, namespaces `Darkfoto.Editor.*`; `Darkfoto.App` references it.
- `Darkfoto.Editor.Testing` (tests) holds the twenty shared fakes, `FakePlaceSourcePort`, `EditorTestTheme` and the twelve drivers.
- `Darkfoto.Editor.Tests` (tests) holds 1,889 tests, `EditorAssemblyTests` (four facts) and the recovery-root redirect.
- The editor grants internals only to `Darkfoto.Editor.Testing` and `Darkfoto.Editor.Tests`; the temporary grant to `Darkfoto.App.Tests` is gone and the staying App tests reach editor internals through the drivers.
- CI runs the editor suite; `verify-startup-path.ps1` scans the editor's folder.

## Test counts (`--list-tests`, and every run's `failed:` line)

### App: 1,109 in total
- (root) 19, Desktop 1, Develop 2, Diagnostics 30, Dialogs 69, Input 6, Ports 35, Preferences 81, Services 101, Shell 713, Spikes 15, Startup 14, Tools 13, Verification 10.
- Every namespace ran `failed: 0` except Desktop, below.

### Editor: 1,889 in total, `failed: 0`
- Per folder, from the Task 5 listing: (root) 267, Architecture 4, Canvas 225, Controls 38, Develop 21, Dialogs 153, Input 122, Mvvm 1, Panels 578, Ports 62, Tools 418. This checkpoint ran the suite in one call and re-counted only the total.

### Native: 29 total, 28 passed, 1 skipped, `failed: 0`
### Verification: 53 total, `failed: 0`
- `ls "$LOCALAPPDATA/darkraise-imaging"` printed 0 entries after the editor suite ran: nothing left under a real recovery root.

### Finding: `Darkfoto.App.Tests.Desktop` fails in the sequenced run and passes alone
- In the one-namespace-per-process sequence, Desktop (1 test, last in the order) reported `failed: 1`, `exit=2`. It did so in the full runs of Tasks 3, 5, 6 and 8, and passed (`total: 1, failed: 0`) on every solo rerun: in Tasks 3, 5 and 6 (foreground) and at this checkpoint launched as a background task, so a background launch is not the cause.
- The failure text of the in-sequence run was never captured (the runner filters the output to `total/failed` lines). Task 2 saw the same test fail once on `SetForegroundWindow` returning False, which suggests the same cause, but that is not established for the later runs.
- Not diagnosed in this phase. It does not reproduce alone, and `GuiVerify` (the check the test wraps) passed 57/57 below. To diagnose: run the sequence with the runner's grep removed so the failure message reaches the log.

## Gates
- `verify-format` PASSED (721 files), `verify-register` PASSED, `verify-licenses` PASSED (6 entries), `verify-startup-path` PASSED, `verify-aot` (NFR-12) PASSED including both smoke runs and the windowed smoke.
- GuiVerify, every check, on 6bb8ee86: 57/57 passed, exit 0 (185 s). Transcript: `%TEMP%\darkfoto-guiverify-run-20261006-234343-828-9108.log`.
- The startup-path gate was shown to be blind to the editor before the change (a probe in `src/Darkfoto.Editor` passed it) and to catch the probe after (`exit 1`); the probe was removed.

## Step 3: the framework did not change
- `git -C C:/Repositories/Personal/darkraise-framework status --short -- src tests` printed nothing.
- `git -C C:/Repositories/Personal/darkraise-framework log --oneline -1 -- src tests` printed `1ab1f0a8 test(imaging): pin a named engine's wiring`.
- So this phase reran neither the framework's suites nor the modder's regression: nothing they build changed (spec §11.10).

## Timing, alternating pairs (baseline 96dcb0ea built beside the working tree in a detached worktree, the two projects built individually; the worktree is removed)

Baseline first in every pair; all twelve runs, desktop otherwise idle.

### tab-switch median (ms), baseline / branch
- Pair 1: 154.8 / 125.2
- Pair 2: 126.3 / 140.6
- Pair 3: 126.3 / 125.6
- Median of three: baseline 126.3, branch 125.6 (-0.6%). Baseline spread 28.5. Verdict: within 5%.

### develop.scrub, baseline / branch
- Run 1: 97.457 / 93.877
- Run 2: 105.163 / 85.162
- Run 3: 97.347 / 121.454
- Median of three: baseline 97.457, branch 93.877 (-3.7%). Baseline spread 7.8. Verdict: within 5%.
- The 88.55 target: the baseline met it in none of three runs, the branch in one (85.162). The miss is pre-existing; it is not a phase 2a-3 change.

### develop.scrub.detail, baseline / branch
- Run 1: 180.324 / 220.001
- Run 2: 164.416 / 185.995
- Run 3: 202.519 / 194.288
- Median of three: baseline 180.324, branch 194.288 (+7.7%). Baseline spread 38.1 (164.416 to 202.519).
- Verdict: outside 5%, but the 14.0 difference is inside the baseline's own spread, which the allowance (spec §5.1) accepts when it is wider. Passes under that clause, not under the 5% clause. The branch's runs span 185.995 to 220.001, so the two builds' ranges overlap; three runs cannot separate a 7.7% shift from this machine's run-to-run noise.

## Process hygiene
- `dotnet build-server shutdown` run after each build session; no `testhost`, `Darkfoto.*.Tests`, `Darkfoto.GuiVerify`, `dfverify`, `Darkfoto.App`, `VBCSCompiler` or `ilc` process left running.
