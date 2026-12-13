## Verdict
verdict: ship f70e3b2ffd22f909
scores: coverage 17 / fidelity 18 / states 17 / deviations 17

## What was read

- Criteria: `criteria/ui-ux-proof.md` (dforge 5.10.0).
- Contract: the `## Delta` section of `docs/dforge/ui-ux/proofs/2026-12-14-december-review-fixes.md` (touch depth, 13 items).
- All 52 screenshots the Results table cites were opened, one by one. None was missing or unreadable.
- Six further captures from the evidence folder were opened to settle points the cited ones left open (named below).
- Text evidence read: `comparison-summary.txt`, `gallery-summary.txt`, `grid-summary.txt`, `zoom150-repeats.txt`,
  `all-pages-repeat.txt`, `focused-tests.log`, `overfull/{head,base}/results.tsv`, `run/head-live/results.tsv` and
  `walk.log`, `run/head/Default-Dark-1200x800/results.tsv`, `run-grid/{head,base}/Default-Dark-1200x800/results.tsv`,
  the hash columns of `run/base/Default-Dark-1200x800`, `run/{base,head}/Flat-Light-960x640-zoom150` and the
  desktop-grab rows of `run/{base,head}/Default-Dark-960x640-zoom125`, four more `walk.log` files, and the driver
  `walk/Program.cs` in full.
- Tests read: `SpinnerTests.cs`, `CodeDisplayOccurrenceTests.cs`, `PartialPaintTests.cs`, `IncrementalRenderTests.cs`,
  `DataGridSortByTests.cs` (all whole), and `a9_a_family_that_gains_a_registered_collection_is_measured_again` in
  `win32ui-december.acceptance.cs`. `MemoryWorkloadTests`, `UiDataPipelineTests` and `InteropDeclarationTests` were
  confirmed to exist as classes; their bodies were not read (they back OP-3 only through the log).
- Source read to interpret a counter: `Direct2DDrawingContext.FindLayout` and its cache fields.
- No state boards exist for this proof, as the dispatch says.

Not possible on this seat: recomputing image hashes. Byte-identity claims were checked by comparing the hash columns
the driver wrote for base and HEAD in the sampled runs, and by looking at base and HEAD captures side by side.

## Scores

### Every Item Has Evidence: 17

Every Delta item has a Results row, and every row's evidence opened and shows its item.

| ID | What the opened evidence shows |
|---|---|
| UI-1 | The six pages render in the six cited captures (DataGrid, Spinner, CodeDisplay, Code Editor, LogView, Button), covering both presets, both modes and all three sizes between them. `gallery-summary.txt`: 70 of 72 identical, the two others (Flat CodeDisplay at 1200x800) identical in 10 later HEAD repeats and all base repeats. Base and HEAD DataGrid captures opened side by side show no difference. |
| UI-2 | Phase 0 and phase 2 (Default Light 960x640) and phase 3 (Flat Dark 1600x1000) show the arc at different angles over the faint track in all three sizes and all three variants, no spoke. `spinner-live0` and `spinner-live2` show different arc positions; the record gives 1,224 to 1,286 changed pixels between grabs. `SpinnerTests` asserts track plus arc and that the spin advances. |
| UI-3 | `overfull-frame0` and `frame5` (HEAD) and `frame5` (base) show all of T000 to T419 drawn and look identical; both `results.tsv` carry one hash (`a75b785461b21a9d`) for all six frames in both builds. HEAD frames 1 to 5: `layouts-created=+0`, `cache-hits=+384`, `text-draws=+484`; base frames 1 to 5: `cache-hits=+0`. The named test asserts `(capacity, 0)` hits and creations for three frames. |
| UX-1 | Selected: `Row 01` (31) tinted and outlined. Ascending: arrow up, rows NaN, NaN, 0, 18. Descending: arrow down, 120, 120, 76, 76; the `-end` capture shows 18, 0, NaN, NaN. Both `-selected-row` captures show `Row 01` tinted in its sorted place (between 29 and 32 ascending, between 32 and 29 descending). Reset: no arrow, source order, `Row 01` selected. The long mixed-script name is drawn with an ellipsis. Records carry `source=1` throughout and the full order of 60 rows. Both named tests were read. |
| UX-2 | Header focus ring on `Age` is visible in `grid-keyboard-header`; ascending, descending and reset follow with the same orders as UX-1 and the ring kept on the header. |
| UX-3 | Scroll 0: one highlight, on the caret line. Scroll 120: line 10, both on line 16, line 21. Scroll 240 (Flat Light 1600x1000): lines 16 (two), 21, 23, caret line out of view. Scroll 400 (Default Light 960x640): lines 28, 30, 35. Every `_stock` in view is highlighted in each capture. |
| UX-4 | Caret in `InventoryService`: no highlight at scroll 0, 120 or 400, including on the `_stock` words in view. Records: `highlights=0` and `lines-searched=110` at all five scroll positions. The named test asserts the scan counter does not rise. |
| UX-5 | Right, Right: caret inside `Fibonacci`, three highlights. Selection of `Fibo`: the selection plus two `Fibo` highlights. `shortcuts` unique: none. After typing: line 7 reads `} shortcuts` and both copies are highlighted (clearest in the 200% capture cited under OP-1). Undone: text restored, no highlight. |
| UX-6 | `split-1` differs from `split-0` only in the `Inspector` label (top right) and `CircularProgressBar` (bottom left), both red; `split-2` looks the same as `split-1`. Record: `partial-paints=+2`, `whole-paints=+0`, `differs-from-whole-repaint=0`. Flat Light 960x640 shows the same with the page title and the last output line. `PartialPaintTests` and the named theory were read. |
| UX-7 | Test only, read: the label is measured once, a second time after the family gains a collection, and not a third time. |
| OP-1 | Captures at 960x640, 1600x1000, 125%, 150% and 200% opened; 18 run folders per build exist, and the sampled `results.tsv` has 42 records. |
| OP-2 | Both diff crops opened (the one- and two-pixel differences are not visible to the eye at that magnification, which fits the stated 10 to 18 of 255). `comparison-summary.txt`: 1,298 identical, 16 title bar only, 0 content; 0 of 756 records differ. Sampled hash columns of base and HEAD agree line for line in the three runs compared. |
| OP-3 | `focused-tests.log`: total 167, failed 0, succeeded 164, skipped 3 (explicit). |

