## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 12 / fidelity 13 / states 13 / deviations 9

# UI proof judgement: SVG preview (2026-12-10)

Inputs read: the criteria (`ui-ux-proof.md`), the report and its contract
(`docs/dforge/ui-ux/proofs/2026-12-10-svg-preview.md`), the profile
(`docs/dforge/ui-ux/profile.md`), all 16 `svg-*` boards under
`.dforge/ui-ux/app-shell/<size>-<theme>/` (I opened the four at 1280x800 dark, plus 1280x800 light incomplete and
zoomed, 800x600 dark incomplete, zoomed and basic, and 800x600 light incomplete, failed and basic), and the cited
tests: `SvgInspectionTests.cs` (app), `SvgPreviewProviderTests.cs`, the detail tests of `ImageInspectorTests.cs`, and
the two names cited from `ImageExportTests.cs` (I checked that they exist). I also looked at `ShellView.Vector.cs` and
`ImageInspector.Channel`/paint to check the claims the report says it "read from the code". Code is not evidence under
the criteria, so those claims stay unproven.

## Per item

- **UI-1**: proven. `1280x800-dark/svg-incomplete.png` and `1280x800-light/svg-incomplete.png` show Dimensions
  240 × 160, Format SVG, then Unsupported "filter, feGaussianBlur, feMerge, feMergeNode, mask, text, tspan,
  foreignObject — may be incomplete" before Size and Modified, with no Bit depth, Alpha or Frames rows. `inkscape:grid`
  is not named. `svg-basic.png` has no Unsupported row. Both facts tests assert the row order.
- **UI-2**: disputed. The contract promises the thumbnail "rendered to the thumbnail size". `svg-zoomed.png` (every
  size and theme) shows the 16 × 16 icon as a 16-pixel mark in a tile about 128 pixels wide. The report calls this
  "never enlarged, as a raster image", which is a different behaviour, and it cites no user answer or profile decision
  for it. `APreview_AsksForTheWholeDocument_FittedToTheSize` tests only downscaling (400×200 to 64). Transparency over
  the tile is visible and correct.
- **UI-3**: disputed. At 800x600 (`800x600-dark/svg-incomplete.png` and `800x600-light/svg-incomplete.png`) the value
  breaks inside words ("foreignO / bject", "incomple / te", "2026-12- / 10 17:44"). That is not a clean wrap. The report
  admits it and points to "open item 168", which is a backlog entry, not a user answer or profile decision, and it
  still marks the item pass. The capture is scrolled to the end, so neither 800x600 picture shows the Unsupported
  label or the start of the list. The 800x600 wrap of the whole value is therefore not visible. Tokens and both themes
  look right at 1280x800.
- **UX-1**: mostly proven. The 6400% boards at both sizes and themes show smooth diagonal edges on the check mark with
  no 4-pixel blocks, and the detail tests cover the plan and the draw. The zoom came from the capture's `zoom` step,
  not from buttons, keys or the wheel. All of them go through `ViewChanged`, but no test or capture shows that.
- **UX-2**: partly unproven. `ADetailThatNoLongerCoversTheView_LeavesTheImageDrawn` covers a pan past the detail. No
  test or capture shows a channel (R/G/B/A) applied to the detail, which the report supports only by reading the code.
  Fit and 1:1 on an SVG are not shown.
- **UX-3**: Copy and Export are proven by `AnSvgFile_IsDrawnAtItsIntrinsicSize_AndWrittenWithStraightAlpha` and
  `AnSvgSlice_IsCutFromTheDrawnDocument`. No evidence shows the Slice command being offered in the UI; the report
  reads it from the code.
- **UX-4**: disputed as unproven. The cited tests prove only that the inspector drops a detail on `SetImage`,
  `ClearDetail` and `ClearImage`. The contract's core promise is that a pending render is cancelled by another
  selection and that a late result never shows on another image. That logic lives in the app's `ShellView.Vector.cs`
  (linked token plus a `ReferenceEquals(_inspected, image)` check) and has no test. This is a race that no test would
  catch if it regressed.
- **UX-5**: disputed. The contract says a malformed SVG "shows the reason in the pane and the grid". In
  `svg-failed.png` (1280x800 dark, 800x600 light) the pane shows the XML reason, but the grid shows only the
  broken-image glyph with no reason. The grid's hover tooltip carries the failure text in `ThumbnailGrid.SyncTooltip`,
  but no capture or cited test shows it for an SVG. The missing-rasteriser message is proven by
  `WithoutARasterizer_TheReasonIsThatNoneIsInstalled` and `WithoutARasterizer_APreviewFails_SayingSo`. The
  root-not-`svg` case is covered by `AMalformedDocument_FailsWithItsReason` (`<html/>`), but only as an exception type,
  not the reason text.
- **UX-6**: disputed in part. The plain, text-and-filter, 3200%/6400% zoomed and malformed states are on the boards.
  The worst case "an Unsupported list of several names at 800x600" is shown only as its last three lines: the label
  and the first names are scrolled out of view, so no picture shows the full list wrapped at 800x600.
- **OP-1**: the board states exist (`scripts/boards.ps1` rows `svg-basic`, `svg-incomplete`, `svg-zoomed` and
  `svg-failed`; `make-samples.ps1` writes the `vector` samples).
- **OP-2**: the 16 pictures exist at both sizes and themes, and the named test files exist and match.
- **OP-3**: nothing out of scope is visible.

## Criteria

- **Every Item Has Evidence (12)**: UI-1, UX-1, UX-3 (copy and export) and the OP rows are evidenced. UX-4's
  cancellation and late-drop promise, UX-2's channel-on-detail and UX-3's Slice offer rest only on code reading. The
  grid half of UX-5 and the head of the 800x600 worst-case list have no evidence.
- **Built Matches Promised (13)**: the facts, format and Unsupported copy match exactly, and tokens and themes are
  consistent. The thumbnail is not rendered at thumbnail size (UI-2), the value breaks mid-word at 800x600 (UI-3), and
  the grid shows a glyph instead of the reason (UX-5).
- **Every State Is Shown (13)**: four data states at both viewports and themes. There is no missing-rasteriser capture
  (test only), no capture of the grid tooltip's reason, and the 800x600 worst case is partial. There is no keyboard-only
  walk, although the profile makes the keyboard walk the accessibility proof, and no evidence of zoom by key or wheel.
- **Deviations Are Cited (9)**: no row is marked deviation, yet three differences are marked pass with no user answer,
  profile decision or accessibility need cited: the thumbnail not being enlarged (UI-2), the mid-word breaks (UI-3,
  which cites only a backlog item), and the grid glyph without a reason (UX-5).

## Disputed items

- UI-2: the 16 × 16 SVG's grid thumbnail is drawn at 16 pixels, not at the thumbnail size the contract promises; the
  "never enlarged" rule is not cited to any decision.
- UI-3: at 800x600 the Unsupported value and the date break inside words ("foreignO bject", "incomple te",
  "2026-12- 10"); this is marked pass and cited only to open item 168.
- UX-4: no test or capture shows that another selection cancels a pending render or that a late render is dropped;
  only the inspector's own detail clearing is tested.
- UX-5: the grid shows only the broken-image glyph for the malformed SVG; the reason appears in the pane, not in the
  grid.
- UX-6: the worst-case Unsupported list at 800x600 is shown only from "foreignO bject" onward; the label and the first
  names are scrolled out of both 800x600 captures.
- UX-2: no test or capture shows a channel applied to the detail; the claim rests on reading the code.

Verdict: fix b6e4e8c976f35d13
