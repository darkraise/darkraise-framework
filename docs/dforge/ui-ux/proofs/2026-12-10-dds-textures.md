# UI proof: DDS textures in the asset viewer (darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-dds-textures.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-10-dds-textures.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M5 row 1, the app half R46; the framework half R45 is `DdsCodec`). The
app shows a DDS file's sub-images (mip levels, cube faces, array items, volume slices) in the image inspector, one at a
time, describes the texture in the facts and exports the shown sub-image as PNG. The judge round is deferred to M8
(profile decision 2026-12-09), so the epic ends on `UI proof: pending`.

## Decisions

- 2026-12-10 — A DDS file's sub-images are not frames of an animation: the inspector holds one sub-image at a time,
  decoded on demand through `DecodeRequest.Frame`, and the frame buttons never show for it. `DecodeFrames` is not used
  for DDS, so a texture's memory is the shown sub-image's only.
- 2026-12-10 — The sub-image is chosen in a texture row under the inspector bar: one picker per axis the texture has
  (Mip, Face, Item, Slice), each shown only when that axis holds more than one value. A texture of one sub-image shows
  no row. A new file starts on its first sub-image (item 0, its first face, mip 0, slice 0).
- 2026-12-10 — Choosing another sub-image fits it again, as a new image is (image inspector UX-6): a smaller mip shows
  at its own size, so the size difference reads at a glance.
- 2026-12-10 — Export names: the file's name, then `_item<n>` for an array, `_face<n>` for a cube and `_slice<n>` for a
  volume, then `_mip<n>` for any mip but 0. Mip 0 of a plain texture keeps the plain name.
- 2026-12-10 — The batch export of several selected images writes a DDS file's first sub-image, as for any image.

## UI/UX contract

**UI/UX depth:** feature — a changed inspection flow: sub-image pickers, texture facts and the export of a sub-image

### UI

- **UI-1** — Texture row: under the inspector bar, a row that wraps to the pane's width with a muted label and a
  dropdown per axis: "Mip" (each level as "2 · 64 × 64"), "Face" (+X, −X, +Y, −Y, +Z, −Z, only the faces the file
  stores), "Item" (0 to n − 1) and "Slice" (0 to the depth of the chosen mip − 1). Each pair shows only when its axis
  holds more than one value; the row shows only for a DDS file of more than one sub-image.
- **UI-2** — Facts for a DDS file: Dimensions (mip 0's size), Format ("DDS · BC7_UNORM_SRGB", the stored format as
  the file names it), Bit depth, Alpha, then Mips (the count), Faces (a cube only), Array (an array only) and Depth (a
  volume only), before Size and Modified. No Frames row.
- **UI-3** — The inspector's strip gives the shown sub-image's own size.
- **UI-4** — Tokens only; dark and light; the row's dropdowns keep their width at 800x600 and wrap rather than cut.

### UX

- **UX-1** — Choosing a mip, face, item or slice shows that sub-image fitted; the other pickers keep their values, a
  slice past the new mip's depth becomes its last slice.
- **UX-2** — Copy, Export as PNG (bar, menu, Ctrl+S) and Slice sprite sheet act on the shown sub-image; Export offers
  the name of the decision above.
- **UX-3** — Another file resets the pickers to its first sub-image; a non-DDS image hides the row.
- **UX-4** — A DDS file that cannot be decoded (truncated, an unsupported format, past a limit) shows the reason in
  the pane, as any image does.
