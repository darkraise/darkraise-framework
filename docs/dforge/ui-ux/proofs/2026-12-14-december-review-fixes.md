# UI proof: December review fixes

**Contract:** touch
**Fingerprint:** f70e3b2ffd22f909
**Judge:** ship f70e3b2ffd22f909 — docs/dforge/ui-ux/proofs/2026-12-14-december-review-fixes.judge.md
**Platform:** Windows build 26300, Win32UI, hardware Direct2D and DirectWrite
**Viewports:** 960x640, 1200x800, 1600x1000 logical pixels; 125%, 150% and 200% app zoom at 960x640
**Themes:** Default and Flat, each in Light and Dark
**Evidence:** local

## Delta

**UI/UX depth:** touch — commit `9761e8b86` closes eight review findings in sorting, text layout caching, the spinner arc, the editor's occurrence search and paint splitting, and intends no visible change

- **UI-1** — The DataGrid, Spinner, CodeDisplay, Code Editor, LogView and Button demo pages render as the base
  commit `83b74e6be` renders them, in Default and Flat, Light and Dark.
- **UI-2** — Spinner: the 270 degree arc is drawn at every phase, with round caps and no stray spoke, in each size
  and variant, and it turns over time in the live window.
- **UI-3** — Text: with more recurring texts than the layout cache holds (384), every text is drawn, successive
  whole frames of the live window are identical, and no layout is built after the first frame.
- **UX-1** — DataGrid numeric sort by pointer, on worst-case rows (60 rows, duplicates, both limits, two NaN
  values, one long mixed-script name): a header click cycles ascending, descending and source order; NaN sorts
  first ascending and last descending; the selected source row stays selected.
- **UX-2** — DataGrid numeric sort by keyboard: Ctrl+Up moves focus to the header, which shows its focus ring, and
  Enter cycles the same three orders.
- **UX-3** — Editor, caret on a word that repeats: every visible occurrence is highlighted, also when only one is
  visible and when the caret line is scrolled out of view.
- **UX-4** — Editor, caret on a word that occurs once: nothing is highlighted at any scroll position, and scrolling
  does not search the document again.
- **UX-5** — Editor by keyboard: arrow keys inside a word keep its highlights; a single-line selection highlights
  each exact match; typing a second copy of a unique word highlights both; undo removes the highlight.
- **UX-6** — Window, two changes far apart in one frame: both are repainted, nothing between them changes, and the
  desktop equals a whole repaint of the same tree.
- **UX-7** — A label whose font family gains a registered collection is measured again.
- **OP-1** — Proven at 960x640, 1200x800 and 1600x1000 in the four theme combinations, and at 125%, 150% and 200%
  app zoom in Default Dark and Flat Light, on a 96 DPI monitor.
- **OP-2** — No visible change against `83b74e6be`: outside the differences the base build shows between two
  runs of itself, the captures and state records of HEAD equal the base build's.
