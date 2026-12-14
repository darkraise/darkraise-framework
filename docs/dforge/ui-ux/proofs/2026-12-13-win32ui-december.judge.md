## Verdict
verdict: ship f70e3b2ffd22f909
scores: coverage 17 / fidelity 18 / states 17 / deviations 16

Judged against the contract in `docs/dforge/specs/2026-12-13-win32ui-december-design.md` as the report stands at fingerprint f70e3b2ffd22f909 (capture at `c1cf91def`, 2026-12-14). The earlier verdict was not used.

## What I opened

- **Boards (all four, readable at full size):** `artifacts/win32ui-review/boards/startup.png`, `fields.png`, `grid.png`, `cards.png`.
- **Detail sheets (13 of 62 opened)** under `artifacts/win32ui-review/boards/after/20261214-095113/sheets/`: `Default-Dark-1200x800/{fields,grid,cards}.png`, `Default-Light-1600x1000/fields.png`, `Flat-Dark-960x640/fields.png`, `Flat-Light-960x640/{fields-zoom,grid}.png`, `Flat-Dark-1600x1000/grid.png`, `Default-Dark-960x640/cards-zoom.png`, `Flat-Light-1600x1000/cards.png`, `Default-System-960x640/startup.png`, `Flat-Light-1200x800/startup.png`. The other 49 sheets were not opened; they were checked only through the file listing (62 files, every preset, mode and viewport present) and `comparison.csv`.
- **Raw panels and state records:** `startup-settings-Default-Light-1200x800.txt` before (`captured=Dark`) and after (`captured=Light`), `startup-settings-Flat-System-1600x1000.png`, `fields-hover-Flat-Dark-960x640.png`, `grid-editing-Default-Dark-1600x1000.png`, `cards-mono` and `cards-same` (before and after), and the supplemental `task4-fields` inline and selected panels.
- **Walkthrough records:** `matrix/`, `hover/` and `geometry/results.txt` (18 + 12 + 4 = 34 launches, all `exit=0`), one `walk.log` of each kind, `comparison.csv` (420 rows, no `DetailsMatch` False), `controls.csv`, `gallery.csv`, `edit-pixels.csv` (first half), `contrast.csv` (48 rows), `recapture/head-vs-acd8d8e26.txt` and `.csv`, `recapture/d5a91ef38-vs-acd8d8e26.txt`, `recapture/recapture.log`, `compare-captures.ps1`.
- **Tests read:** `ThemePersistenceTests.ExplicitInitializationReplacesPriorChoice`, `ThemeBootstrapTests.BothBootstrapsStaySilentAndSavedSystemWins`, `ContrastFloorTests.StandardHintPaintAndFocusRules`, `DataGridSortByTests` (`WarmPriceBudget`, `NumericKeysAreNeitherPooledNorLeftOnTheManagedHeap`, `ReportColumnTimes`, `NumberOrderMatchesObjectPathIncludingMissingValues`, `GetterFailurePreservesOrderAndCancelsEdit`), `LabelRelayoutTests` (the three named), `CardsSceneTests` (`EditedCardReusesOtherLabelLayouts`, `FailedMetricsDoNotReportASuccessfulLayout`), `SceneRunnerTests.AdvanceAndRedrawInOneStepFailWithoutFigures`.
- **Logs:** `requalify-20261214/focused-2548fdaf4.log` (1,132 passed, 0 failed, 5 skipped; `reads=100000 allocated=400176` in four trials; `cold identities=900`, `warm identities=0`, `edit target=1 unrelated=0`), `candidate-2548fdaf4/run-1/1.json` and `baseline-c87cfdf6a/run-1/1.json` with both `exit.txt` files (three `exit=0` each), `heavy-2a65e86f6/win32ui.failed.txt` (11 names: ten imaging, one clipboard).

## Per item

