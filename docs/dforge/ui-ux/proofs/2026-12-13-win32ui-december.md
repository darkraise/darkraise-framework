# UI proof: Win32UI December controls

**Contract:** docs/dforge/specs/2026-12-13-win32ui-december-design.md
**Platform:** Windows build 26300, Win32UI, hardware Direct2D and DirectWrite
**Viewports:** 960x640, 1200x800, 1600x1000 logical pixels
**Themes:** Default and Flat in Light and Dark, isolated saved System for startup, 12 palettes for contrast
**Evidence:** local
**Fingerprint:** 16363c95fe233dbf
**Judge:** ship 16363c95fe233dbf — docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.judge.md

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | artifacts/win32ui-review/boards/startup.png, artifacts/win32ui-review/boards/fields.png, ThemePersistenceTests | Only Light's selection changed in startup content. Styles and saved formats stayed intact. |
| UI-2 | pass | artifacts/win32ui-review/boards/fields.png, ContrastFloorTests.StandardHintPaintAndFocusRules | The minimum standard hint ratio rose to 5.676:1. Disabled and inline treatments retain their own colors. |
| UX-1 | pass | artifacts/win32ui-review/boards/startup.png, ExplicitInitializationReplacesPriorChoice, BothBootstrapsStaySilentAndSavedSystemWins | Both explicit choices round-trip. System stayed System and resolved to Dark. No startup token notification. |
| UX-2 | pass | artifacts/win32ui-review/boards/fields.png, StandardHintPaintAndFocusRules | Tab hid the hint unless retained. Clear kept it hidden until blur. |
| UX-3 | pass | artifacts/win32ui-review/boards/grid.png, NumberOrderMatchesObjectPathIncludingMissingValues, GetterFailurePreservesOrderAndCancelsEdit | Pointer and keyboard preserved source selection across direction changes. Sorting ended the edit. |
| UX-4 | pass | artifacts/win32ui-review/boards/cards.png, WidthAndMetricsMoveTheNextSibling, WrappedResizeGainsAndLosesVerticalScroll, UnwrappedMetricsFollowScaleAndReapplyBoxConstraints | 92 of 96 card pairs match at `3b49e5629`, including the constrained and same-size edits; the four 960x640 narrow pairs differ by design. Reflow on resize rests on the eight 1200x800 and 1600x1000 pairs (`WrappedResizeGainsAndLosesVerticalScroll` changes the text of a wrapped label, not its size); at `3b49e5629` the four 960x640 panels captioned "Width 280, no resize" show the assigned `Width` laid out at the next paint with no resize: 280x45 with the sibling at y=73 (Flat: 280x50, y=78), as the resized pairs, where `2d93d6e46` kept the stale 280x88 (see Grid and cards and Recapture at 3b49e5629). |
| OP-1 | pass | artifacts/win32ui-review/boards/startup.png, artifacts/win32ui-review/boards/fields.png, artifacts/win32ui-review/boards/grid.png, artifacts/win32ui-review/boards/cards.png | 420 pairs across 62 detail sheets, captured again at `3b49e5629` on 2026-12-15 (capture `20261215-001439`): against the capture at `2d93d6e46`, 416 equal outside the title bar or inside the listed animated and caret regions, and the four 960x640 "Width 280, no resize" panels change as the size-layout spec (docs/dforge/specs/2026-12-14-control-size-layout-design.md, UX-1) requires. Scale checks above 100% used app zoom and test scales. |
| OP-2 | pass | DataGridSortByTests.WarmPriceBudget, DataGridSortByTests.NumericKeysAreNeitherPooledNorLeftOnTheManagedHeap, ReportColumnTimes | Four warmed Price calls each used 100,000 reads. They allocated 1,200,200 managed bytes at `acd8d8e26` and 400,176 at HEAD, where the keys sit in native memory that is freed when the sort ends. |
| OP-3 | pass | CardsSceneTests.EditedCardReusesOtherLabelLayouts, SceneRunnerTests, artifacts/win32ui-review/boards/cards.png | Three qualified runs per build. The edit required one native layout and zero for unrelated labels. |

## Automated checks

