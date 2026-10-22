# Imaging 2a-2 baselines

## Commits
- BASELINE (darkfoto): b4d588f2
- Framework: 7d9af5f3

## Tab-switch timing
- tab-switch median 125.7 ms, min 91.9 ms, max 158.7 ms over 20 switches
- tab-switch median 155.3 ms, min 94.1 ms, max 158.1 ms over 20 switches
- tab-switch median 125.6 ms, min 93.4 ms, max 158.7 ms over 20 switches

## develop.scrub
- run 1
  - develop.scrub     175.237 (target 88.550) FAIL [worst 369.095] [18.0 fps]
  - develop.scrub.detail  234.243 (target 195.500) FAIL [worst 285.618] [5.8 fps]
- run 2
  - develop.scrub     121.465 (target 88.550) FAIL [worst 145.838] [19.3 fps]
  - develop.scrub.detail  219.856 (target 195.500) FAIL [worst 279.313] [5.6 fps]
- run 3
  - develop.scrub     118.409 (target 88.550) FAIL [worst 140.480] [19.0 fps]
  - develop.scrub.detail  225.784 (target 195.500) FAIL [worst 281.408] [5.7 fps]

## Test counts per folder: App
- (root) 19
- Architecture 3
- Canvas 225
- Controls 35
- Desktop 1
- Develop 23
- Diagnostics 30
- Dialogs 222
- Input 128
- Mvvm 1
- Panels 578
- Ports 97
- Preferences 81
- Services 164
- Shell 901
- Spikes 15
- Startup 14
- Tools 431
- Verification 10

## Test counts per folder: Native
- (root) 29

## Test counts per folder: Verification
- (root) 43
- Kernels 4
- Recovery 6


## After phase 2a-2
- darkfoto branch `build/imaging-2a2` head: 96dcb0ea (Release build, 0 errors, 0 warnings). Framework unchanged: `git status --short -- src tests` and `git diff --stat 7d9af5f3 HEAD -- src tests` print nothing.
- Checkpoint fix (96dcb0ea, `fix(shell): arrange the canvas before hiding it`): 2a-2b's reorder hid the canvas in the workspace constructor before the shell added it, so the hidden canvas was never arranged and stayed 0x0. GuiVerify sizes its fixtures from the canvas bounds before any document opens, so 40 of 51 checks failed (`App.Desktop.GuiVerifyGateTests` failed alone, not through contention). The baseline passed because it added the canvas visible, then hid it. Plan amendment A2 added Step 1b; the shell builder now does the same.

### Test counts per folder: App (all failed 0)
- (root) 19, Architecture 3, Canvas 225, Controls 38 (35 + 3 `CanvasFocusTests`), Desktop 1, Develop 23, Diagnostics 30, Dialogs 222, Editor 14 (new; amendment A1 makes it 14, not the step text's 13), Input 128, Mvvm 1, Panels 578, Ports 97, Preferences 81, Services 165 (164 + 1 `PreferencesEditorSettingsStoreTests`), Shell 901, Spikes 15, Startup 14, Tools 431, Verification 10.
- The numbers above are from the first Step 1 run (02c4525e) and were rerun unchanged for Shell, Tools, Panels, Canvas, Input, Dialogs, Architecture and Desktop after the fix.
- Native: 29 total, 28 passed, 1 skipped, failed 0.
- Verification suite: 53 total, failed 0 (baseline 43 + 4 + 6).

### Gates
- `verify-format` PASSED, `verify-register` PASSED, `verify-licenses` PASSED (6 entries), `verify-aot` (NFR-12) PASSED including the windowed smoke.
- GuiVerify, every check, on 96dcb0ea: 57/57 passed, exit 0.

### Timing, alternating pairs (baseline b4d588f2 built beside the working tree; the two projects were built individually because the solution's sibling `..\darkraise-framework` path does not exist in the temp location)
- tab-switch median, baseline then branch: 126.6 / 126.7, 125.2 / 126.0, 126.7 / 125.7 ms. Median of three: baseline 126.6, branch 126.0 (-0.5%). Verdict: within 5%.
- develop.scrub (baseline then branch): 98.941 / 94.694, 97.516 / 86.148, 97.635 / 124.378. Median of three: baseline 97.635, branch 94.694 (-3.0%). Verdict: within 5%. The branch's third run (124.4) is an outlier; the median is unaffected.
- develop.scrub.detail: 165.820 / 162.917, 157.818 / 158.630, 154.468 / 163.886. Median of three: baseline 157.818, branch 162.917 (+3.2%). Verdict: within 5%.
- The develop.scrub target of 88.55 was missed in five of the six runs; the branch's second run (86.148) met it. The miss is pre-existing and not a 2a-2 change.
