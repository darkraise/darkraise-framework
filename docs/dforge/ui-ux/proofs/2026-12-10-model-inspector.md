# UI proof: Model inspector, thumbnails and export (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-model-inspector.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-10-model-inspector.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M3 row 5, R37 to R39). Core gains `ModelFacts`, `ModelPreviewProvider`
and `ModelExport`; Win32UI gains the `ModelInspector` control and its demo page; the app hosts the model view, the
inspector and the two exports in its preview pane. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-10 — Counts are of the scene as drawn: a mesh used by two nodes counts twice, as the renderer's
  `TriangleCount` does, so the inspector and the view agree. Vertices are the positions of each drawn primitive; the
  bounding box is the world box of the drawn scene (`ModelFacts.Of`).
- 2026-12-10 — The inspector is a Win32UI control, `ModelInspector`: a facts block (counts and size) over one tree with
  the sections Nodes, Meshes, Materials and Load report. It holds no image inspector: activating a texture slot raises
  `TextureActivated` with the image's index, and the host opens it.
- 2026-12-10 — Thumbnails: `ModelPreviewProvider` reads with the default reader registry under `ModelLimits.Default`,
  prepares with the software renderer, frames the model square (`ModelCamera.Frame`, aspect 1) and renders shaded with
  2×2 supersampling on a transparent background, no grid. `AddAssets` registers it behind the image provider.
- 2026-12-10 — Save view renders the view's camera, mode and wire colour again at the chosen size with a transparent
  background, no grid and no gizmo, at rest quality (2×2 supersampling). The width and height are chosen separately
  (1 to 8,192 each), starting from the view's own size; a different aspect shows more or less to the sides, the
  vertical field of view kept.
- 2026-12-10 — Embedded textures are the images whose bytes the model file holds (a GLB buffer or a data URI); an
  image the model points to as a separate file is not extracted, since it already is a file. Each is written as its
  bytes, unchanged; the name is the image's name, else `<model>-<index>`, with the extension of its type (png or jpg),
  characters a file name cannot hold replaced by `_`, and ` (2)`, ` (3)` added to repeats.
- 2026-12-10 — In the app a model takes the image inspector's place in the preview pane, with its own bar; a texture
  slot shows that texture in the image inspector with a "Back to model" button; the model, its camera and its mode are
  kept while the texture is shown.
- 2026-12-10 — The facts are the tree's first section, "Summary", rather than a block above it, so that they scroll
  with the tree in the narrow pane; the other four sections follow it as specified.

## UI/UX contract

**UI/UX depth:** feature — a new inspector control, a new preview kind in the app and two export flows

### UI