- The dforge Windows guide is unverified. The demo harness launched, drove controls, captured clients, checked state and closed each process. All 34 candidate launches exited successfully with empty error logs. No tracked walkthrough or scene process remained.
- The figures in this report are those of the capture at `2d93d6e46` on 2026-12-14 unless a commit is named. Recapture at HEAD below compares it with the capture at `c1cf91def` earlier that day and with the capture at `acd8d8e26` that this report first recorded.
- The 12 explicit launches each passed 22 state checks. Each physical hover required a window hit and `IsHovered`. All before and after panel names, dimensions, observed control details and effective modes matched. The explicit Light capture correction is reported separately. The compositor measured every caption before drawing unscaled crops.
- The 24 matched gallery references cover TextBox, DataGrid and Card in Neutral and Sand at 1200x800. All 16 DataGrid and Card references matched pixel for pixel. All eight TextBox references changed. See `gallery.csv` in the candidate walkthrough.
- The 48 recorded paint samples in [contrast.csv](../../../../artifacts/win32ui-review/boards/contrast.csv) compare the actual foreground and field fill. Every baseline ratio was below 4.5:1. Light Neutral rose from 2.713 to 5.676 and Light Sand from 2.269 to 6.637. Ratios apply to enabled standard fields. The Flat preset is separate from a control's flat flag.
- A combined Release run of the five focused filters passed 1,759 tests, zero skipped. See `artifacts/win32ui-december/d5a91ef38/task7/focused.cmd.txt` and `focused.log`. Earlier checks and negative tests are recorded in `.dforge/sdd/2026-12-13-win32ui-december/progress.md`.
- After review, `artifacts/win32ui-december/review-ccdfab3e8/reviewed-tests.ps1` passed 1,831 focused and acceptance cases. Both explicit tests then passed in separate processes. After the second fix wave, a Release run of eleven class filters at `2548fdaf4` passed 1,132 cases with none failed and five explicit tests not run (`artifacts/win32ui-december/requalify-20261214/focused-2548fdaf4.log`); `c1cf91def` differs from that commit in two documents only. After the merge of origin's `master`, the same eleven filters and `WindowMinSizeTests` passed 1,141 cases at `2d93d6e46`, with none failed and the five explicit tests not run (`artifacts/win32ui-december/merge-2d93d6e46/focused.log`). The sort probe verifies each notification, direction and ordering outside the timed call. The private Roboto fixture stays isolated.
- `AdvanceAndRedrawInOneStepFailWithoutFigures` rejects duplicate delivery at settlement, warmup and measurement. `FailedMetricsDoNotReportASuccessfulLayout` checks that DirectWrite errors propagate before the observer and cache. A2 and A10 rely on internal instrumentation. A6 uses the live selection and deletion sequence alongside headless tests, which cannot inspect a native EDIT selection.

## Walkthrough and evidence index

The control baseline was `c87cfdf6a`, after qualification and before control edits. The comparison build is `3b49e5629`, captured on 2026-12-15 (capture `20261215-001439`); the earlier comparison captures, at `acd8d8e26`, `c1cf91def` and `2d93d6e46`, are kept beside it. Each column names its panel directory relative to [boards](../../../../artifacts/win32ui-review/boards/). Every filename has a matching text record. Full-size sheets are grouped by preset, requested mode and launch size under `after/20261215-001439/sheets/`. A narrow card ends at 960x640 even when the filename identifies a larger launch size; in a 960x640 launch the same step resizes nothing, and its panel is captioned "Width 280, no resize".

The local driver in `.dforge/ui-ux/win32ui-december/walk/Program.cs` derives from the demo App. It uses forwarded page navigation and real controls. The fresh Debug builds used isolated build servers. The driver applied configuration at launch, opened ThemeSettings, read `CaptureState` and changed public properties on the UI thread directly. No managed debugger was attached. Each System launch had a private settings file. The walkthrough uses directed window messages for clicks and keystrokes and a physical cursor for hover. It does not establish system-wide keyboard navigation or UI Automation support.

| Local evidence under `.dforge/ui-ux/win32ui-december/` | Baseline | Candidate |
|---|---|---|
| Run folder | `before-20261213-1536/` | `after-20261215-001439/` (earlier: `after-20261214-123417/` at `2d93d6e46`) |
| First 1200x800 Default Light demo PID | 23768 | 40736 |
| Launch records, 90 seconds per process | `matrix/results.txt`, `geometry/results.txt`, `hover/results.txt` | Same relative paths |
| Original images and observed values | Each launch folder and its `walk.log` | Same layout, plus run-level `comparison.csv`, `controls.csv`, `edit-pixels.csv` |