| ID | Finding | What shows it |
|---|---|---|
| UI-1 | proven | Startup and field boards: typography, surfaces and preset look are the same before and after in Default and Flat. `gallery.csv`: all 16 DataGrid and Card stills identical, all 8 TextBox stills changed. `controls.csv`: 59 of 60 non-hint field crops identical. The persistence test keeps the Flat preset and the Dark default. |
| UI-2 | proven | Field board labels foreground, fill and ratio per visible hint (Light Neutral 2.713 to 5.676, Light Sand 2.269 to 6.637). `contrast.csv` has 48 rows, lowest after-ratio 5.676. The test asserts the painted colour is `ForegroundMuted` at 4.5:1 or more in 12 palettes x 2 modes x 2 presets, and that disabled, flat and inline hints stay `ForegroundSubtle`. Disabled panels are pixel-identical; the inline panel shows the lighter hint. |
| UX-1 | proven | Startup board: explicit Light was captured as Dark before and is captured as Light after, in both presets; Dark stays Dark; saved System stays System. State records confirm it. The two tests cover round trip, saved System over opposing configuration and zero `TokensChanged` events. |
| UX-2 | proven | Field board and sheets: Tab hides the hint, the keep-on-focus option retains it, typing hides it, Ctrl+A and Delete leave it hidden while focused, Tab out restores it. `walk.log` records `focus`, `hint` and `chars` for each step. The test asserts the same sequence. |
| UX-3 | proven | Grid board: initial, row click, Down, ascending, descending, reset, F2 edit, sort during edit, Ctrl+Up, Enter on header, each with arrow, source index, focus and edit flag. 120 grid records match the baseline. The two tests cover comparator equality, selection, notifications and the failing getter. |
| UX-4 | proven | Cards board: short, long, monospaced, same-width edit, 126 px constraint and resize to 960x640, with label and sibling bounds; no clipping in any panel or zoom sheet opened. `comparison.csv`: 96 of 96 card pairs identical. Three geometry tests read. Repaint on an on-screen edit is shown by the cards-50 scene reports (each step must deliver one painted frame; three passes, `failed: false`). |
| OP-1 | proven | Four boards, 62 sheets across 3 viewports x Default and Flat x Light and Dark, saved System, 125/150/200% zoom sheets. Pointer (physical hover with `hover=True`, row and header clicks) and keyboard (Tab, Ctrl+A, Delete, Down, F2, Ctrl+Up, Enter) are both walked. Long unbroken text (150 W), Hebrew, accent, emoji, empty field and long card value are on the boards. |
| OP-2 | proven | `WarmPriceBudget` asserts 100,000 reads and under 2,097,152 bytes per call; the log shows 100,000 reads and 400,176 bytes in all four trials. The pooling test is read. The grid board's caption carries the same figures. |
| OP-3 | proven | Scene runner fault tests read. Six matched NativeAOT reports under one runner: figures in the two JSON files opened equal the report's table. The label probe test and its log show 900 cold, 0 warm, 1 edited and 0 unrelated layouts. |
| State boards table | kept | Each board has the required panels, with state name, contract IDs, preset and mode, viewport, zoom and DPI outside the capture, before and after at 1:1. The fields board includes Light Neutral and Light Sand and points to the 48-row table. |

## Scores

- **Every Item Has Evidence: 17.** All nine items have a row whose evidence I opened and which shows that item. Deductions:
  - The live repaint probe cited under "Grid and cards" exists only as prose in `docs/win32ui/reviews/2026-12-13-renderer-performance.md`; no raw record of it was found, so it was not counted.
  - `ReportColumnTimes` is an explicit test and is skipped in the cited log; no log of its run was opened.
  - The baseline figures on the boards (900 warm layouts; 3,850,148 reads) were not traced to a log I opened.
  - I opened 13 of 62 sheets.
- **Built Matches Promised: 18.** Real demo controls, existing tokens, unchanged copy and hierarchy. The hint colour is the only visible colour change; the Mode selector change on Light is the UX-1 fix. Entered value, label, focus ring and error border remain distinct from the hint in every sheet opened. Minor: the fields, grid and cards captions give the requested preset and mode, and the effective mode only in the text record.
- **Every State Is Shown: 17.** Field data and control states (empty, hover, focus, retained, filled, cleared, blur, read-only, disabled, invalid, long, Sand), grid states and card states are shown at 960x640, 1200x800 and 1600x1000 in all four explicit theme combinations, and the keyboard walk is evidenced. Deductions: scales above 100% are app zoom on a 96 DPI monitor plus test scales, not monitor DPI; selected and inline fields are shown only at 1200x800; keys were sent as directed window messages.
- **Deviations Are Cited: 16.** No row is marked deviation. Every difference I found is already disclosed in the report with a measured explanation, and none departs from the contract:
  - Title bar rows differ with window activation (34 panels).
  - A two-pixel caret strip differs in three cleared fields.
  - The 10 by 10 sort arrow differs in 15 grid panels because it is animating when captured.
  - The dark cell editor border differs by one level in one channel. `edit-pixels.csv` shows the two values swap direction between launches of the same baseline, so it does not follow the build.
  - The same-width card capture wraps its title, so it shows geometry only, as the report says.
  - The scale limit is stated as a limit of this host (one 96 DPI monitor). It carries no user quote, and needs none because the row is not marked unverifiable and the zoom sheets show the geometry.

## Disputed items

None.

## Residual notes (not disputes)

- The report could cite a raw record for the live repaint probe, or drop the claim; UX-4 stands without it.
- The Win32UI suite still exits 1 with 11 failures, none in the December controls (ten imaging cases that match the baseline, and one clipboard contention case). This is outside the UI/UX contract.

Verdict: ship f70e3b2ffd22f909
