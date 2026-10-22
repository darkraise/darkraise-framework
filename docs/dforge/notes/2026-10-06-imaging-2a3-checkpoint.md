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

### Finding: `Darkfoto.App.Tests.Desktop` fails in the sequenced run, on the baseline too
- In the one-namespace-per-process sequence, Desktop (1 test, last in the order) reported `failed: 1`, `exit=2` in the full runs of Tasks 2, 3, 5, 6 and 8, and passed (`total: 1, failed: 0`) on every solo rerun, including one launched as a background task. Task 1's full sequence, the only one before the move, had it at `failed: 0`.
- The unfiltered failure text (captured in the final-review fix wave): `Darkfoto.GuiVerify exited 95: the host window could not be confirmed in the foreground ... not a rendering regression`; `SetForegroundWindow was refused`; `GetForegroundWindow returned 0x2010A and SetForegroundWindow returned False`. Windows refused the test process the foreground, and another window (`0x2010A`) held it.
- Discriminating run: the identical sequence (the same runner, the same machine, the same session) on the baseline build 96dcb0ea, which has none of the move in it, failed Desktop with the same exit 95 and the same foreground refusal (holder `0x2010A` again). So the failure is environmental and pre-existing, not caused by the split. Logs: `%TEMP%\imaging-2a3\seq-branch\Desktop.log` and `seq-baseline\Desktop.log`.
- Not established: why Task 1's sequence passed (the foreground was probably obtainable then), and why a solo rerun is granted the foreground when the sequenced run is not. Both runs are launched from the same shell; the sequenced one runs `pwsh` memory-gate probes between namespaces. GuiVerify itself (the check the test wraps) passed 57/57 below, run from a solo launch.
- Consequence for the plan's rule ("every run `failed: 0`"): that rule cannot be met for Desktop when the foreground is refused; the evidence it stands in for is the solo GuiVerify run, 57/57.
- Earlier ledger lines called this "focus theft" and "random"; neither was verified, and "random" is wrong, because the sequenced run failed every time.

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