- **OP-3** — The tests added with the fixes and the focused Win32UI test classes pass.

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/december-review-fixes/gallery/head-1200x800/default_comfortable_dark_034_DataGrid.png, .dforge/ui-ux/december-review-fixes/gallery/head-960x640/flat_comfortable_light_118_Spinner.png, .dforge/ui-ux/december-review-fixes/gallery/head-1600x1000/flat_comfortable_dark_025_CodeDisplay.png, .dforge/ui-ux/december-review-fixes/gallery/head-1200x800/default_comfortable_light_024_Code-Editor.png, .dforge/ui-ux/december-review-fixes/gallery/head-960x640/default_comfortable_dark_081_LogView.png, .dforge/ui-ux/december-review-fixes/gallery/head-1600x1000/flat_comfortable_light_014_Button.png | 72 gallery captures per build (6 pages, 4 theme combinations, 3 sizes). 70 are byte-identical to the base build's; the other two differ by one pixel in the first of 11 HEAD runs only. The counts are in `.dforge/ui-ux/december-review-fixes/gallery-summary.txt`. |
| UI-2 | pass | .dforge/ui-ux/december-review-fixes/run/head/Default-Light-960x640/panels/spinner-phase0-Default-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Light-960x640/panels/spinner-phase2-Default-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Dark-1600x1000/panels/spinner-phase3-Flat-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-960x640-zoom200/panels/spinner-phase2-Default-Dark-960x640-zoom200.png, .dforge/ui-ux/december-review-fixes/run/head-live/screen/spinner-live0-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head-live/screen/spinner-live2-Default-Dark-1200x800.png, SpinnerTests | Four pinned phases per run equal the base build's in all 18 runs. Unpinned, four desktop grabs 230 ms apart each changed 1,224 to 1,286 pixels (progress 0.218, 0.500, 0.828, 0.125). |
| UI-3 | pass | .dforge/ui-ux/december-review-fixes/overfull/head/screen/overfull-frame0-Default-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/overfull/head/screen/overfull-frame5-Default-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/overfull/base/screen/overfull-frame5-Default-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/screen/text-CodeDisplay-frame5-Default-Dark-1200x800.png, IncrementalRenderTests.MoreRecurringTextsThanTheCacheHoldsKeepItFullWithoutRebuilding | Worst case seeded in the live window: 420 distinct labels added to the Spinner page, all in view, 484 text draws per frame against a cache of 384 (`.dforge/ui-ux/december-review-fixes/overfull/head/results.tsv`). HEAD: 384 cache hits and no layout built in each of frames 1 to 5; the base build: 0 hits in those frames, the rebuilding the fix removes. All six desktop grabs are identical within each build and between the builds (same hash in both `results.tsv`). No demo page of its own draws more than 384 texts per frame: on CodeDisplay and DataGrid the 216 whole frames of the matrix (110 to 359 hits) each equal their frame 0, with no layout built after frame 0. |
| UX-1 | pass | .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-1200x800/panels/grid-selected-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-1200x800/panels/grid-pointer-ascending-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-1200x800/panels/grid-pointer-ascending-selected-row-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-960x640/panels/grid-pointer-descending-Flat-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-960x640/panels/grid-pointer-descending-selected-row-Flat-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-960x640/panels/grid-pointer-descending-end-Flat-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Light-1600x1000/panels/grid-pointer-reset-selected-row-Default-Light-1600x1000.png, DataGridSortByTests.NumberOrderMatchesObjectPathIncludingMissingValues, DataGridSortByTests.NumericKeysAreNeitherPooledNorLeftOnTheManagedHeap | After a sort the capture at the top shows the first rows (NaN, NaN, 0 ascending; 120, 120 descending) and the focused cell, which stays at display row 2. The selected source row, `Row 01` (age 31), moves to display row 19 ascending and 42 descending and out of view, so `-selected-row` scrolls to it and shows its selection tint, and `-end` shows the last rows (0, NaN, NaN descending). The driver checks the order of all 60 rows after each click. Age is not nullable in the demo, so missing values are covered by the test only. Base and HEAD: `.dforge/ui-ux/december-review-fixes/grid-summary.txt`. |
| UX-2 | pass | .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-1200x800/panels/grid-keyboard-header-Flat-Light-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-1200x800/panels/grid-keyboard-ascending-Flat-Light-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Flat-Light-1200x800/panels/grid-keyboard-ascending-selected-row-Flat-Light-1200x800.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-960x640/panels/grid-keyboard-descending-Default-Dark-960x640.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-960x640/panels/grid-keyboard-descending-end-Default-Dark-960x640.png, .dforge/ui-ux/december-review-fixes/run-grid/head/Default-Dark-960x640/panels/grid-keyboard-reset-Default-Dark-960x640.png | Same order checks and extra captures as UX-1. |
| UX-3 | pass | .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-repeat-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-repeat-scroll120-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Light-1600x1000/panels/code-repeat-scroll240-Flat-Light-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Light-960x640/panels/code-repeat-scroll400-Default-Light-960x640.png, CodeDisplayOccurrenceTests | Caret on `_stock` at line 10: 1 highlight at scroll 0 (the only visible one), then 4, 5 and 4 as the view scrolls past the caret line. |
| UX-4 | pass | .dforge/ui-ux/december-review-fixes/run/head/Flat-Dark-1600x1000/panels/code-unique-Flat-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Dark-1600x1000/panels/code-unique-scroll120-Flat-Dark-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Light-1200x800/panels/code-unique-scroll400-Default-Light-1200x800.png, IncrementalRenderTests.ScrollingDoesNotSearchTheDocumentAgainForTheSameWord | Caret on `InventoryService`: 0 highlights at five scroll positions in all 18 runs, and the count of lines searched did not rise between them. |
| UX-5 | pass | .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-edit-repeat-right-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-edit-selection-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-edit-unique-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-edit-typed-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Light-960x640/panels/code-edit-undone-Flat-Light-960x640.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/panels/code-edit-undone-Default-Dark-1200x800.png | Right, Right keeps 3 highlights on `Fibonacci`; selecting `Fibo` shows 3 exact matches; `shortcuts` shows none, then 2 after Ctrl+End and typing a second copy, then none after Ctrl+Z restored the text. |
| UX-6 | pass | .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/screen/split-0-rest-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/screen/split-1-after-two-changes-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-1200x800/screen/split-2-after-whole-repaint-Default-Dark-1200x800.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Light-960x640/screen/split-1-after-two-changes-Flat-Light-960x640.png, PartialPaintTests, IncrementalRenderTests.DistantChangesLeaveTheCleanMiddleUntouched | In all 18 runs the paint after the two colour changes drew two rectangles (2 partial paints, 0 whole, 1% to 7% of the client area) and the desktop grab after it equals the grab after a whole repaint, pixel for pixel. |
| UX-7 | pass | Win32UIDecemberAcceptanceTests.a9_a_family_that_gains_a_registered_collection_is_measured_again | Test only: the walkthrough registers no font. |
| OP-1 | pass | .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-960x640/panels/grid-rest-Default-Dark-960x640.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Light-1600x1000/panels/spinner-phase1-Flat-Light-1600x1000.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-960x640-zoom125/panels/code-repeat-Default-Dark-960x640-zoom125.png, .dforge/ui-ux/december-review-fixes/run/head/Flat-Light-960x640-zoom150/panels/grid-keyboard-ascending-Flat-Light-960x640-zoom150.png, .dforge/ui-ux/december-review-fixes/run/head/Default-Dark-960x640-zoom200/panels/code-edit-typed-Default-Dark-960x640-zoom200.png | 18 walkthrough runs per build, 42 records each. Zoom is the app's zoom on a 96 DPI monitor; no other physical scale was available. |
| OP-2 | pass | .dforge/ui-ux/december-review-fixes/diffs/one-pixel-datagrid-zoom125-base-left-head-right.png, .dforge/ui-ux/december-review-fixes/diffs/two-pixel-page-title-flat-dark-base-left-head-right.png, .dforge/ui-ux/december-review-fixes/gallery/head-all-1200x800/default_comfortable_dark_034_DataGrid.png | 1,314 walkthrough image pairs in the last run of each configuration: 1,298 identical, 16 differ in the title bar rows only, none differs below them. 756 state records: none differs (`.dforge/ui-ux/december-review-fixes/comparison-summary.txt`). Two configurations differed by one pixel in an earlier run; in both, the base build later produced HEAD's pixels. See Differences found. |
| OP-3 | pass | IncrementalRenderTests, PartialPaintTests, DataGridSortByTests, MemoryWorkloadTests, Win32UIDecemberAcceptanceTests, CodeDisplayOccurrenceTests, SpinnerTests, UiDataPipelineTests, InteropDeclarationTests | One Debug run of these nine classes: 164 passed, 0 failed, 3 explicit tests not run (`.dforge/ui-ux/december-review-fixes/focused-tests.log`). |

