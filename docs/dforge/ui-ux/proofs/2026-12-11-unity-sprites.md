# UI proof: Unity sprites (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-11-unity-sprites.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-11-unity-sprites.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The delta below was written before the build (M7 row 2, R58), at feature depth: an overlay on the inspected texture,
a drill-in listing in the grid, new facts rows, two keys and an export. Core reads a Sprite texture's `.meta`
(`UnitySprites`); Win32UI draws pivots and nine-slice borders (`ImageInspector.Guides`, `RegionGuide`), scales a
region for a thumbnail (`AssetPreview.Scale`) and refreshes a grid's text (`ThumbnailGrid.RefreshText`). The judge
round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-11 — A Multiple sheet opens in the grid like a folder: its sprites are listed with cropped thumbnails, a
  header names the sheet and goes back. (Owner: "drill-in grid".)
- 2026-12-11 — A Single-mode sprite shows its pivot and border over the texture and does not open. (Owner: "Single
  mode = overlay only".)
- 2026-12-11 — The sprites export as PNG files named after the sprites. (Owner: "export as Unity sprite names".)
- 2026-12-11 — State boards are captured. (Owner: "state boards yes".)

## UI/UX contract

**UI/UX depth:** feature — an inspector overlay, a drill-in listing, facts rows, keys and an export

- **UI-1** — An inspected Sprite texture shows its sprites over the image: each Multiple sprite's rectangle, numbered
  in file order, with its pivot as a ring and its nine-slice border as lines inside it; a Single sprite shows its pivot
  and border over the whole texture; in both themes.
- **UI-2** — An opened sheet lists its sprites in the grid with cropped thumbnails and their names, under a header
  "Sprites of <sheet>" with a back arrow; the selected sprite is inspected alone with its own pivot and border.
- **UI-3** — A Sprite texture's facts gain "Sprites" after "Frames": the count and mode, the sprites left outside the
  texture, or why the `.meta` cannot be read; a sprite's facts are its kind, sheet, rectangle (top-down pixels), pivot
  and any border.
- **UX-1** — Enter or a double click on a Multiple sheet opens its sprites; Backspace, Alt+Left or the header's arrow
  goes back with the sheet selected and in view; changing the filter goes back too.
- **UX-2** — The inspector's "Show sprites" toggle, shown only when there are sprites to draw, hides and shows the
  overlay.
- **UX-3** — Exporting selected sprites writes one PNG per sprite named after it (characters a file name cannot hold
  become `_`, repeats in any letter case are numbered), asking before replacing a file and writing nothing when the
  owner says no.
- **UX-4** — A texture without a `.meta`, with another importer, or not of the Sprite type has no "Sprites" row, no
  toggle and does not open; an unreadable `.meta` says why in the "Sprites" row and does not open.
- **OP-1** — The `.meta` files are read and the sprite counts filled off the UI thread; opening the inspected sheet
  reuses its decoded image instead of decoding it again; sprite thumbnails are cut from the decoded sheet on a pool
  thread.

### Worst-case data

A sheet of 240 sprites (poket-habitats), presets and custom pivots, borders on some sides only, a sprite reaching or
lying outside the texture, quoted and escaped names, nested outline lists, an older entry without a serialized version,
Windows line endings, an unreadable rectangle, and the 800x600 facts column.

## Results

Walked 2026-12-11 on app commits `6042d09`, `fc036d9` and `a6c7e73` (framework `13de70d42`, `3ddce8d11`,
`0c3b11942`). Board states under `.dforge/ui-ux/app-shell/<size>-<theme>/` at both sizes and themes (24 hidden
captures, the samples' `unity/Assets/Sprites`): `unity-sprites-overlay` (the four-sprite sheet inspected),
`unity-sprites-drill` (its sprites opened, `button` selected), `unity-sprite-single` (the nine-slice panel),
`unity-sprites-unreadable` (a sheet whose rectangle is `wide`), `unity-sprites-back` (opened from among five assets,
then back) and `unity-sprites-hidden` (the toggle off). Opened: 1280x800 dark overlay, drill, unreadable and back,
1280x800 light single, 800x600 dark drill, 800x600 light unreadable and hidden. Tests: `scripts/test.ps1 --filter
PreviewInfoTests --filter SpriteSheetsTests --filter SpriteCommandsTests` (35 passed), the framework's
`UnitySpritesTests`, `ImageInspectorTests`, `AssetPreviewTests` and `ThumbnailGridThumbnailTests` (green in session
41). A local read of every Sprite texture of little-combos (54) and poket-habitats (240) and of 1,006 package sheets
(73 Multiple, 1,276 sprites) gave no error. No live walk (owner rule: no visible app run without asking).

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-overlay.png, .dforge/ui-ux/app-shell/1280x800-light/unity-sprite-single.png, Guides_DrawTheirBorderLinesInsideTheirBounds_FollowingTheZoom_AndSkipZeroSides, Guides_MarkTheirPivotWithARingOverADarkHalo, Guides_PlaceThePivotInTheSheetsPixels_AndCarryTheBorder | the number of a bordered sprite sits under its border lines (sprite 3 of the sample) and is hard to read at 100 % |
| UI-2 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-drill.png, .dforge/ui-ux/app-shell/800x600-dark/unity-sprites-drill.png, OpenSprites_ListsTheSheetsSprites_WithTheFirstSelected, A_larger_region_is_averaged_down_to_fit_the_limit_on_its_longer_side | the status bar keeps the folder's count ("1 of 44 assets") while the sprites are listed |
| UI-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-drill.png, .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-unreadable.png, AUnitySpriteTexture_CountsItsSpritesAfterItsFrames_OrSaysWhyTheyCannotBeRead, OneSprite_IsTitledByItsName_KindSprite_ThenWhereItSitsInTheSheet_AndBelongsToTheSheet, Summary_CountsTheSpritesAndTheirMode_WhatWasLeftOut_AndAnUnreadableMeta | at 800x600 the "Sprites" row is below the fold and the facts scroll to it |
| UX-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-back.png, EachShortcut_GivesItsCommand_WhereverTheFocusIs, ChangingTheFilter_GoesBackFromTheSprites, SelectSprites_TakesTheShownListingsSelection_AndDropsAStaleOne | the captures open and close through the view model, not through the keys; the grid has no focus call, so the focus is not moved on opening (open item) |
| UX-2 | pass | .dforge/ui-ux/app-shell/800x600-light/unity-sprites-hidden.png, .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-unreadable.png, SettingGuides_Repaints_AndRejectsNull | the unreadable sheet shows no toggle |
| UX-3 | pass | ExportSprites_WritesEachChosenSpriteUnderItsName_AndSaysSo, ExportSprites_OverAnExistingFile_ThatIsNotReplaced_WritesNothing, FileNames_ReplaceWhatAFileNameCannotHold_AndNumberRepeatsInAnyCase | no capture of the folder dialog (a system dialog) |
| UX-4 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-sprites-unreadable.png, A_texture_without_a_meta_or_with_another_importer_has_no_sheet, A_texture_that_is_not_a_sprite_has_no_sheet, A_sprite_without_a_readable_rectangle_makes_the_sheet_unreadable, AnImageThatIsNotASprite_HasNoSpritesRow, OpenSprites_OfASingleSprite_ListsNothing_AndSaysSo | |
| OP-1 | pass | SpriteCounts_CountWhatAMultipleSheetOpensTo_AndReadAMetaAgainOnlyOnceItChanged, Read_ReadsTheMetaOfATextureOfAUnityProjectOnly, ShellView.Sprites.cs (`CountSprites` and `LoadSpriteThumbnailAsync` on `Task.Run`, `OpenSpritesAsync` passing the previewed image) | by reading the code; no timing taken (R61 measures the budgets) |

UI proof: pending — the judge round is deferred to M8 (profile decision 2026-12-09).
