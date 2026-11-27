# Many-cards launch lag — measurement (2026-11-27)

Commits: darkunel `b029585`, framework `d6266b75e` (unchanged). Fixture `DARKUNEL_FIXTURE=worst-case`, Debug build.
Lag window: from the fixture's last `[Fixture] Long entry:` log line to `Server returned 50 tunnel(s)`.
Raw rows: `many-cards-lag/runs.tsv`; script: `many-cards-lag/measure-lag.sh`. Win32UI warnings baseline: `total: 0`.

## Before (no probe)

| Theme | Runs (ms) | Median (ms) |
|---|---|---|
| dark | 32484, 59624, 27719, 35314, 41271 | 35314 |
| light | 52556, 35482, 41765, 60595, 67321 | 52556 |

Run-to-run spread is wide (27.7 s to 67.3 s), so a later comparison needs the same run counts and an idle machine.

## Probe (dark, 3 runs)

Layout is the sum of outermost `Window.PerformLayout` calls, paint the sum of `Window.HandleRetainedPaint` calls, both inside the lag window. The probe windows (62–73 s) run longer than the dark `before` median (35 s); whether the probe causes that is unknown. Each probe write happens after its timed call ends, so its cost lands in the remainder, which stays near 2%.

| Run | Window (ms) | Layout (ms) | Layout share | Paint (ms) | Paint share | Remainder (ms) | Remainder share |
|---|---|---|---|---|---|---|---|
| 1 | 62329 | 60763.2 | 97.5% | 311.7 | 0.50% | 1254.2 | 2.0% |
| 2 | 72606 | 70811.6 | 97.5% | 273.2 | 0.38% | 1521.2 | 2.1% |
| 3 | 66814 | 65259.4 | 97.7% | 265.3 | 0.40% | 1289.2 | 1.9% |

Median paint share: 0.40%. The lag is layout: window-level relayouts account for about 97.5% of it.

Verdict: return-to-owner

## After (Tasks 2, 3 and 6; Tasks 4-5 dropped by the owner)

Commits: darkunel `b029585` (unchanged), framework `8f1725d89`. Same fixture, script and run counts as Before.

| Theme | Runs (ms) | Before median (ms) | After median (ms) | Change |
|---|---|---|---|---|
| dark | 50429, 56400, 55115, 55954, 55693 | 35314 | 55693 | +20379 ms (+57.7%) |
| light | 55410, 56169, 58719, 59105, 69869 | 52556 | 58719 | +6163 ms (+11.7%) |

The lag did not go down: both medians rose. The after runs span 50.4–69.9 s against the before runs' 27.7–67.3 s (one light run lies above the before range), and the before and after runs were taken in different sessions, so this comparison alone cannot tell a regression from machine drift.
Win32UI warnings: `total: 0`, unchanged from `warnings-before.txt`.

## Same-session control (dark, 5 runs each)

To separate drift from a regression, one session ran the framework with only `Label.cs` reverted to `fa66de701` (Tasks 2-3 kept, Task 6 removed), then the framework at `8f1725d89`, back to back on the same idle machine.

| Build | Runs (ms) | Median (ms) |
|---|---|---|
| without Task 6 (`Label.cs` at `fa66de701`) | 24352, 60272, 59213, 58725, 62231 | 59213 |
| with Task 6 (`8f1725d89`) | 62985, 56166, 56761, 55913, 74535 | 56761 |

Task 6 moves the dark median by -2452 ms (-4%), inside the run-to-run noise: Task 6 neither regresses nor meaningfully improves the lag. Both arms kept Tasks 2-3, so the rise against the Before table is consistent with drift between sessions but not isolated from Tasks 2-3; separating them needs the base framework `d6266b75e` run in the same session. The launch lag is still layout-bound and about 55-60 s on this machine; parts A and C do not address what drives it. The control's rows are in `runs.tsv` under the label `control`.

## Root cause and fix (cb127d188)

A probe that logged each outermost window relayout with its caller showed 634 of 650 relayouts in the lag window (41.1 s of 41.7 s, one dark run) came from a single theme change: `Window.PropagateThemeChange` calls `OnThemeChanged` on every control, and each `StackPanel` (`RebuildLayout`) and `Card` then ran `RequestHostLayout`, which relaid out the whole ~1,460-control window synchronously, about 45 ms each. The theme change comes from `App.OnStarted` re-applying the seeded theme on a first run; the script deletes `theme.json` before every run, so every measured run paid it. Tasks 2-3 play no part, so the base `d6266b75e` control was not run.

The fix coalesces host-layout requests during theme propagation into one layout per host (`Control.BatchHostLayouts`). Measured with this script on the fixed build (rows not added to `runs.tsv`):

| Theme | Runs (ms) | Median (ms) |
|---|---|---|
| dark | 1552, 1502, 1609, 1386, 1456 | 1502 |
| light | 1494, 1433, 1472, 1497, 1565 | 1494 |

One window relayout of this tree still costs 45-140 ms; that is register row 8.
