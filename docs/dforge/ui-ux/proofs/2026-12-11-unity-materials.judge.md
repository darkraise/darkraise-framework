## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 13 / fidelity 11 / states 12 / deviations 10

## What was read

- Criteria: dforge 5.10.0 `criteria/ui-ux-proof.md`.
- Contract: the report's own Delta (UI-1, UI-2, UX-1, UX-2, OP-1) and `docs/dforge/ui-ux/profile.md`.
- Screenshots opened: 1280x800-dark `unity-materials`, `-off`, `-report`, `-legacy`; 1280x800-light `unity-materials`, `-legacy`; 800x600-dark `unity-materials`, `-off`, `-report`; 800x600-light `-legacy`, `-report`.
- Code and tests read: `src/Darkraise.Win32UI/Controls/ModelInspector.cs` (material rows), `tests/Darkraise.Win32UI.Tests/ModelInspectorTests.cs`, `tests/Darkraise.Core.Tests/Assets/UnityMaterialsTests.cs`, and in the app repository `tests/DarkraiseAssetViewer.Tests/UnityMaterialInspectionTests.cs`, `Views/ShellView.Model.cs`, `Views/ShellKeys.cs` and `WindowCapture.cs` (the toggle and its tooltip).

## Per criterion

### Every Item Has Evidence (13)
- UI-1: covered. The remapped crate is drawn differently from the file's own material (1280 dark and light, 800 dark); the legacy copy is drawn tinted blue (1280 light and dark, 800 light); core tests cover remap and legacy search.
- UI-2: partly covered. The 1280 captures show "crate-painted.mat · Opa…". The "Unity default material" label has no screenshot and no cited test of the row (only the constant in `UnityMaterials.cs` and the untested-here `Material_creation_mode_None…` test, which is not cited). The legacy captures stay at the top of the inspector, so no material row for the legacy source is shown.
- UX-1: mostly covered. On (icon highlighted), off (icon not highlighted, file's materials drawn), and hidden when no Unity material exists (report capture, icon absent). Turning it back on is not shown. The capture sets `IsOn` in code, so no capture shows a click. Texture activation, extraction, PNG save and GLB export acting on the shown model are backed only by a code citation, with no test.
- UX-2: partly covered. The missing-GUID note is shown, but cut off ("The material 'Painted' is remappe…" at 1280, "The material…" at 800). An unreadable `.mat`, a non-Standard `.mat` and a missing texture are covered by core tests only (`What_does_not_resolve…`, `A_shader_without_Standard_or_URP_names…`). That is acceptable as test evidence.
- OP-1: partly covered. The off-thread read is by code reading. `A_texture_two_materials_share_is_read_once` proves one image for a shared texture. No cited test proves that "each `.mat` is read once".

### Built Matches Promised (11)
- UI-2 promises the `.mat` "project-relative". `ModelInspector.cs:141` strips the source to its file name (`source[(source.LastIndexOf('/') + 1)..]`). The capture shows "crate-painted.mat", not its path under `Assets/`. `ModelInspectorTests` pins the file-name form ("glass.mat · Blend").
- The UX-2 note can't be read in either size: the load-report row cuts it at the pane edge, and the report says it has no tooltip. The promise "listed in the load report" holds in name only, because the user cannot read the reason.
- At 800x600 the material row reads "Painted crat…" and the base colour slot "Base…". The source and alpha mode cannot be read at that viewport.
- Toggle: the icon toggle carries the tooltip "Unity materials" (code), sits on the model bar, is on by default and hidden without Unity materials. This matches. Tokens and components match the rest of the shell.

### Every State Is Shown (12)
- States shown: remapped, off, legacy, missing-GUID, at both sizes and themes.
- Not shown: the "Unity default material" (creation mode None) state; a non-Standard `.mat`'s source label in the inspector; the toggle turned back on; the toggle state kept across models (a Decision of the report, with no cited test).
- No keyboard walk for the toggle: its shortcut is listed in `ShellKeys` but not exercised in any cited test. The toggle's focus and hover states are not shown.

### Deviations Are Cited (10)
- No row is marked deviation. Three differences are marked pass with only an uncited note:
  - the file-name-only source label (not noted at all);
  - the cut-off report note with no tooltip;
  - the 800x600 material row cut to "crat…" with no tooltip.
- The open items (thumbnail keeps the file's materials; toggling resets camera and playback) are noted but cite no owner answer or profile decision.

## Disputed items

- UI-2: the inspector shows only the `.mat` file name ("crate-painted.mat"), not its project-relative path. `ModelInspector.cs:141` strips the folder. At 800x600 the row is cut to "crat…", with no tooltip. "Unity default material" has no evidence.
- UX-2: the missing-GUID note is listed but cut to "The material 'Painted' is remappe…" (1280) and "The material…" (800), and has no tooltip. The reported reason cannot be read in either size. The report marks this pass without a citation.
- UX-1: the toggle is only ever set in code. Turning it back on, keeping its state across models, and the commands acting on the shown model have no capture or test.
- OP-1: "each `.mat` is read once" has no evidence. The cited test proves only that a shared texture is read once.

Verdict: fix b6e4e8c976f35d13
