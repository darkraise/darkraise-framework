# Imaging 2a-1 baseline, 2026-10-06

- BASELINE (darkfoto): 90e08f2b
- Framework: 0bf7ac75

## tab-switch-timing (three runs)

- tab-switch median 155.8 ms, min 93.3 ms, max 158.2 ms over 20 switches
- tab-switch median 127.4 ms, min 95.0 ms, max 156.5 ms over 20 switches
- tab-switch median 125.3 ms, min 92.9 ms, max 158.4 ms over 20 switches

## develop.scrub and develop.scrub.detail (three runs)

- develop.scrub 104.824 (target 88.550) FAIL [worst 109.829] [21.8 fps]
- develop.scrub.detail 166.775 (target 195.500) PASS [worst 220.027] [7.3 fps]
- develop.scrub 86.100 (target 88.550) PASS [worst 101.862] [24.7 fps]
- develop.scrub.detail 169.812 (target 195.500) PASS [worst 204.984] [7.3 fps]
- develop.scrub 86.758 (target 88.550) PASS [worst 89.536] [24.4 fps]
- develop.scrub.detail 161.260 (target 195.500) PASS [worst 206.171] [7.4 fps]

## Darkfoto.App.Tests, tests per folder

- (root) 19
- Canvas 225
- Controls 35
- Desktop 1
- Develop 23
- Diagnostics 27
- Dialogs 222
- Input 128
- Mvvm 1
- Panels 578
- Ports 97
- Preferences 81
- Services 160
- Shell 901
- Spikes 15
- Startup 14
- Tools 431
- Verification 10

## Darkfoto.Engine.Native.Tests, tests per folder

- (root) 29

## Darkfoto.Verification.Tests, tests per folder

- (root) 43
- Kernels 4
- Recovery 6

## Darkraise.Imaging.Tests, tests per folder

- (root) 2
- Adjustments 31
- Architecture 4
- Color 151
- Compositing 139
- Develop 670
- Diagnostics 30
- Documents 175
- Effects 17
- Formats 632
- Goldens 40
- History 49
- Kernels 11
- Memory 15
- Paint 200
- Primitives 3
- Recovery 47
- Runtime 6
- Scheduling 3
- Selections 98
- Text 44
- Tiles 32
- Transforms 201
- Vector 42
- Verification 29
- Viewports 34

## After phase 2a-1 (checkpoint)

- darkfoto: build/imaging-2a1 at 512e1ff7; framework: feat/imaging-editor at 4767c650 (before this note's commit)
- Timing build: baseline worktrees at darkfoto 90e08f2b and framework 0bf7ac75, alternating with this branch's build

### tab-switch-timing, alternating pairs (baseline, then branch)

- baseline run 1: tab-switch median 140.3 ms, min 95.3 ms, max 173.3 ms over 20 switches
- branch run 1: tab-switch median 154.0 ms, min 94.5 ms, max 191.8 ms over 20 switches
- baseline run 2: tab-switch median 134.1 ms, min 92.9 ms, max 157.1 ms over 20 switches
- branch run 2: tab-switch median 125.3 ms, min 92.1 ms, max 160.3 ms over 20 switches
- baseline run 3: tab-switch median 125.0 ms, min 93.8 ms, max 187.7 ms over 20 switches
- branch run 3: tab-switch median 139.9 ms, min 93.6 ms, max 198.5 ms over 20 switches

### develop.scrub and develop.scrub.detail, alternating pairs (baseline, then branch)

- baseline run 1: develop.scrub 94.091 (target 88.550) FAIL; develop.scrub.detail 164.452 (target 195.500) PASS
- branch run 1: develop.scrub 93.285 (target 88.550) FAIL; develop.scrub.detail 170.927 (target 195.500) PASS
- baseline run 2: develop.scrub 93.509 (target 88.550) FAIL; develop.scrub.detail 174.792 (target 195.500) PASS
- branch run 2: develop.scrub 95.713 (target 88.550) FAIL; develop.scrub.detail 168.395 (target 195.500) PASS
- baseline run 3: develop.scrub 145.364 (target 88.550) FAIL; develop.scrub.detail 183.477 (target 195.500) PASS
- branch run 3: develop.scrub 112.320 (target 88.550) FAIL; develop.scrub.detail 188.189 (target 195.500) PASS

### Verdicts (spec 5.1: within 5% of the baseline median, or within the baseline's own spread when wider)

- tab-switch median: baseline 134.1 ms, branch 139.9 ms, +4.3%, allowance 15.3 ms (the baseline's spread): WITHIN
- develop.scrub: baseline 94.091, branch 95.713, +1.7%, allowance 51.855 (the baseline's spread): WITHIN
- develop.scrub.detail: baseline 174.792, branch 170.927, -2.2%, allowance 19.025 (the baseline's spread): WITHIN
- The develop.scrub target (88.550) was missed by the baseline build and by this branch in all three pairs on this machine today; the Task 1 baseline runs, taken with nothing else running, passed it twice. The comparison above is paired, so machine noise applies to both.

### Test counts after the phase

- darkfoto App: every folder equals the baseline except Diagnostics 30 (+3), Services 164 (+4) and Architecture 3 (new folder); Native 29 and Verification 53 unchanged
- Darkraise.Imaging.Tests, listed counts: every folder equals the baseline except Diagnostics 33 (+3) and Runtime 19 (+13); the shard run totals read 2736 against the list's 2721 (cause not investigated; the listed counts equal the baseline's apart from the two folders named)
- Results: every darkfoto App namespace, Native, Verification, every Darkraise.Imaging.Tests shard and Darkraise.Tests (13454 passed, 1 skipped) failed 0; GuiVerify 57/57; format, register, license and AOT gates passed; modder regression failed only register row 8's five suites

### After the final review's fix wave

- Framework 1ab1f0a8 and darkfoto b4d588f2 add two facts to ApplicationNameTests (Darkraise.Imaging.Tests Runtime 19 becomes 21) and tighten two darkfoto tests without adding any; the Task 13 checkpoint figures above were taken before them.
- Re-run after the wave: ApplicationNameTests 15/0, shards Diagnostics 33, Recovery 47 and Runtime 21 failed 0, darkfoto EditorLayerTests 3/0 and PreferencesEditorSettingsStoreTests 2/0; format gate passed. The full suites, GuiVerify, AOT and the timing pairs were not repeated: the wave changed tests, a README and comments only.