The only physical scale was 96 DPI. At 960x640 the live app used 125%, 150% and 200% zoom in all four explicit theme combinations. The geometry checks also exercised window test scales. Physical monitor transitions at those scales remain untested. Windows contrast themes and an accessibility tree audit were outside the approved scope. No appearance changes outside the contract were evaluated.

### Startup and fields

The startup sheet shows the mode selector for both presets. In the 36 launch and settings pairs, 24 Dark or System content regions matched exactly. All 12 Light regions changed at the selection. Title bars varied with activation and were excluded from that content comparison, keeping the originals intact.

The field sheet follows rest, hover, Tab, retained focus, typing, Ctrl+A and Delete, then Tab out. The input mixed an accent, Hebrew and an emoji. The long case used 150 consecutive W characters. The same field was restored between read-only, disabled, invalid and Sand states. At 100% the target field and adjacent value matched exactly in all 60 focused-hidden, filled, cleared, disabled and long pairs. The 84 other target regions changed where hints were visible. Three Sand pairs also caught the adjacent caret blinking. Wider crops can include additional hints. Supplemental selected and inline captures are in `boards/{before,after}/task4-fields/` under `artifacts/win32ui-review/`. The inline case directly toggled InlineHost.

### Grid and cards

The Age header cycles through ascending, descending and reset. A click selected source 0, Down selected source 1 and that identity survived all three changes. F2 opened source 0 for editing. Sorting ascending cancelled it. Ctrl+Up focused the header and Enter switched to descending. All 120 state records matched. Of the 18 pixel differences, 13 were confined to the animated arrow and five to the dark editor border, including its rounded corners. The other 102 crops matched exactly.

In a separate visible Card, wrapping the longer title moved the sibling from y=52 to 73. With a 126 px title it reached 116.

The last card step sets the title's `Width` back to 280 and resizes the window to 960x640. In the eight 1200x800 and 1600x1000 launches the resize runs a layout pass, and the label reflows to 280x45 with its sibling at y=73 (Flat: 280x50, y=78): these eight pairs are the evidence for reflow on resize. `WrappedResizeGainsAndLosesVerticalScroll`, despite its name, changes the text of a wrapped label inside a scroll viewer and resizes nothing. Up to `2d93d6e46`: in the four 960x640 launches the window already has that size, so nothing is resized, and assigning `Width` requested no layout by itself (`Control.Width` records the explicit size and updates the bounds only). Those four panels therefore show the label 280 wide with the height it had under the 126 px constraint (88; Flat 122), its sibling still at y=116 (Flat 150) and an empty band under the two painted lines. Baseline and candidate are identical there, pixel for pixel and in the recorded bounds, so the behaviour predates this work and no change of this plan touches it; the panels are captioned "Width 280, no resize" for what they show, they are not offered as resize evidence, and the stale geometry after an explicit `Width` assignment without a layout pass is reported to the owner as a finding outside this plan. No named test covers a width change with no text change and no layout pass.

That finding was fixed by the size-layout plan (docs/dforge/plans/2026-12-14-control-size-layout.md): from `fea6e0e4f` an assigned `Width` or `Height` is laid out once before the next paint. At `3b49e5629` the four 960x640 panels show the label 280x45 with its sibling at y=73 (Flat: 280x50, y=78), the same geometry as the eight resized pairs, and no empty band; `SizeLayoutSetterTests.A_narrower_wrapped_label_moves_its_sibling_at_the_flush` covers a width change with no text change and no resize. The baseline `c87cfdf6a` keeps the stale 280x88, so these four pairs now differ by design.

The mono change from 25.1 to 25.2 repainted with y=49 unchanged. That capture is rendered offscreen and its title wraps, so it shows geometry only. The repaint of a warmed, unwrapped mono label on screen was checked by a separate live probe, recorded under Verification in [the renderer performance note](../../../win32ui/reviews/2026-12-13-renderer-performance.md): one presented frame per edit, with the label's width and its sibling's bounds unchanged. Its source and logs are local, in `artifacts/win32ui-renderer-e295e224d/presented/` (`Program.cs`, `present-new2-0.log`: `frames=1` for each of four edits, 36, 0, 36 and 0 pixels changed, `stableBounds=True`). The workload remained at its original scroll position. The native probe recorded 900 distinct cold labels, then zero layouts warm, then one for the edited label alone. The pre-cache warm count was 900. In `artifacts/win32ui-december/d514f7909/labels/`, `scales.csv` records 36 geometry checks and `font-regular.log` shows a late private Roboto registration changing 995x20 to 994x18, equal to fresh measurement.

