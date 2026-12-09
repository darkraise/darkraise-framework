# UI proof: Image export and sprite slicing (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-09-image-export.md
**Fingerprint:** 45b147a9d2672260
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M2 epic 6, R27 to R29). Reusable parts live in the framework: export
and slicing in `Darkraise.Assets` (`src/Darkraise/Assets`), the cut overlay on `ImageInspector` and the image
clipboard in `Darkraise.Win32UI`; the app (`D:/Repositories/Personal/darkraise-asset-viewer`) composes them. The judge
round is deferred to M8 (profile decision 2026-12-09), so the epic ends on `UI proof: pending`.

## Decisions

Ruled without the owner (programme rule: no stop for a design the owner has not asked to see); each is open for the
owner at the end-of-development audit.

- 2026-12-09 — Export decodes the file again at its own depth instead of writing the inspector's 8-bit premultiplied
  pixels: the PNG keeps straight alpha and a 16-bit source stays 16-bit. Copy (R29) uses the shown pixels, made
  straight again, since the clipboard's formats are 8-bit.
- 2026-12-09 — For an animated image, export from the inspector writes the frame shown; a batch writes each image's
  first frame. No APNG is written.
- 2026-12-09 — A batch keeps the folder structure relative to the project root under the chosen folder; an image that
  cannot be decoded is skipped and counted, not a reason to stop.
- 2026-12-09 — Slicing runs in a dialog over the window (`ModalDialog`), not in the preview pane: the cuts need room,
  and the pane at 800x600 is 260 pixels wide. The dialog's own inspector shows the cuts as an overlay
  (`ImageInspector.Regions`), which R58 will reuse for Unity slices.
- 2026-12-09 — Gap slicing takes the bounding boxes of 8-connected opaque regions (alpha above 0), merges boxes that
  overlap, drops boxes under a minimum size, and orders them by rows (top edge bands), then left to right.
- 2026-12-09 — Slices are named `<name>_<n>.png`, numbered from 0 in reading order and padded to the digits of the
  last number; the name defaults to the sheet's file name.
- 2026-12-09 — Writing never replaces a file silently: when any target exists, a confirmation names how many and
  offers Replace or Cancel.

## UI/UX contract

**UI/UX depth:** feature — new flows (export one, export a batch, copy, slice) and a new dialog, across two
repositories

### UI

- **UI-1** — Inspector bar (app): after the frame buttons, three ghost icon buttons: Copy image, Export as PNG, Slice
  sprite sheet; shown with the bar (an image is selected), wrapping with it.
- **UI-2** — Grid context menu (app): for one image, "Copy image", "Export as PNG…" and "Slice sprite sheet…" after a
  separator below Copy path; for several assets of which some are images, "Export N images as PNG…"; nothing new for
  assets that are not images.
- **UI-3** — Slice dialog: title "Slice sprite sheet"; the sheet in an inspector on the left with every cut outlined
  and numbered; on the right, in this order: the mode (Cell size, Cell count, Transparent gaps), the mode's fields,
  "Skip empty cells" (grid modes), the name, a summary line, then Cancel and "Slice to folder…" at the bottom.
- **UI-4** — Mode fields: Cell size — width and height; Cell count — columns and rows; both grid modes — margin (x,
  y) and spacing (x, y); Transparent gaps — minimum size. Number inputs, whole pixels, 0 or more (cell size and counts
  1 or more).
- **UI-5** — Cut overlay (`ImageInspector.Regions`): each region outlined one device pixel wide in a fixed colour
  with a dark halo so it reads on any image; its number in a small label at its top-left when the region is at least
  24 device pixels wide; regions follow zoom and pan; the overlay is theme-exempt like the pixel grid.