## Automated checks

- The dforge Windows guide is unverified. Of its steps, launch, drive, screenshots and light and dark ran, through
  the project's own demo and a local driver; a high-contrast theme and a UI Automation tree audit did not run and
  are outside this delta.
- Every walkthrough process exited 0 with `walk complete`: 24 matrix runs, 12 zoom runs, 1 live spinner run, 2 worst-case
  text runs, 24 grid runs with the selected-row and end captures (`.dforge/ui-ux/december-review-fixes/run-grid/`) and the repeats named below. No demo or driver process was left running.
- Order check inside the driver: after every sort it compares all 60 ages with `double.CompareTo` and throws on a
  pair out of order. It never threw.
- Focused tests: 164 passed, 0 failed. The full Win32UI suite was not run again in this session; the handoff of
  2026-12-13 records its last run on this commit (16,163 passed, 13 failed, 11 of them known).
- No contrast or accessibility scan ran: the commit changes no colour, label or focus order.

## How it was driven

`.dforge/ui-ux/december-review-fixes/walk/Program.cs` derives from the demo's `App` and was built twice: against the Debug demo of the base
commit (exported with `git archive` and built outside the repository) and against HEAD's. It opens the real demo
window, makes it topmost, parks the pointer below it, pins the animation clock as the demo's capture harness does,
and then:

