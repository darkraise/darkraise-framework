## Verdict
verdict: ship 65ca7c54f1bad0e1
scores: coverage 17 / fidelity 17 / states 18 / deviations 15

No item is disputed. This is a second ruling on the same fingerprint, made afresh after the proof was corrected for UX-4, the one item I disputed before. The correction relabels four panels and rewrites three passages of the proof report; no capture was retaken and the driver is unchanged. I checked each new statement against the evidence rather than taking it from the report.

## What I opened

For this ruling:

- The corrected proof report: the UX-4 row, the narrow-card sentence in "Walkthrough and evidence index", and the new paragraph in "Grid and cards".
- The four recomposed sheets `artifacts/win32ui-review/boards/after/20261214-123417/sheets/{Default-Light,Default-Dark,Flat-Light,Flat-Dark}-960x640/cards.png`, and the recomposed board `artifacts/win32ui-review/boards/cards.png`.
- `compose.ps1` in the run folder (the caption rule at line 51).

Carried over from the first ruling, all opened then and unchanged since (no UI file and no capture changed):

- The criteria, the contract, the UI profile's 2026-12-13 matrix decision.
- The other three boards, the other 58 detail sheets, `contrast.csv`.
- The run folder's `run.log`, `combine.ps1`, `hover.ps1`, `gallery.csv`, `controls.csv`, `edit-pixels.csv`, the walk logs of the Default-Light launches at 1200x800 and 960x640 (matrix, hover, geometry) and of the Default-System launch with its saved `settings.json`, and the driver `walk/Program.cs`.
- `artifacts/win32ui-december/merge-2d93d6e46/`: `head-vs-c1cf91def.csv` and `.txt`, `recapture.log`, `verify-recompose.log`, `focused.log`, `scenes/scenes.txt`.
- Tests read in full: `ContrastFloorTests.cs`, `ThemePersistenceTests.cs`, `ThemeBootstrapTests.cs`, `DataGridSortByTests.cs`, `LabelRelayoutTests.cs`, `Scenes/CardsSceneTests.cs`, `Scenes/SceneRunnerTests.cs`; in part `win32ui-december.acceptance.cs` (a4 to a6, a9).
- The `acd8d8e26` qualification log, the live repaint probe under `artifacts/win32ui-renderer-e295e224d/presented/`, the supplemental inline and selected panels under `boards/{before,after}/task4-fields/`, and the `Width` setter in `src/Darkraise.Win32UI/Controls/Control.cs`.

## UX-4, decided again

The corrected text makes five checkable statements. Each one matches what I see:

| Statement in the report | What the evidence shows |
|---|---|
| The four 960x640 panels are captioned "Width 280, no resize". | All four sheets carry that caption on both the before and after panel. The 1200x800 and 1600x1000 panels keep "Resize to 960×640". |
| In a 960x640 launch the step resizes nothing. | `walk/Program.cs` line 165 calls `SizeClient(960,640)` on a window whose record already reads `client=960,640`. |
| Assigning `Width` requests no layout. | The setter in `Control.cs` records the explicit size and calls `UpdateBounds()` only. |
| The panels show 280×88 with the sibling at y=116 (Flat: 280×122, y=150) and an empty band. | The captions and the 960x640 walk log give those values; the band is visible in all four sheets. |
| Baseline and candidate are identical there. | The before and after captions carry the same bounds, and `controls.csv` and the comparison log count every card pair as matching. |

With that, the row no longer rests on evidence that shows a different state. What carries each part of UX-4:

- **Edits:** short to long moves the sibling from y=52 to 73; the mono and same-width edits keep y=49; `WidthAndMetricsMoveTheNextSibling` and `EditedCardReusesOtherLabelLayouts` compare against an uncached reference.
- **Resize:** the eight 1200x800 and 1600x1000 pairs end at 280×45 with the sibling at y=73 (Flat: 280×50, y=78), equal to the baseline, with no clipping.
- **Metric changes:** the 125%, 150% and 200% sheets, and `UnwrappedMetricsFollowScaleAndReapplyBoxConstraints` at window scales 1, 1.25, 1.5 and 2.
- **Constraint:** the 126 px panel in all twelve launches.

