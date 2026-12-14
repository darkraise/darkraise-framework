## Verdict
verdict: ship 16363c95fe233dbf
scores: coverage 17 / fidelity 18 / states 17 / deviations 16

## What I opened

- I read the criteria (`ui-ux-proof.md`), the contract (spec section "UI/UX contract": UI-1, UI-2, UX-1 to UX-4, OP-1 to OP-3, the board table and acceptance A1 to A11), the proof report at fingerprint 16363c95fe233dbf, and the round-1 judge report.
- I opened the four top-level boards: `startup.png`, `fields.png`, `grid.png` and `cards.png`. Each is headed AFTER `3b49e5629`, with panels from `after/20261215-001439/panels/`.
- I opened these detail sheets under `after/20261215-001439/sheets/`: `Default-Dark-960x640/cards.png`, `Flat-Light-960x640/cards.png` and `Flat-Dark-960x640/grid.png`.
- I read the panel record `cards-narrow-Flat-Dark-960x640.txt`. It gives label 280x50 and sibling y=78, build 3b49e5629.
- I read the run's composer, `.dforge/ui-ux/win32ui-december/after-20261215-001439/compose.ps1`. Its grid caption is "100,000 reads / 400,176 B managed". It captions the narrow cards "Width 280, no resize" when the launch is 960x640.
- I read these logs and CSVs under `artifacts/size-layout/task9/december/`:
  - `verify-a22.log`: 420 pairs across 62 sheets, the cards rows True 92 and False 4, and every mode row present.
  - `recompose.log`: the original verify step, which stops at `cards-narrow-Default-Dark-960x640`, as the report says.
  - `pixels.log`: the editor-border deltas are confined to small sets of pixels.
  - `head-vs-2d93d6e46.csv`: exactly the four `cards-narrow-*-960x640` rows have `StateMatch=False`.
- I located the named tests and read the key ones:
  - `DataGridSortByTests.WarmPriceBudget`: reads equal the row count, and each sort allocates fewer than 2,097,152 B.
  - `NumericKeysAreNeitherPooledNorLeftOnTheManagedHeap`: fewer than 6 B per row, and the keys are not pooled.
  - `SizeLayoutSetterTests.A_narrower_wrapped_label_moves_its_sibling_at_the_flush`: a width change with no text change and no resize moves the sibling at the flush.
  - These named tests exist where the report places them: `ContrastFloorTests.StandardHintPaintAndFocusRules`, `ThemePersistenceTests.ExplicitInitializationReplacesPriorChoice`, `ThemeBootstrapTests.BothBootstrapsStaySilentAndSavedSystemWins`, `LabelRelayoutTests.WidthAndMetricsMoveTheNextSibling`, `DataGridSortByTests.GetterFailurePreservesOrderAndCancelsEdit` and `CardsSceneTests.EditedCardReusesOtherLabelLayouts`.

## Per item

- **UI-1 / UX-1: shown.**
  - `startup.png` covers explicit Light, explicit Dark and saved System for both Default and Flat, with the effective and captured mode of each.
  - Only the Light selection changes: the baseline captured Dark, and the build captures Light.
  - Dark and System are unchanged, and the typography and surfaces of both presets are unchanged.
- **UI-2 / UX-2: shown.**
  - `fields.png` covers these states: rest, hover, Tab focus with the hint hidden, retained hint, typed text (an accent, Hebrew and an emoji), Ctrl+A and Delete, Tab out, read-only, disabled (treatment unchanged), invalid (red border), Sand, and a 150-character W value.
  - Each visible hint is labelled with its foreground, fill and ratio. Neutral went from #8B93A0, 2.713:1, to #565F6A, 5.676:1. Sand went from 2.269:1 to 6.637:1.
- **UX-3: shown.**
  - `grid.png` (Default Light, 1200x800) and the Flat Dark 960x640 sheet show unsorted, row click (source 0), Down (source 1), ascending, descending, reset with source 1 kept, F2 edit, sort during edit (edit False), Ctrl+Up to header focus, and Enter giving descending.
  - The arrows, the selection and the source identities agree with the captions.
- **UX-4: shown.**
  - At 1200x800 the last row is captioned "Resize to 960×640", which is correct for that launch. It shows 280x45 with the sibling at y=73.
  - The 960x640 sheets now caption that row "Width 280, no resize". Before: Default 280x88 with the sibling at y=116 and an empty band; Flat 280x122 at y=150. After: Default 280x45 at y=73; Flat 280x50 at y=78, with no empty band. This matches the panel records and the CSV.
- **OP-1: shown.** The boards, the 62 sheets, the 420 panels with their records, the comparison CSV and the verify and pixel logs exist and agree with the report's counts.
- **OP-2: shown.**
  - Every grid header I opened, the top-level board and the 960x640 Flat Dark sheet, now reads "3b49e5629 100,000 reads / 400,176 B managed".
  - The baseline reads "3,850,148 reads / 92,803,688 B".
  - The budget tests enforce the read and allocation limits independently of scene frame time.
- **OP-3: shown.** `cards.png` gives 900 cold, 0 warm, and 1 layout for the edit plus 0 for unrelated labels. `CardsSceneTests` exists, and the report includes the matched-runner tables.

Round-1 disputes resolved:
- OP-2: the grid caption is corrected to 400,176 B.
- UX-4: the 960x640 caption is "Width 280, no resize".
- Stale paths: line 37, the evidence index (line 43) and line 81 now name `20261215-001439` / `3b49e5629`. The Recapture section states that the boards were recomposed with the `2d93d6e46` composer.

## Disputed items

None.

## Other differences found (minor, not disputed)

- The UX-4 Results note says "All 96 card pairs matched". At `3b49e5629`, `verify-a22.log` shows 92 matched and 4 differing. The same note immediately explains the four by-design differences, and the report states that figures are the `2d93d6e46` capture's unless a commit is named, so the note is not misleading. Writing "92 of 96, the four 960x640 narrow pairs differing by design" would be cleaner.
- The Grid and cards section still describes the stale 280x88 behaviour in the present tense ("Those four panels therefore show…"). Only the following paragraph says the size-layout plan fixed it. That paragraph is explicit, so a reader gets the right result.
- The four 960x640 narrow pairs now differ from the baseline. The report cites this to the size-layout spec (docs/dforge/specs/2026-12-14-control-size-layout-design.md, UX-1) and covers it with `SizeLayoutSetterTests`.
- The out-of-scope limits are declared: system-wide keyboard navigation, UI Automation, contrast themes, and physical DPI transitions above 96 DPI.

## Scoring notes

- **Coverage 17:** every contract item has a Results row with evidence I opened that shows the item. The board captions now agree with the report and the build.
- **Fidelity 18:** components, tokens, hierarchy and copy match the promises. The only colour change is the hint, which is intended. The 960x640 geometry matches the resized pairs.
- **States 17:**
  - The full state matrix is shown in both presets, both modes and three viewports.
  - The keyboard walk is evidenced: Tab, Ctrl+A, Delete, F2, Ctrl+Up and Enter.
  - System-wide navigation and UI Automation are declared out of scope.
- **Deviations 16:** each difference is cited: the hint colour, the Light capture fix and the four narrow 960x640 pairs. The only remaining issues are two wording inconsistencies in the notes.

Verdict: ship 16363c95fe233dbf