- replaces the inline-editing grid's rows through `ItemsSource` with the worst-case rows;
- clicks rows and headers and presses keys with window messages (`WM_LBUTTONDOWN`, `WM_KEYDOWN`, `WM_CHAR`);
- places the editor caret with `GoToPosition` and `Select`, and scrolls with `VerticalScrollOffset`;
- saves an offscreen render of the client after each step (`full/`, cropped in `panels/`) and one record of the
  control's state (`results.tsv`);
- for UX-6 and UI-3 reads the desktop with `BitBlt` (`screen/`), so the pixels are the hardware render target's.

Not covered: a physical pointer or keyboard, the mouse wheel, system-wide focus, and any monitor scale but 96 DPI.

## Differences found

`.dforge/ui-ux/december-review-fixes/comparison-summary.txt` holds the last comparison. No difference found follows the build:

- **One or two text-edge pixels, 10 to 18 of 255 in one channel.** Each case was repeated, and in each the base
  build produced both variants or HEAD's:
  - Gallery, `C#` label of the CodeDisplay page, Flat: differs in the first of 11 HEAD runs; the 10 later HEAD runs
    and all 10 base runs are identical (`.dforge/ui-ux/december-review-fixes/gallery-summary.txt`).
  - Desktop grabs of the DataGrid, Flat Light at 150%: the base build's first run differs from HEAD's by one pixel
    in six grabs; its next three runs and all four HEAD runs give one hash (`.dforge/ui-ux/december-review-fixes/zoom150-repeats.txt`).
  - Desktop grabs of the DataGrid, Default Dark at 125%: the same pattern; the first base run differs, two repeats
    of each build give HEAD's first hash (`.dforge/ui-ux/december-review-fixes/first/` against `.dforge/ui-ux/december-review-fixes/run/head/Default-Dark-960x640-zoom125/results.tsv`).
  - All-pages capture: the base build differs from its own repeat in the same way on 16 pages.
- **Title bar rows.** They follow whether the window was active when captured.
- **All 151 demo pages at 1200x800, four theme combinations, two runs per build (856 captures each).** In the
  second run 758 pairs are identical, 88 differ in the title bar only and 10 differ below it, all on the Dialog
  anatomy, Image Editor: Surfaces and CommandPalette pages. Those three pages also differ between two runs of the
  same build (`.dforge/ui-ux/december-review-fixes/all-pages-repeat.txt`), so the capture of them is not repeatable in either build.
- **Cache hit counters.** HEAD's first frame after a page change reports two fewer hits than the base build's in
  the Flat runs at 960x640, as the new admission rule intends; the frames are identical.
