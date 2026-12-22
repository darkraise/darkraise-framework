## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 12 / fidelity 17 / states 13 / deviations 17

## What was opened

- Criteria: dforge 5.10.0 `criteria/ui-ux-proof.md`.
- Contract: the report's own "## Delta" section (touch depth: UI-1, UX-1..UX-5, OP-1, worst-case data). The profile is
  `docs/dforge/ui-ux/profile.md`. The report names no state boards; it records "No state boards (touch depth)".
- Screenshots, all four opened (the report says it opened only two):
  `.dforge/ui-ux/app-shell/{1280x800,800x600}-{dark,light}/fbx-textured.png`.
- Tests read: app `tests/DarkraiseAssetViewer.Tests/ModelCommandsTests.cs` (ExportGlb_*, GlbName_*, GlbExported_*);
  framework `tests/Darkraise.Core.Tests/Assets/ModelExportTests.cs` (WriteGlb_*),
  `tests/Darkraise.Core.Tests/Models/GlbWriterTests.cs` (the cited test names exist at the lines the grep found), and
  `tests/Darkraise.Tests/Models/GlbRoundTripTests.cs`.
- Code read only to check the report's "read from the code" claims. The criteria do not accept code reading as
  evidence: `ShellView.Model.cs` (bar, `ExportGlbAsync`), `ShellViewModel.Models.cs`, `ShellKeys.cs`, and
  `ModelExport.WriteGlb`.

## Per item

- **UI-1**: Partly proven. All four captures show the model bar with a file-and-box icon as its last button, after the
  PackageOpen ("Extract textures") button. At 1280x800 it is the fifth icon of row 2. At 800x600 it wraps alone onto a
  third row in both themes, which matches "wrapping with the bar at the pane's width". No capture or test shows the
  tooltip. In the current code the tip is `ShellKeys.Tip("Export as GLB", ShellCommand.ExportGlb)`, which renders
  "Export as GLB (Ctrl+Shift+G)". The keyboard-and-errors contract (2026-12-11) adds that suffix, so it is not an
  uncited deviation here. Still, the tip is not evidenced.
- **UX-1**: Mostly unproven. `GlbName_IsTheModelsName_AsGlb` proves only the offered name. No test or screenshot shows
  any of these: the filter "GLB model (*.glb)", the start folder (the model's folder), or `.glb` being added to a name
  typed without it. The save dialog was never opened. The row is marked pass, not unverifiable, and has no
  **Accepted by:** line.
- **UX-2**: Proven. `ExportGlb_OverAFile_AsksFirst_AndLeavesItWhenRefused` asserts the exact question "1 file already
  exists in <folder>. Replace it?" and that the bytes are unchanged.
- **UX-3**: Proven. `ExportGlb_WritesAModelThatReadsBack_AndSaysSo` asserts "Exported crate.glb".
  `GlbExported_NamesTheFile_TheConvertedImages_AndWhatWasLeftOut` asserts the "1 image" and "2 images converted to
  PNG" copy.
- **UX-4**: Proven. The same test asserts "left out: <first note>" and "(and 2 more)". The GlbWriter tests produce the
  notes.
- **UX-5**: Proven. `ExportGlb_ThatCannotBeWritten_SaysWhy` asserts the "Could not export the model: " prefix for a
  target that is a folder. `WriteGlb_ThatFails_LeavesTheTargetAsItWas_AndNoPartialFile` asserts the target is
  unchanged.
- **OP-1**: Partly proven. `WriteGlb_ReplacesTheTarget_LeavingNoPartialFile` and `WriteGlb_ThatFails_…` prove the
  temporary-file-then-move half. No test shows the "off the UI thread" half: it rests on reading `Task.Run` in the code.
- **Worst-case data**: covered by `GlbRoundTripTests`. Its guard fact asserts that `skinned.fbx` and
  `textured-external.fbx` are among the cases, and its theory runs every loadable glTF conformance case. A folder target
  (UX-5) and an existing target (UX-2) have their own tests.

## Disputed items

- UI-1: The captures show the button, its position and the wrapping, but nothing shows the tip "Export as GLB" (hover).
  The report's only evidence is reading the code. The current code's tip also carries the "(Ctrl+Shift+G)" suffix,
  which the row does not mention.
- UX-1: Only the default file name is tested. The filter, the start folder and the appended `.glb` are evidenced only
  by reading the code ("the save dialog was not opened"). The row should be unverifiable with an **Accepted by:** line,
  or the logic should be moved behind a tested seam.
- OP-1: "Written off the UI thread" has no test or capture. Only the temporary-file move is tested.

## Scores

- **Every Item Has Evidence (12)**: Four of seven items are fully evidenced (UX-2..UX-5). For UI-1 the button is shown
  but the tip is not. UX-1 and OP-1 rest partly or mostly on reading code, with no acceptance line.
- **Built Matches Promised (17)**: The bar in all four captures matches UI-1: icon-only `InspectorButton` styling
  consistent with its neighbours, design-system tokens, placement after Extract textures, and wrapping at 800x600. The
  asserted message copy matches UX-2..UX-5 word for word, and it is sentence case as the profile's voice asks.
- **Every State Is Shown (13)**: Worst-case data and the error, replace and refuse paths are tested. The button's
  control states (hover with its tip, keyboard focus, pending while exporting, and what happens with no model) are not
  shown. Per the profile, hover and focus are proven live or through seams, and neither was done here. There is no
  keyboard walk of the button in this report.
- **Deviations Are Cited (17)**: No rows are marked deviation. The four Decisions are cited to the owner. The one
  difference I found, the tip's shortcut suffix, comes from the cited keyboard-and-errors contract. No uncited change
  of copy or component was found.

Verdict: fix b6e4e8c976f35d13