### Recapture at 3b49e5629 (2026-12-15)

The size-layout plan changed UI files under these controls (the pending host layout, the authored-size operation, and the hosted cell, inline editor, find bar and NodeGraph placement), so the whole walkthrough ran again with the same script, driver and baseline (`artifacts/win32ui-december/review-ccdfab3e8/recapture.ps1`), capture `20261215-001439` at `3b49e5629`: 34 launches, every one exited 0. The script's verify step stopped at `cards-narrow-Default-Dark-960x640`, because that panel's recorded bounds no longer equal the baseline's stale ones. Its copy of the composer came from the first run folder, so the boards it composed carried two old captions ("1,200,200 B" on the grid header, "Resize to 960×640" on the 960x640 narrow cards); the composer of the `2d93d6e46` run, which reads "400,176 B managed" and "Width 280, no resize", was copied into `after-20261215-001439/` with its capture id and revision replaced and the four boards and 62 sheets composed again. A copy of the verify step that lets exactly the four `cards-narrow-*-960x640` records differ (`after-20261215-001439/verify-a22.ps1`) then ran to the end, exit 0: 420 pairs across 62 sheets, every effective mode as expected, and the four panels whose records differ from the baseline (`comparison.csv`, `DetailsMatch`) are exactly `cards-narrow-{Default,Flat}-{Dark,Light}-960x640`; the pixel step (`pixels.ps1`) ran after it, exit 0 (`artifacts/size-layout/task9/december/verify-a22.log`, `pixels.log`). `compare-captures.ps1 -Old 20261214-123417 -New 20261215-001439` (`artifacts/size-layout/task9/december/head-vs-2d93d6e46.csv`):

- All 24 gallery stills are identical.
- Of the 420 panels, 357 are identical and 36 differ in the 36 title bar rows only.
- 23 differ below the title bar inside the regions listed below: the 10 by 10 pixel sort arrow in 16 grid panels, the border of the dark cell editor in three panels (one level of 255), and the two-pixel caret strip in one cleared and three Sand field panels.
- The four `cards-narrow` 960x640 panels differ in pixels and in their records: the label is 280x45 (Flat 280x50) and its sibling at y=73 (Flat 78), where `2d93d6e46` showed 280x88 (Flat 280x122) and y=116 (Flat 150). See `artifacts/win32ui-review/boards/after/20261215-001439/sheets/*-960x640/cards.png`.

CI at `3b49e5629`: push run 49344651584 succeeded (attempt 2; attempt 1 failed only on a tool-test signal timeout outside this work), and the scenes dispatch 49344689925 reports `budget: within` with every scene's `passes=` equal to run 49260509966's.

### Recapture at HEAD (2026-12-14)

After the capture at `acd8d8e26`, three renderer, editor and memory passes, the review fixes of `9761e8b86` and two merges of `master` changed UI files. None intends a visible change in these controls. The whole walkthrough was therefore run again with the same scripts, driver and baseline (`artifacts/win32ui-december/review-ccdfab3e8/recapture.ps1`), twice: at `c1cf91def` (capture `20261214-095113`), and at `2d93d6e46` (capture `20261214-123417`) after the merge of origin's `master` at `a0fc376ae`. That merge changed one file in the controls, `src/Darkraise.Win32UI/Controls/Window.cs` (sizing of a window created hidden), and seven editor files outside this walkthrough. Each time the Debug demo and driver were built fresh, all 34 launches exited 0 with `walk complete` and empty error logs, the 22 state checks passed in each of the 12 explicit launches, and no demo or driver process was left. The four boards and 62 sheets under `artifacts/win32ui-review/boards/` were composed from the capture at `2d93d6e46`, and are now composed from the capture at `3b49e5629` (see Recapture at 3b49e5629).

