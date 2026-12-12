# UI proof: Unity materials (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-11-unity-materials.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-11-unity-materials.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The delta below was written before the app build (M7 row 3, R59), at feature depth: a model in a Unity project is
shown with the materials Unity gives it, the inspector names where each material came from, and a toggle on the model
bar shows the file's own materials instead. Core applies a model's `.meta` and `.mat` files (`UnityMaterials.Apply`,
`ModelMaterial.Source`, `ModelLoadNoteKind.UnresolvedMaterial`); Win32UI's `ModelInspector` shows the source in the
material rows. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-11 — The full Unity flow: a remap to a `.mat` GUID, Material Creation Mode None giving Unity's default
  material, and the legacy external-materials mode's search by name. (Owner: "full flow".)
- 2026-12-11 — The legacy by-name search is built. (Owner.)
- 2026-12-11 — Display: the source as a label in the material rows, and a "Unity materials" toggle on the model bar.
  (Owner.)
- 2026-12-11 — A `.mat` without Standard or URP property names changes only its source label and is reported.
  (Owner.)
- 2026-12-11 — The toggle keeps its state from one model to the next, like the grid and axes toggles; it is on when the
  app starts. (Claude, within the approved design.)

## UI/UX contract

**UI/UX depth:** feature — materials from the engine project, a source label, a bar toggle and report notes

- **UI-1** — A model whose `.meta` remaps its material to a Standard `.mat` is drawn with that `.mat`'s texture and
  colour; one in the legacy mode is drawn with the `.mat` found by name; in both themes and sizes.
- **UI-2** — Each material row of the inspector that Unity gives names its `.mat` (project-relative) or "Unity default
  material", with its alpha mode.
- **UX-1** — The "Unity materials" toggle on the model bar, on by default and shown only when a material comes from
  Unity, shows the file's own materials when turned off and Unity's again when turned on; texture activation, the
  texture extraction, the PNG save and the GLB export act on the model shown.
- **UX-2** — A remap to a GUID no file has, a `.mat` that cannot be read or holds no Standard or URP names, and a
  texture that cannot be found are listed in the load report; the model is still shown.
- **OP-1** — The `.meta`, the `.mat` files and their textures are read off the UI thread, with the model; each `.mat`
  and texture is read once however many materials share it.

### Worst-case data

1,760 FBX files of plant-tycoon (1,318 with a changed material), every one of its 16 `.mat` files (Shader Graph and
custom shaders), a remap to a missing GUID, the legacy mode's name and search rules, a texture past the image limits.

## Results

Walked 2026-12-11 on app commits `56202de` and `e5a4177` (framework `ebe46d7e2`). Board states under
`.dforge/ui-ux/app-shell/<size>-<theme>/` at both sizes and themes (16 hidden captures, the samples'
`unity/Assets/Props`): `unity-materials` (the crate remapped to `crate-painted.mat`, inspector and facts scrolled to
their end), `unity-materials-off` (the toggle off), `unity-materials-legacy` (the legacy-mode copy finding
`Legacy/Materials/Painted.mat`, tinted blue) and `unity-materials-report` (a copy remapped to a missing GUID,
scrolled to the report). Opened: 1280x800 dark materials, off, legacy and report, 1280x800 light materials and legacy,
800x600 dark materials and off, 800x600 light report. Tests: `scripts/test.ps1 --filter UnityMaterialInspection
--filter ModelCommands --filter ShellViewModel --filter PreviewInfo` (56 passed); the framework's
`UnityMaterialsTests` and `ModelInspectorTests` (green in session 42). A local apply over plant-tycoon's 1,760 FBX
files changed 1,318 with no error (session 42). No live walk (owner rule: no visible app run without asking).

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-materials.png, .dforge/ui-ux/app-shell/1280x800-light/unity-materials-legacy.png, .dforge/ui-ux/app-shell/800x600-dark/unity-materials.png, LoadModel_InAUnityProject_ShowsTheRemappedMat_AndKeepsTheFilesOwnMaterials, A_remapped_material_is_read_from_the_mat_of_its_guid_and_the_others_stay_the_models_own, The_legacy_mode_looks_for_the_mat_by_Unitys_name_and_search_rules | the grid's thumbnail keeps the file's own materials (open item) |
| UI-2 | pass | .dforge/ui-ux/app-shell/1280x800-light/unity-materials.png, Materials_ShowTheirAlphaMode_AfterAnyFileTheyCameFrom_AndASlotPerTextureSet | at 800x600 the pane cuts the row to "crat…" and the row has no tooltip |
| UX-1 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-materials-off.png, .dforge/ui-ux/app-shell/800x600-dark/unity-materials-off.png, .dforge/ui-ux/app-shell/1280x800-dark/unity-materials-report.png, LoadModel_WithoutACatalog_ShowsTheFilesMaterials, ShellView.Model.cs (`ShowInspectedModel` sets `_model`, which the texture, extraction, save and export commands read) | turning it over resets the camera and playback, as choosing another model does (open item); the board run sets the toggle in code, not with a click |
| UX-2 | pass | .dforge/ui-ux/app-shell/1280x800-dark/unity-materials-report.png, .dforge/ui-ux/app-shell/800x600-light/unity-materials-report.png, LoadModel_WhenTheRemappedMatIsMissing_ReportsIt_WithoutUnityMaterialsToTurnOff, What_does_not_resolve_is_reported_after_the_models_own_notes, A_shader_without_Standard_or_URP_names_changes_only_the_source_and_is_reported | the note is cut at the pane's width in both sizes |
| OP-1 | pass | ShellView.Model.cs (`InspectModelAsync` runs `ModelInspection.LoadModel(path, catalog)` in `Task.Run`), A_texture_two_materials_share_is_read_once | by reading the code; no timing taken (R61 measures the budgets) |

UI proof: pending — the judge round is deferred to M8 (profile decision 2026-12-09).