- **UI-6** — Summary line: "24 slices of 32 × 32" (grid), "17 slices" (gaps), or why there are none ("The cells do not
  fit in 64 × 64", "No opaque pixels"); "Slice to folder…" is disabled while there are none.
- **UI-7** — Status bar feedback through the shell's activity text: "Copied 128 × 64 image", "Exported hero.png",
  "Exporting 12 of 120…", "Exported 117 images to D:\out; 3 could not be decoded", "Wrote 24 slices to D:\out", and
  "Could not …: <reason>" on a failure.
- **UI-8** — Tokens only for every new surface and text; dark and light.

### UX

- **UX-1** — Export one (R27): Export as PNG (button, menu, Ctrl+S) asks for a file in the save dialog, named
  `<name>.png` in the image's folder by default (`<name>_<frame>.png` for a frame of an animation), and writes the
  shown frame there; the written file decodes back to the source's pixels.
- **UX-2** — Export a batch (R27): with several images selected, the command asks for a folder and writes each image's
  first frame to `<folder>/<path relative to the project>/<name>.png`, off the UI thread, reporting progress; a Cancel
  button in the status bar stops it after the file being written; the end reports what was written and skipped.
- **UX-3** — Copy (R29): Copy image (button, menu, Ctrl+C while the search box does not have the focus) puts the shown
  frame on the clipboard as PNG and as a 32-bit bitmap with alpha; the channel view, zoom and backdrop do not change
  what is copied.
- **UX-4** — Slice (R28): opening the dialog shows the sheet fitted and the mode last used in the session (Cell size,
  32 × 32, at first); each change of a field redraws the cuts and the summary at once; "Skip empty cells" drops grid
  cells with no opaque pixel from the cuts and the numbering.
- **UX-5** — Slice writing: "Slice to folder…" asks for a folder (the sheet's folder at first), writes one PNG per cut
  at the source's depth, closes the dialog and reports in the status bar; Cancel or Escape closes without writing.
- **UX-6** — Replacing: any write whose target exists asks first ("3 files already exist in D:\out. Replace them?")
  with Replace and Cancel; Cancel writes nothing.
- **UX-7** — Commands act on what they name: they are unavailable (disabled button, absent menu item, ignored key)
  while no image is decoded, and a failed decode or write reports its reason without closing anything else.
- **UX-8** — Keyboard: the new bar buttons are Tab stops with tooltips naming their keys ("Copy image (Ctrl+C)",
  "Export as PNG (Ctrl+S)", "Slice sprite sheet"); the dialog's fields are reachable by Tab in reading order, Enter
  activates "Slice to folder…" when enabled, Escape cancels, and focus returns to where it was.
- **UX-9** — State matrix:

  | State | Shows |
  |---|---|
  | one still image | bar with Copy, Export, Slice; menu items |
  | one animated image | as above; export names the frame |
  | several images, mixed with other kinds | "Export N images as PNG…" counting images only |
  | no image / failed decode | no new command available |
  | slice: cell size, cell count, gaps | cuts and summary for each |
  | slice: nothing fits / no opaque pixel | the reason; Slice to folder disabled |
  | batch under way, cancelled, finished with skips | the status texts of UI-7 |
  | target exists | the Replace question |
  | worst case | a 1 × 1 sheet; a 4,096 × 4,096 sheet of 16 × 16 cells (65,536 cuts); a sheet with 1,000 one-pixel specks; a 16-bit PNG; a 300-frame GIF; 1,000 selected assets; the dialog at 800x600 |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The demo's "ImageInspector" page gains a capture state `regions` showing the cut overlay; the app's boards gain the states `slice-grid`, `slice-gaps` and `slice-none`. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: formats other than PNG, APNG output, export of mip levels and faces (R46), model views (R39), Unity `.meta` slices (R58), pivots and borders, saved slice settings, drag-to-edit cuts, UI Automation. |

## Results

Built 2026-12-09, not yet captured or walked: captures are held while the owner uses the machine (hold of
2026-12-09). Framework: `123789e24` (`SpriteSlicing`, `ImageExport`), `48e8353aa` (`ImageInspector.Regions`),
`10339a85e` (demo state `regions`), `37eef43cd` (`Clipboard.SetImage`). App (`darkraise-asset-viewer`): `5984c1d`
(`SlicePlan`: cuts and the summary line, UI-4, UI-6), `21af5f1` (copy, export one, batch export with progress and
cancel, slice writing, the Replace question; Ctrl+C and Ctrl+S; UI-7, UX-1 to UX-3, UX-5, UX-6), `4416155` (the slice
dialog, UI-3, UX-4), `4cf7bd1` (the grid menu's image commands, UI-2, UX-7), `bed1916` (bar buttons, menu items,
keys, status-bar Cancel and the Replace alert wired into the shell, UI-1, UX-8), `9e9a34c` (a sprite sheet sample,
the capture step `slice=` and the board states `slice-grid`, `slice-gaps`, `slice-none`, OP-1), `513557d` (README).
`scripts/test.ps1`: 126 passed (37 new: `SlicePlanTests`, `ImageExportCommandsTests`, `SliceDialogTests`,
`ImageMenuTests`, `ShellKeysTests`).

Captured 2026-12-09 on framework commit `50f6c7c23` and app commit `4419b42` (hidden captures, allowed by the owner
for this epic). The app: the board states `slice-grid`, `slice-gaps`, `slice-none`, `inspect-zoomed` and
`inspect-animated` at both sizes and themes under `.dforge/ui-ux/app-shell/<size>-<theme>/` (20 pictures; opened: 1280
dark grid and zoomed, 1280 light gaps and none, 800 light gaps and animated, 800 dark none). The first 800x600
captures cut the dialog's summary off at the right edge, fixed in `4419b42` by pairing the x and y fields on one row.
The control: the demo's `regions` state under `.dforge/ui-ux/image-inspector/<size>/` (4 pictures, 2 opened). No
picture of the grid menu, the Replace alert or a status text: the capture step drives no menu, alert or command. No
live walk.

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/inspect-zoomed.png, .dforge/ui-ux/app-shell/800x600-light/inspect-animated.png, OneDecodedImage_OffersCopyExportAndSlice | the three buttons follow the frame buttons and wrap with the bar; open: the slice icon (a 2 × 2 grid) sits beside the pixel-grid toggle and looks like it |
| UI-2 | pass | OneDecodedImage_OffersCopyExportAndSlice, SeveralAssets_OfferToExportTheirImages_CountingImagesOnly, SeveralAssetsWithNoImage_OfferNothing, OneImageNotDecoded_OrNotAnImage_OffersNothing | by test only: the items the menu is built from; the menu itself has no picture |
| UI-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/slice-grid.png, .dforge/ui-ux/app-shell/800x600-dark/slice-grid.png, Opening_ShowsTheGivenSettings_TheirCuts_AndTheirSummary | the mode is a drop-down labelled "Cut by" |
| UI-4 | pass | .dforge/ui-ux/app-shell/1280x800-light/slice-gaps.png, .dforge/ui-ux/app-shell/1280x800-dark/slice-grid.png, TheModesFields_AreTheOnlyOnesShown, CellSize_CutsTheCellsThatFit_AndCountsThem, CellCount_SharesTheSheet_WithMarginsAndSpacing | x and y share a row ("Cell size", "Margin X, Y", "Spacing X, Y") |
| UI-5 | pass | .dforge/ui-ux/image-inspector/1280x800/default_comfortable_dark_072_ImageInspector__regions.png, .dforge/ui-ux/image-inspector/800x600/default_comfortable_light_072_ImageInspector__regions.png, Regions_AreOutlinedOverTheImage_FollowingTheZoom_OverADarkHalo, Regions_AreNumberedInTheirOrder_WhenWideEnoughOnScreen, Regions_OutsideTheCanvas_AreNotDrawn, SettingRegions_Repaints_AndNoRegionsDrawNothing | numbered at 78%, unnumbered at 28% where each cut is under 24 device pixels |
| UI-6 | pass | .dforge/ui-ux/app-shell/1280x800-dark/slice-grid.png, .dforge/ui-ux/app-shell/1280x800-light/slice-gaps.png, .dforge/ui-ux/app-shell/1280x800-light/slice-none.png, NothingToCut_SaysWhy_AndSliceToFolderIsDisabled, OneSlice_IsSingular, CellsThatDoNotFit_SayTheSheetsSize_AndCannotBeSliced, Gaps_OnATransparentSheet_SayThereAreNoOpaquePixels | "32 slices of 32 × 32", "29 slices", "The cells do not fit in 48 × 48" with the button disabled |
| UI-7 | pass | CopyImage_PutsTheShownFramesPixelsOnTheClipboard_AndSaysSo, ExportSelectedImages_WritesEachImageBelowTheFolder_ReportsProgress_AndCountsTheSkipped, ExportSelectedImages_CancelledAfterTheFirst_StopsThere_AndSaysSo, WriteSlices_WritesOnePngPerCut_NamedInOrder_AndSaysSo, ExportImage_ThatCannotBeDecoded_SaysWhy | by test only: the texts the commands report; that the shell shows them in the status bar is read from the code (no test of the wiring) |
| UI-8 | pass | .dforge/ui-ux/app-shell/1280x800-dark/slice-grid.png, .dforge/ui-ux/app-shell/1280x800-light/slice-none.png, .dforge/ui-ux/image-inspector/800x600/default_comfortable_light_072_ImageInspector__regions.png | the dialog is tokens in both themes; the cut colour and halo are `[ThemeExempt]`, read from the code |
| UX-1 | pass | ExportName_IsTheImagesName_WithTheFrameForAnAnimation, ExportImage_WritesAPngThatDecodesBackToTheSourcesPixels, WritePng_WritesTheSourcePixelsWithStraightAlpha, WritePng_KeepsASixteenBitSourceAtSixteenBits, WritePng_WritesTheFrameAskedFor | by test only: the save dialog was not walked |
| UX-2 | pass | ExportSelectedImages_WritesEachImageBelowTheFolder_ReportsProgress_AndCountsTheSkipped, ExportSelectedImages_CancelledAfterTheFirst_StopsThere_AndSaysSo, ExportBatchAsync_WritesEveryImage_SkipsWhatCannotBeDecoded_AndReportsProgress, ExportBatchAsync_StopsBeforeTheNextFile_WhenCancelled | by test only; the status bar's Cancel button is wired in the shell, read from the code |
| UX-3 | pass | CopyImage_PutsTheShownFramesPixelsOnTheClipboard_AndSaysSo, CtrlC_CopiesTheImage_OnlyWhileTheSearchDoesNotHaveTheFocus, DibV5_IsABottomUpThirtyTwoBitBitmapWithAnAlphaMask_AndStraightColour, Png_DecodesToTheStraightImage | by test only; a paste into another program is owed to a live walk |
| UX-4 | pass | .dforge/ui-ux/app-shell/800x600-dark/slice-grid.png, TheFirstSettings_CutCellsOf32By32, ChangingAField_RedrawsTheCutsAndTheSummary_AtOnce, SkipEmpty_DropsTheEmptyCells, SkipEmpty_DropsCellsWithNoOpaquePixel_FromTheCutsAndTheCount | a field redraws when its value is committed (Enter, focus leaving or a step button), not per keystroke |
| UX-5 | pass | SliceToFolder_HandsOverTheCutsAndTheName_AndABlankNameIsTheSheets, WriteSlices_WritesOnePngPerCut_NamedInOrder_AndSaysSo, WriteSlices_WritesEachCutAsItsOwnPng, SliceFileName_NumbersFromZero_PaddedToTheLastNumbersDigits | by test only: the folder dialog, Cancel and Escape were not walked |
| UX-6 | pass | ExportImage_OverAnExistingFile_AsksFirst_AndCancelWritesNothing, ExportSelectedImages_OverExistingFiles_AsksWithTheirCount_AndCancelWritesNothing, WriteSlices_OverExistingFiles_ThatAreNotReplaced_WritesNothing_AndSaysItDidNot | by test only: the alert has no picture |
| UX-7 | pass | OneImageNotDecoded_OrNotAnImage_OffersNothing, ExportImage_ThatCannotBeDecoded_SaysWhy, CopyImage_ThatTheClipboardRefuses_SaysWhy, WritePng_LeavesNoFileWhenTheSourceCannotBeDecoded, .dforge/ui-ux/app-shell/1280x800-dark/non-image.png | without a decoded image the bar is hidden, so its buttons are too |
| UX-8 | pass | EachShortcut_GivesItsCommand_WhereverTheFocusIs, ACommandsShortcutText_IsTheChordThatGivesIt, AKeyWithOtherModifiers_OrNoShortcutAtAll_GivesNoCommand | not walked live: the Tab order (the dialog's inspector, then its fields top to bottom), the tooltips, Enter, Escape and the focus return are read from the code; Enter in a number field commits it and also activates "Slice to folder…" |
| UX-9 | pass | .dforge/ui-ux/app-shell/board-1280x800-dark.png, .dforge/ui-ux/app-shell/board-800x600-light.png, ByGaps_FindsEverySpriteOfALargeSheet_InReadingOrder, SelectedImageCount_CountsImagesOnly | worst case: the dialog at 800x600 is pictured; the gaps search finds all 16,384 sprites of a 2,048 × 2,048 sheet and the 16-bit PNG has a test (`WritePng_KeepsASixteenBitSourceAtSixteenBits`); open: no test of a 1 × 1 sheet or of 1,000 one-pixel specks, the 4,096 × 4,096 sheet's 65,536 cuts and the gaps search on it run on the UI thread and were not timed, and a 300-frame GIF and 1,000 selected assets were not exported |
| OP-1 | pass | .dforge/ui-ux/image-inspector/1280x800/manifest.tsv, .dforge/ui-ux/app-shell/board-1280x800-light.png | |
| OP-2 | pass | .dforge/ui-ux/image-inspector/800x600/manifest.tsv, .dforge/ui-ux/app-shell/board-800x600-dark.png | |
| OP-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/slice-grid.png | none of the out-of-scope items was built |

Owed to a live walk (with the owner's leave): UX-8's Tab order, tooltips, Enter, Escape and focus return; a paste of
a copied image into another program; the save and folder dialogs; the grid menu and the Replace alert on screen.

Open for the owner, ruled during the build: Ctrl+S with several images selected runs the batch export; the slice
summary has two reasons beyond the contract's ("Every cell is empty" when skipping empty cells leaves none, "No region
of N pixels or more" when the minimum size drops every region); a batch's end text says "could not be decoded" for
any skipped image, a failed write included; the dialog keeps all its fields for the session, not the mode alone; a
cancelled batch says "Export cancelled; N images written to <folder>".