- **UI-1** — Inspector facts: Vertices, Triangles, Materials, Textures (grouped thousands) and Size ("2.00 × 1.50 ×
  0.25", the box's width, height and depth in model units, two decimals) as label and value rows.
- **UI-2** — Inspector tree, four sections with their counts in the heading ("Nodes (12)"): Nodes as the scene's
  hierarchy (a node's name, else "Node <index>", and its mesh's name as the description); Meshes (name, else "Mesh
  <index>", with "<primitives> primitives · <triangles> triangles"); Materials (name, else "Material <index>", its alpha
  mode as the description, and a child per texture slot that is set: "Base colour", "Metallic-roughness", "Normal",
  "Occlusion", "Emissive", each with its image's name and an image icon); Load report (one line per note, or "Nothing
  was skipped" muted). Sections start expanded, but Nodes collapses past 200 nodes.
- **UI-3** — A slot whose image has no pixels (missing file, unsupported type) shows "(not loaded)" muted and does not
  open.
- **UI-4** — Without a model the inspector shows the host's empty text, centred and muted, and no tree.
- **UI-5** — Tokens only; dark and light.
- **UI-6** — App: for a model the preview pane shows a bar (Frame, Reset, Mode, Grid, Axes, Save view as PNG, Extract
  textures) wrapping to the pane's width, the model view below it, and below that the facts with the inspector after
  the file rows.
- **UI-7** — App: while a texture is shown, the bar is the image inspector's with "Back to model" first.
- **UI-8** — Thumbnails: models in the grid show a framed, shaded picture on a transparent background (R38); a model
  that cannot be read shows the grid's failure tile.

### UX

- **UX-1** — Activating a texture slot (double click or Enter) raises `TextureActivated`; activating anything else does
  nothing.
- **UX-2** — App: choosing a model loads it off the UI thread (the view says "Preparing model…"); a model that cannot be
  read shows the reason in the pane, as an image does; choosing another asset cancels the load.
- **UX-3** — App: Save view as PNG asks the size in a dialog (Width and Height, starting at the view's size and held
  within 1 to 8,192), then the file through the save dialog (`<model>.png` beside the asset's name),
  renders off the UI thread and says "Saved <file>" in the status bar, or the reason it failed.
- **UX-4** — App: Extract textures asks a folder, writes each embedded texture there, asks once before replacing files
  that exist ("Replace N files?"), and says "Extracted N textures to <folder>" in the status bar. The button is off,
  with the tip "No embedded textures", when the model holds none.
- **UX-5** — App: "Back to model" or Escape returns from a texture to the model at the camera it had.
- **UX-6** — State matrix:

  | State | Shows |
  |---|---|
  | inspector: no model | the empty text |
  | inspector: a model | facts and the four sections |
  | inspector: report with notes, slot not loaded | the notes; the slot muted |
  | app: model loading, failed, shown | "Preparing model…", the reason, the view |
  | app: texture from a slot | the image inspector and "Back to model" |
  | app: save view dialog | the view's size in both fields |
  | worst case | a model with no names anywhere, 1,000 nodes, a material with all five slots, a 30-note report; the inspector in the 800x600 pane |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | A demo page "ModelInspector" with capture states (model, empty, report, worst-case) is the control's board; the app's board states `model`, `model-texture` and `model-save` are its flows. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: Direct3D 11 (row 6), skeletons, bones and clips (M4), editing or re-saving a model, extracting external textures, picking parts in the view from the tree. |

## Results

Captured 2026-12-10. Framework 0119f1265, cea9629fc, f316570c6 (core), 51bc8d603, 4773ccb05 (control and demo page):
the demo page's four states at both sizes and themes under `.dforge/ui-ux/model-inspector/<size>/` (16 pictures). App eb356d7, f4a2c7b,
b200415 (the grid showed a box glyph for models instead of asking for their thumbnail, found by the board), e427b13
(a glTF crate with an embedded plank texture and a broken.glb in `scripts/make-samples.ps1`; board states `model`,
`model-texture`, `model-save`, `model-failed` through two new capture steps): `.dforge/ui-ux/app-shell/<size>-<theme>/` (with `loaded`,
`list` and `non-image` recaptured, `non-image` now the sound). Opened: inspector 1280 dark model and worst-case, 1280
light report, 800 dark report, 800 light empty; app 1280 dark model, model-texture, model-save, model-failed; 1280 light
loaded; 800 light model and model-save; 800 dark model-texture. Tests: `tools/test.sh --project win32ui
"ModelInspector"` (14), core-tests `Darkraise.Tests.Assets` and `Darkraise.Tests.Models` green, app tests (141) green
with `AssetTextTests` changed for the glyph. The `model-texture` state activates the slot by posting Enter to the window
with the inspector focused, so the tree's own key handling raised the activation. Not driven live: the file and folder
dialogs, the save and extract writes from the app, "Back to model" by pointer, the camera kept across a texture.

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/model-inspector/1280x800/default_comfortable_dark_091_ModelInspector__model.png, .dforge/ui-ux/app-shell/1280x800-dark/model.png, TheSummary_CountsTheDrawnScene_AndGivesTheSize, LargeCounts_AreGroupedInThousands, Of_CountsTheSceneAsDrawn_AMeshUsedTwiceCountingTwice | as the tree's Summary section (Decisions) |
| UI-2 | pass | .dforge/ui-ux/model-inspector/1280x800/default_comfortable_light_091_ModelInspector__report.png, .dforge/ui-ux/model-inspector/1280x800/default_comfortable_dark_091_ModelInspector__worst-case.png, TheSections_AreSummaryNodesMeshesMaterialsAndTheReport_WithTheirCounts, Nodes_FollowTheHierarchy_NamedOrNumbered_WithTheirMesh, Meshes_ShowTheirPrimitivesAndTriangles, Materials_ShowTheirAlphaMode_AndASlotPerTextureSet, TheReport_ListsItsNotes_OrSaysNothingWasSkipped, ManyNodes_StartCollapsed | at 800x600 a slot's image name is cut by the column width |
| UI-3 | pass | .dforge/ui-ux/model-inspector/1280x800/default_comfortable_light_091_ModelInspector__report.png, .dforge/ui-ux/model-inspector/800x600/default_comfortable_dark_091_ModelInspector__report.png, ActivatingAnythingElse_RaisesNothing | |
| UI-4 | pass | .dforge/ui-ux/model-inspector/800x600/default_comfortable_light_091_ModelInspector__empty.png, WithoutAModel_TheInspectorShowsTheEmptyText_AndNoTree | |
| UI-5 | pass | .dforge/ui-ux/model-inspector/1280x800/default_comfortable_light_091_ModelInspector__report.png, .dforge/ui-ux/model-inspector/1280x800/default_comfortable_dark_091_ModelInspector__model.png, AThemeChange_RecoloursTheMutedRows | |
| UI-6 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model.png, .dforge/ui-ux/app-shell/800x600-light/model.png | the bar wraps to three rows at 800x600; there the inspector starts below the fold and the facts scroll |
| UI-7 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model-texture.png, .dforge/ui-ux/app-shell/800x600-dark/model-texture.png | |
| UI-8 | pass | .dforge/ui-ux/app-shell/1280x800-light/loaded.png, .dforge/ui-ux/app-shell/1280x800-dark/model-failed.png, CreatePreview_FramesTheModel_SquareAtTheRequestedSize_OnATransparentBackground, CreatePreview_IsPremultiplied, CanPreview_OnlyModels, Glyph_IsNoneForAnImageOrAModel_AndTheKindsOwnOtherwise | failed first: the app's glyph hid the thumbnail (fixed in b200415) |
| UX-1 | pass | ActivatingALoadedSlot_RaisesTextureActivated_WithItsImage, ActivatingAnythingElse_RaisesNothing, .dforge/ui-ux/app-shell/1280x800-dark/model-texture.png | Enter through the tree's key handling in the capture; double click by test only |
| UX-2 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model.png, .dforge/ui-ux/app-shell/1280x800-dark/model-failed.png, LoadModel_ReadsTheFile_WithItsTextures | "Preparing model…" has no picture (the crate loads faster than a capture); the cancel on another asset is read from the code (the preview's token) |
| UX-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model-save.png, .dforge/ui-ux/app-shell/800x600-light/model-save.png, Opening_OffersTheViewsSize, TheFields_HoldTheSizeWithinOneTo8192, Save_GivesTheChosenSize_AndClosesWhenSaved, Save_ThatWasCancelled_LeavesTheDialogOpen, SaveModelView_WritesThePictureAtTheChosenSize_OnTransparency_AndSaysSo, SaveModelView_OverAFile_AsksFirst_AndLeavesItWhenRefused, SaveModelView_ThatCannotBeWritten_SaysWhy, ModelViewName_IsTheModelsName_AsPng | the save dialog and the write were not driven live |
| UX-4 | pass | ExtractTextures_WritesTheEmbeddedOnes_AndCountsThem, ExtractTextures_OverFiles_AsksOnce_AndWritesNothingWhenRefused, HasEmbeddedTextures_OnlyWhenTheFileHoldsOne, EmbeddedTextures_AreTheImagesTheFileHolds_NamedByImageOrModel, EmbeddedTextures_NumberRepeatedNames, WriteTextures_WritesEachTexturesBytesUnchanged | the button's off state and its tip have no picture: the sample crate holds a texture |
| UX-5 | pass | Escape_ClearsTheSearch_WhileTheSearchHasTheFocus_AndElseGoesBackToTheModel, .dforge/ui-ux/app-shell/1280x800-dark/model-texture.png | the kept camera is read from the code: the view is hidden, not reset |
| UX-6 | pass | .dforge/ui-ux/model-inspector/800x600/default_comfortable_light_091_ModelInspector__empty.png, .dforge/ui-ux/model-inspector/1280x800/default_comfortable_dark_091_ModelInspector__model.png, .dforge/ui-ux/model-inspector/800x600/default_comfortable_dark_091_ModelInspector__report.png, .dforge/ui-ux/model-inspector/800x600/manifest.tsv, .dforge/ui-ux/app-shell/800x600-dark/model-failed.png, .dforge/ui-ux/app-shell/800x600-dark/model-texture.png, .dforge/ui-ux/app-shell/800x600-light/model-save.png | worst case is the demo's state at 800x600; the app's loading state has no picture (UX-2) |
| OP-1 | pass | .dforge/ui-ux/model-inspector/1280x800/manifest.tsv, .dforge/ui-ux/app-shell/board-1280x800-dark.png | |
| OP-2 | pass | .dforge/ui-ux/model-inspector/800x600/manifest.tsv, .dforge/ui-ux/app-shell/board-800x600-light.png | |
| OP-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model.png | none of the out-of-scope items was built |