`artifacts/win32ui-december/requalify-20261214/compare-captures.ps1` compares two captures file by file. The capture at `2d93d6e46` against the one at `c1cf91def` (`artifacts/win32ui-december/merge-2d93d6e46/head-vs-c1cf91def.csv`):

- All 24 gallery stills are identical.
- All 420 state records are equal once the build id is removed.
- Of the 420 panels, 367 are identical and 34 differ in the 36 title bar rows only, which follow window activation.
- The other 19 differ below the title bar, each inside one small region: the two-pixel caret strip in one cleared field, the 10 by 10 pixel sort arrow in 15 grid panels (it is animated when captured), and the border of the dark cell editor in three panels, by one level of 255 in one channel.

The capture at `c1cf91def` against the one at `acd8d8e26` (`recapture/head-vs-acd8d8e26.csv` beside the script) gave the same picture: 24 stills identical, 420 records equal, 366 panels identical, 34 differing in the title bar rows, and 20 in the same three regions. The two earliest captures, at `d5a91ef38` and `acd8d8e26`, differ from each other in those regions and in the caret beside the Sand field: 22 panels (`recapture/d5a91ef38-vs-acd8d8e26.csv`). No difference found follows the build.

The grid board's caption gives the allocation of a warmed Price sort at HEAD, 400,176 managed bytes: `9761e8b86` moved the keys to native memory, which the sort frees, so they are neither pooled nor left on the managed heap. The figure at `acd8d8e26` was 1,200,200.

## Work and timing comparisons

Price measurements are per warmed ascending sort of 100,000 deterministic rows in Release JIT. The earlier getter read 3,850,148 keys and allocated 92,803,688 bytes per call. The new counts met both limits in all four trials: 100,000 key reads, and 1,200,200 managed bytes at `acd8d8e26` or 400,176 at HEAD (`artifacts/win32ui-december/requalify-20261214/focused-2548fdaf4.log`). See `artifacts/win32ui-december/grid-before-20261213-174910/sort.log` and `grid-after-20261213-175039/sort.log` in the same parent. The separate mixed NativeAOT scene under `3738cf5d2/grid/` recorded action medians of 23.615 and 13.185 ms and frame medians of 1.456 and 1.329 ms. Covered launches were excluded.

The cards scene ran on the same Windows workstation and monitor, hardware rendering, 960x640 at scale 1, with 1,852 controls. Each process completed 30 warmups and 200 measurements with a visible, unobstructed foreground window. No debugger or responsiveness polling ran during qualification. The earlier missing events at 44 and 57 were reproduced under external hung-window checks. See `artifacts/win32ui-december/7d940e8b8/findings.md`. The historical caller remains unknown.

Each cell gives p10 / median / p90 in milliseconds. Action includes layout work. These observations describe this machine.

| Build and run | Action | Layout | Paint | Present | Frame |
|---|---|---|---|---|---|
| c87cfdf6a 1 | 64.809 / 69.068 / 72.753 | 64.747 / 69.002 / 72.669 | 1.792 / 1.876 / 2.107 | 0.233 / 0.266 / 0.339 | 66.838 / 71.165 / 75.246 |
| c87cfdf6a 2 | 65.012 / 69.205 / 72.380 | 64.952 / 69.147 / 72.245 | 1.802 / 1.885 / 2.102 | 0.234 / 0.266 / 0.339 | 67.031 / 71.380 / 74.631 |
| c87cfdf6a 3 | 66.031 / 69.359 / 72.339 | 65.966 / 69.295 / 72.256 | 1.802 / 1.891 / 2.131 | 0.233 / 0.271 / 0.375 | 68.238 / 71.676 / 74.483 |
| acd8d8e26 1 | 0.563 / 0.596 / 0.661 | 0.507 / 0.532 / 0.585 | 1.490 / 1.576 / 1.711 | 0.530 / 0.900 / 1.076 | 2.808 / 3.011 / 3.214 |
| acd8d8e26 2 | 0.555 / 0.589 / 0.654 | 0.500 / 0.523 / 0.576 | 1.491 / 1.572 / 1.703 | 0.563 / 0.915 / 1.122 | 2.816 / 3.025 / 3.231 |
| acd8d8e26 3 | 0.558 / 0.588 / 0.643 | 0.502 / 0.524 / 0.570 | 1.491 / 1.559 / 1.656 | 0.671 / 0.919 / 1.136 | 2.828 / 3.007 / 3.234 |