Points that keep this below 20, none of which leaves an item unproven:

- UI-2, round caps. In the cited 100% captures the largest spinner is 24 px with a stroke of about 3 px, which is not a
  readable size for the shape of a cap. `run/head/Default-Dark-960x640-zoom200/panels/spinner-phase2-…png`, opened
  from the same folder, shows round caps and no spoke clearly in every size and variant. `SpinnerTests` does not test
  caps. The row should cite the 200% capture.
- UX-5, undo. The cited `code-edit-undone-Flat-Light-960x640.png` clips line 1 before the word `shortcuts`, so it shows
  the restored text but not the word whose highlight went away. `code-edit-undone-Default-Dark-1200x800.png` shows the
  word without a highlight, and its panel hash equals that of `code-edit-unique`. The row should cite that one.
- UI-1 and OP-2 rest on summary files of hash comparisons. They agree with everything sampled, but a judge can only
  sample them.
- OP-3: the log gives totals and the three skipped tests, not the list of classes run.

### Built Matches Promised: 18

The promise is behaviour of the eight fixes with no visible change against `83b74e6be`. The captures keep it:

- Components, colours, type and copy are the demo's own in every capture; nothing is dropped or replaced. Base and HEAD
  captures opened together (gallery DataGrid, overfull frame 5, CommandPalette overlay) look the same.
- Hash columns of base and HEAD match in every sampled record, including all 21 grid records of Default Dark 1200x800
  with their full row orders, so ties sort the same way in both builds.
- NaN sorts first ascending and last descending, 0 and 120 sit at the ends, and the selection tint follows the source
  row, as written in UX-1.
- Highlights appear exactly where UX-3 to UX-5 say and nowhere else.

Not counted against fidelity, because they are the same in the base build and outside the Delta: after a sort the
focus outline stays on display row 2 while the selection tint moves with `Row 01` (the report says so), and the
CodeDisplay page's syntax-scheme tabs overlap their labels at 1200x800.

### Every State Is Shown: 17

- Worst-case content: 60 rows with duplicates, both limits, two NaN and the long mixed-script name; 420 distinct
  labels against a cache of 384. Missing (null) values are covered by the test only, as the report says.
- Control states the Delta names: selected row, header keyboard focus ring, editor focus ring, the three sort
  directions, caret-word, single-line selection, typed and undone.
- Pointer path (UX-1) and keyboard path (UX-2, UX-5) are both evidenced. The keyboard walk is real key messages from a
  focus the driver sets in code (`SetFocus`, `FocusCell(1, 1)`); the report lists a physical keyboard, the mouse wheel
  and system focus as not covered. That is a limit, stated, not a gap in the Delta.
- Viewports and themes: three sizes in four theme combinations, and 125%, 150% and 200% in two combinations, all with
  run folders; captures of each size and zoom were opened.
- Hover, disabled, loading, empty and error states are not in this Delta and were not expected.
- Scrolling in UX-3 and UX-4 is set through `VerticalScrollOffset`, not the wheel.

### Deviations Are Cited: 17

No row is marked deviation, and no difference found here contradicts a Delta item. Each difference the report lists
carries its repeat as the citation, and the files bear them out:

- Text-edge pixels: `zoom150-repeats.txt` shows the base build producing both hashes; the zoom125 last runs of both
  builds carry the same grab hashes; `gallery-summary.txt` shows 10 HEAD repeats and all base repeats identical.
- Title bar rows: disclosed, separated in every summary.
- All-pages run: the ten content differences are on three overlay pages that also differ between two runs of one
  build.

Two things to tighten:

- In `all-pages-repeat.txt` the base-against-HEAD list holds `dark_030_CommandPalette__files.png` (14,599 pixels,
  maximum delta 4), and neither same-build repeat lists that capture; only the page's `commands` capture is shown
  unstable. The attribution holds at page level, not for that capture. The base-repeat and HEAD-repeat captures of it
  were opened and look identical (a blurred, dimmed backdrop behind the palette), so this is a wording gap, not a
  visible change.
- The UX-3 note counts five highlights at scroll 240. The cited capture shows four; the fifth span in the record
  (line 28) lies below the viewport. Every occurrence in view is highlighted, so the item holds.

## Disputed items

None.

## Notes outside the criteria

- The report's Automated checks quote the last full Win32UI run on this commit as 16,163 passed, 13 failed, 11 of them
  known. Two failures are therefore not accounted for. OP-3 claims only the focused classes, which pass, so this does
  not change a score, but it should be explained before the merge gates.
- `layouts-created=+0` with 484 draws and 384 hits means the 100 texts that do not fit are drawn with `DrawText`
  (confirmed in `FindLayout`), not that they are skipped; all 420 labels are on screen in the grabs.

Verdict: ship f70e3b2ffd22f909