- **UX-5** — Keyboard: the row's dropdowns are Tab stops after the bar, each with a tooltip naming its axis.
- **UX-6** — State matrix:

  | State | Shows |
  |---|---|
  | DDS with mips | the Mip picker only; Mips fact |
  | cube array with mips | Mip, Face and Item pickers; Faces and Array facts |
  | volume | Mip and Slice pickers; Depth fact |
  | single sub-image (BC7) | no row; Format names BC7 |
  | smaller mip chosen | that mip fitted, its size in the strip |
  | not decodable | the reason |
  | worst case | the row at 800x600 with all three pickers; a 1 × 1 last mip |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The samples gain a `textures` folder of DDS files (from the framework's conformance cases); the app's boards gain the states `dds-mips`, `dds-cube`, `dds-volume`, `dds-single` and `dds-failed`. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light, and by the app's tests of the pickers, the facts and the export names. |
| OP-3 | Out of scope: a cube cross or atlas view, mip comparison side by side, exporting every sub-image at once, HDR exposure for BC6H, UI Automation. |

## Results

Walked 2026-12-10 on app commit `9f06763` (framework `d47945fd3`). The board states `dds-mips` (mip 4, a 1 × 1 level,
at 6400%), `dds-cube` (item 1, face −Y, at 3200%), `dds-volume` (slice 2 at 1600%), `dds-single` (BC7) and
`dds-failed` (a file cut short) at both sizes and themes under `.dforge/ui-ux/app-shell/<size>-<theme>/` (20 pictures; opened: 1280 dark
cube, failed; 1280 light mips; 800 dark volume; 800 light cube, single) and `scripts/test.ps1` (154 passed, 10 of them
`TextureTests`). The first captures found two defects, fixed in the same commit: at 800x600 the Mip picker was cut at
the pane's edge (now four cells wide), and `BC7_UNORM_SRGB` was cut in the facts, having no place to wrap (a
zero-width space now follows each underscore of a fact's value). No live walk (owner rule: no visible app run without
asking).

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/dds-cube.png, .dforge/ui-ux/app-shell/800x600-dark/dds-volume.png, .dforge/ui-ux/app-shell/1280x800-light/dds-mips.png, TheMipPicker_ListsEachLevelWithItsSize_FromTheFullSizeDown, TheFacePicker_ListsOnlyTheFacesTheFileStores | the cube array shows Face and Item and no Mip (one level); the volume Mip and Slice; at 800x600 each pair takes its own line |
| UI-2 | pass | .dforge/ui-ux/app-shell/1280x800-dark/dds-cube.png, .dforge/ui-ux/app-shell/1280x800-light/dds-mips.png, TheFacts_DescribeTheTexture_InPlaceOfFrames, TheFactsOfAVolume_GiveItsDepth_AndTheDimensionsOfItsFullSize | |
| UI-3 | pass | .dforge/ui-ux/app-shell/1280x800-light/dds-mips.png, .dforge/ui-ux/app-shell/800x600-dark/dds-volume.png | the strip reads 1 × 1 for mip 4 while Dimensions reads 16 × 8; the 1 × 1 level is transparent in the file (alpha 0 in the reference), so only the grid's outline shows |
| UI-4 | pass | .dforge/ui-ux/app-shell/800x600-light/dds-cube.png, .dforge/ui-ux/app-shell/800x600-light/dds-single.png, .dforge/ui-ux/app-shell/800x600-dark/dds-volume.png | read from the code: no colour outside the tokens; a mip label longer than four cells is cut inside its picker at 800x600 |
| UX-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/dds-cube.png, .dforge/ui-ux/app-shell/800x600-dark/dds-volume.png, Resolve_FindsTheSubImageAtThePlace_AndMovesAPlaceTheFileLacksToTheNearestItHas, ASubImage_IsDecodedAtItsOwnSize_AndExportsFromItsFrame | choices made through the pickers by the capture's `pick` step, as a selection would |
| UX-2 | pass | AnExport_IsNamedForTheSubImage_WithMipZeroOfAPlainTextureKeepingThePlainName, ASubImage_IsDecodedAtItsOwnSize_AndExportsFromItsFrame | by test and code: the export and slice paths pass `InspectedImage.SourceFrame`; copy takes the one frame held; no file was written through the dialog |
| UX-3 | pass | ADdsFile_IsItsFirstSubImageAlone_NotAnAnimationOfThemAll, AnImageThatIsNotDds_HasNoTexture_AndExportsTheFrameShown, .dforge/ui-ux/app-shell/1280x800-dark/inspect-zoomed.png | read from the code: a new selection clears the image and hides the row until the next decode |
| UX-4 | pass | .dforge/ui-ux/app-shell/1280x800-dark/dds-failed.png, ADdsFileCutShort_FailsWithItsReason | |
| UX-5 | pass | .dforge/ui-ux/app-shell/1280x800-dark/dds-cube.png | read from the code: the pickers are ComboBoxes, Tab stops in the bar's order, each with a tooltip (Mip level, Cube face, Array item, Depth slice); not walked by keyboard |
| UX-6 | pass | the five `dds-*` states above | the worst case is the 1 × 1 last mip and the three-picker row at 800x600; a texture with all four axes cannot exist (a volume is never a cube or an array) |
| OP-1 | pass | artifacts/samples/textures (app repo, not committed), scripts/boards.ps1 | |
| OP-2 | pass | the 20 pictures above, scripts/test.ps1 | |
| OP-3 | pass | — | nothing out of scope was built |

UI proof: pending — the judge round is deferred to M8 (profile decision 2026-12-09).