Each directory contains `1.json` through `3.json`, console logs, `desktop.log`, `exit.txt` and `sha256.txt`.

- `artifacts/win32ui-december/c87cfdf6ad21dff67a72a60ba2ebff171ad56e5a/3e052919-91b0-4f48-bf15-adb78705f037/`
- `artifacts/win32ui-december/acd8d8e26292a8197f0270f56921b2194351b6d6/eb507fe1-d44f-43c4-b094-d4e78b83ada0/`

### Matched comparison under one runner (2026-12-14)

The two builds in the table above did not run the same checks. The runner at `c87cfdf6a` accepted a missing settling sample, so its first continuity check could be skipped, and it took a frame delivered before the redraw as that step's sample. The runner used for `acd8d8e26` fails the scene in both cases. The `c87cfdf6a` rows therefore show three passes under the earlier rule, and the table is not a matched comparison.

Both sides were measured again on 2026-12-14 with one runner, the one at `2548fdaf4`: the settling sample is required, and each step must deliver exactly one sample during its synchronous redraw. The baseline is the `src/` tree of `c87cfdf6a` built with the `tests/Darkraise.Win32UI.Scenes` project of `2548fdaf4`, which uses public API only and needed no change. The candidate is `2548fdaf4`, the branch after the three later renderer, editor and memory passes, the review fixes and the merge of `master`. Both are NativeAOT builds run by the same script, one after the other, on the same workstation and monitor: hardware rendering, 960x640 at scale 1, 1,852 controls, 30 warmups and 200 measured frames per pass, a visible, unobstructed foreground window for each of the six processes. All six passes succeeded, so no settling sample was missing and no step delivered early.

| Build and run | Action | Layout | Paint | Present | Frame |
|---|---|---|---|---|---|
| c87cfdf6a controls 1 | 69.082 / 73.882 / 76.072 | 69.008 / 73.791 / 75.973 | 1.903 / 2.041 / 2.221 | 0.274 / 0.333 / 0.429 | 71.369 / 76.186 / 78.540 |
| c87cfdf6a controls 2 | 66.571 / 71.918 / 75.521 | 66.486 / 71.840 / 75.459 | 1.835 / 1.973 / 2.198 | 0.251 / 0.303 / 0.412 | 68.554 / 74.284 / 78.029 |
| c87cfdf6a controls 3 | 66.196 / 70.700 / 72.927 | 66.128 / 70.633 / 72.860 | 1.836 / 1.907 / 2.230 | 0.243 / 0.277 / 0.392 | 68.597 / 72.888 / 75.099 |
| 2548fdaf4 1 | 0.547 / 0.587 / 0.639 | 0.476 / 0.499 / 0.529 | 0.569 / 0.626 / 0.711 | 1.526 / 1.861 / 2.148 | 2.722 / 2.983 / 3.268 |
| 2548fdaf4 2 | 0.570 / 0.613 / 0.661 | 0.490 / 0.514 / 0.546 | 0.603 / 0.661 / 0.747 | 1.453 / 1.797 / 2.100 | 2.692 / 2.954 / 3.259 |
| 2548fdaf4 3 | 0.556 / 0.598 / 0.661 | 0.479 / 0.505 / 0.544 | 0.586 / 0.640 / 0.746 | 1.439 / 1.833 / 2.105 | 2.688 / 2.986 / 3.282 |

The baseline's frame medians (72.9 to 76.2 ms) are about 1 to 5 ms above the earlier-rule runs (71.2 to 71.7 ms), so the difference between the two rules does not account for the result. The candidate's frame median stays near 3.0 ms: its paint time fell from about 1.57 to about 0.64 ms since `acd8d8e26`, and its present time rose from about 0.91 to about 1.83 ms. These figures describe one machine on one day. They include the later passes, so they do not isolate the label change of this plan; the `acd8d8e26` rows above remain the closest record of that change alone.

Each run directory holds `1.json` through `3.json`, their console logs, `desktop.log`, `exit.txt`, `sha256.txt` and the script. `requalify.ps1` beside them is `1164ab4f9/qualification-foreground.ps1` with the binary, the output directory and the commit label passed in.