The stale geometry itself is not a breach of UX-4 as written. The item promises reflow on edits, resize and metric changes; the step in question is none of those, it is a bare property assignment by the proof's driver. The behaviour is the baseline's, and the contract's Decisions exclude unrelated baseline repairs. The report now says this in plain terms and passes it to the owner as a finding outside the plan. UX-4 holds.

## Scores

### Every Item Has Evidence: 17

All nine rows cite evidence I opened, and it shows the item. What keeps this out of the top band:

- The UX-4 row names `WrappedResizeGainsAndLosesVerticalScroll` as resize evidence. The test changes the label's text and checks the scrollbar appearing and going; it resizes nothing. My first report named it the same way in a clearing option, and that was wrong. The resize claim stands on the eight live pairs. `a9_wrapped_geometry_matches_a_fresh_tree_when_scrollbars_appear_and_disappear` does resize the viewer (240 to 132 to 240) against a fresh tree, and its class ran at the head, but the row does not name it.
- In those eight pairs the label carries an explicit width of 280, so the window resize changes no constraint on it. What the pairs show is that the layout pass a resize runs brings the label and its sibling to the correct geometry.
- `DataGridSortByTests.ReportColumnTimes` (cited by the OP-2 row) and the late-registration acceptance test are explicit and were skipped in `focused.log` at `2d93d6e46`. OP-2 stands on `WarmPriceBudget`, which printed `reads=100000 allocated=400176` four times.
- The supplemental inline and selected captures date from `5da6cfad1+fields` and the live repaint probe from `e295e224d`; neither was repeated at the head.

### Built Matches Promised: 17

Across the 420 pairs the build keeps components, tokens, hierarchy, spacing and copy. The only colour change is the standard hint, as UI-2 promises: the disabled hint is unchanged in every theme, the inline hint is unchanged in the supplemental pair, the focus ring and red error border stay distinct, and Flat keeps its larger type. `gallery.csv` records Card and DataGrid stills as pixel-identical and only TextBox stills as changed. The boards put state names, contract IDs, preset, effective mode, viewport and scale outside the captured controls, with before and after at one scale. The four relabelled panels now say what they show.

### Every State Is Shown: 18

Unchanged from the first ruling. Every state the contract lists is shown in Light and Dark, Default and Flat, at three window sizes: nine field states plus Light Sand and the 150-character value, ten grid states, six card states plus three zoom levels, and the three startup choices. Hover comes from a separate launch with a physical cursor (`hover=True`). The keyboard walk (Tab, Shift+Tab, Ctrl+A, Delete, Down, F2, Ctrl+Up, Enter) is recorded step by step, and the report states that keys are directed window messages and that two grid steps are set programmatically.

### Deviations Are Cited: 15

The two differences I found are now both stated, with a reason I could verify:

- **Stale geometry after a bare `Width` assignment.** It is no longer inside the pass claim. The report describes it, shows it predates the work and places it outside the plan. That placement has an owner's decision behind it, the contract's Decisions line excluding unrelated baseline repairs, but the report does not quote that line.
- **Scale by application zoom.** The profile asks for 100% to 200% scaling of field and label geometry and calls the matrix a verification target. Zoom on a 96 DPI monitor plus test scales meets that wording, and the report says monitor transitions are untested. It does not cite the profile decision by date.

The score sits at the floor of the passing band because both citations are implicit. Quoting the spec's exclusion and the profile's 2026-12-13 decision would lift it; neither omission hides a difference.

## Disputed items

None.

## Notes that are not disputes

- Every card panel sets `title.Wrap = true`, so the captures do not exercise the unwrapped measurement reuse the work adds. That path is proven by tests and by the screen-readback probe at `e295e224d`; the report says the same-width capture shows geometry only.
- "Large values" from OP-1 has no panel of its own. I accepted the long-value card, the 150-character field, the 100,000-row sorts and the infinities in `NumberOrderMatchesObjectPathIncludingMissingValues`.
- The 19 panels that differ between the two head captures stay inside the caret strip, the animated sort arrow and the dark editor border (one level of 255).
- The stale-geometry finding is real framework behaviour worth the owner's attention on its own: a label whose explicit width changes keeps its old height until something else runs a layout pass.

Verdict: ship 65ca7c54f1bad0e1