- `artifacts/win32ui-december/requalify-20261214/baseline-c87cfdf6a/run-1/`
- `artifacts/win32ui-december/requalify-20261214/candidate-2548fdaf4/run-1/`

After the merge of origin's `master`, `bash tools/scenes.sh cards-50` ran once at `2d93d6e46` as a check that the scene still passes, not as a fourth comparison: NativeAOT, hardware rendering, 960x640 at scale 1, 1,852 controls, 30 warmups and 200 measured frames, one sample per step. Median, 10th and 90th percentile in milliseconds: frame 3.014 / 2.776 / 3.230, action 0.553 / 0.524 / 0.605, layout 0.479 / 0.459 / 0.502, paint 0.590 / 0.553 / 0.645, present 1.942 / 1.641 / 2.174 (`artifacts/win32ui-december/merge-2d93d6e46/scenes/`). `tests/Darkraise.Win32UI.Scenes/budgets.json`, new with that merge, holds ceilings for the hosted runner only; the hosted run of the pushed branch is judged against them.

## Suite comparison

These full runs cover `d5a91ef38` before the review fixes. The run after them is described below the table. No unrelated repairs were made. Test logs and exact commands are under `artifacts/win32ui-december/d5a91ef38/task7/`. The original Debug log is `.dforge/suites/1797103864-594533.log`. The comparison in `failures.json` uses every failure in the raw logs, including parameter values and ignoring elapsed times. Only Win32UI Debug has a like-for-like baseline.

| Run | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Original Win32UI Debug | 16,001 | 14 | 2 |
| Win32UI Debug | 16,047 | 11 | 2 |
| Win32UI Release | 16,047 | 11 | 2 |
| Core Release | 28,673 | 2,614 | 6,894 |
| Core framework host Release | 5,103 | 0 | 37 |
| Editor Release, 11 shards | 4,622 | 0 | 1 |

Both `bash tools/test.sh --project all -c Release` and `bash tools/test.sh --project win32ui` exited 1. Ten Win32UI failures in each run matched the baseline by name and arguments. Five concern PreMoveDfp, four concern TIFF or other metadata preservation, and one concerns PNG/WIC parity. The previous packing, layout timing, watchdog and desktop magnifier failures did not recur.

- Debug added `LogViewTests.HoveringATrimmedLine_ShowsItsWholeTextAsATooltip_AndAShortLineShowsNone`. A popover tried to create a real window on a worker thread. It passed in both isolated runs.
- Release added `ClipboardTests.SetText_UnderTransientContention_RetriesAndSucceeds(holdMs: 15)`. The read returned an empty string. This case failed again in both isolated runs. See `isolated-Release.log` and `isolated-Debug.log`. Neither test nor the clipboard, tooltip or LogView implementation changed. The results alone do not establish the cause.
- The original log has no core or editor comparisons. Core had 2,163 imaging failures, 442 named PNG/APNG cases, five game cases, two missing `python3` cases, a manual clock guard and a discovery check. Git LFS listed 3,812 pointers and five materialized entries. The PNG parity input `tests/assets/verification/benchmark/png/images/kodim01.png` was a pointer. No assumption is made that missing assets explain every failure.

`bash tools/test.sh --project all -c Release` ran again at `2a65e86f6` on 2026-12-14, after both fix waves and the merge of `master`, and exited 1 (`artifacts/win32ui-december/requalify-20261214/heavy-2a65e86f6/`). Win32UI: 16,165 passed, 11 failed, 7 skipped; the 11 names equal those of the Release run above. Editor: 4,623 passed in 11 shards. Core framework host: 5,103 passed, 0 failed, 37 skipped. Core xUnit: 28,677 passed, 2,613 failed, 6,894 skipped, with the LFS assets still pointers. Three of those core names were not in the run above: `Worst_seeds_run_under_two_seconds(bmp-decode)` (2,046 ms against 2,000), `TestingPlatformToolingAcceptance.a7` (its NativeAOT publish did not find `vswhere.exe` on the shell's PATH) and `DataPostgresSweepAcceptance.a18` (a child test process exited 2). Run alone at `c1cf91def` with the Visual Studio installer folder on PATH, all three pass: 2 of 2 and 5 of 5 (`artifacts/win32ui-december/requalify-20261214/isolated/`). The branch changes no file under `src/Darkraise` or `tests/Darkraise.Tests` except one removed fuzz corpus input.
