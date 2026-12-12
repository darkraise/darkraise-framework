## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 12 / fidelity 13 / states 11 / deviations 11

# UI proof judgement: Model inspector, thumbnails and export (2026-12-10)

Report: docs/dforge/ui-ux/proofs/2026-12-10-model-inspector.md (its own contract) and docs/dforge/ui-ux/profile.md.

## What I opened

- Inspector demo captures: 1280x800 dark model, dark worst-case, light report; 800x600 dark worst-case, dark report, light empty; both manifest.tsv files (four states x two themes at each size, 16 pictures listed).
- App captures: 1280x800-dark model, model-texture, model-save, model-failed; 1280x800-light loaded; 800x600-light model, model-save; 800x600-dark model-texture; boards board-1280x800-dark.png and board-800x600-light.png. On both boards the tiles labelled model, model-texture, model-save and model-failed are present.
- Tests read: tests/Darkraise.Win32UI.Tests/ModelInspectorTests.cs; app tests ModelCommandsTests.cs, SaveViewDialogTests.cs, ShellKeysTests.cs (darkraise-asset-viewer). I also grepped ShellView.Model.cs for the "Preparing model…" and "No embedded textures" strings. Finding them in the source proves they exist, not that they show.

## Every Item Has Evidence — 12

These rows are well evidenced:
- UI-1: the demo model capture shows Vertices, Triangles, Materials, Textures and Size with two-decimal values, and the worst case shows grouped thousands (11,840 and 17,760). Tests cover the summary and the thousands grouping.
- UI-3: the light report capture shows "Metallic-roughness (not loaded)" muted. ActivatingAnythingElse_RaisesNothing covers the slot not opening.
- UI-4: the 800 light empty capture shows "Select a model to inspect." centred and muted, and a test covers it.
- UI-7: model-texture at both sizes shows "Back to model" first.
- UI-8: loaded.png shows shaded model thumbnails, and model-failed shows the failure tile for broken.glb.
- UX-3: the save dialog shows the size and the 1 to 8,192 range, and the view-model tests cover "Saved crate.png".

These items have no evidence:
- UX-2: the "Preparing model…" state has no capture and no test. Cancelling the load when another asset is chosen is "read from the code". No test exists for either, and there is no **Accepted by:** line.
- UX-4: nothing shows the button turned off with its tip "No embedded textures". HasEmbeddedTextures_OnlyWhenTheFileHoldsOne tests a static predicate, not the button's disabled state or its tip.
- UX-5: the camera being kept across a texture is "read from the code". The Escape test only maps the key to a command. "Back to model" by pointer was not driven.
- UX-6 worst case: the contract asks for "a material with all five slots, a 30-note report". No capture shows the Materials slots or the report section of the worst-case state, at either size. The "Occlusion" slot label appears in no capture and no test.
- Some cited test names no longer exist. For example, Materials_ShowTheirAlphaMode_AndASlotPerTextureSet is now Materials_ShowTheirAlphaMode_AfterAnyFileTheyCameFrom_AndASlotPerTextureSet. Later work renamed them, and the citations were not updated.

## Built Matches Promised — 13

These match the contract:
- Inspector: the facts block moved into a "Summary" section, as the report's Decisions record. Section headings carry counts: "Nodes (4)", "Materials (2)", "Load report (2)". Nodes past 200 start collapsed: "Nodes (1,000)" is collapsed in the worst case. Unnamed meshes show as "Mesh 0" with "1 primitive · 12 triangles". The empty text is muted and centred. Colours are theme tokens in both themes.
- App: at 1280 the bar, the view, the file rows and then the inspector stack as promised. At 800x600 the bar wraps to three rows.
- The failure reason shows in the pane ("broken.glb cannot be previewed: Malformed glTF: …").

These differ from the contract:
- UX-4 copy: the contract says "Replace N files?". The app asks "1 file already exists in <folder>. Replace it?" (ModelCommandsTests line 210). That changes the promised copy.
- UI-2: the test asserts that an empty report's heading is plain "Load report", without the count the contract requires on every heading ("with their counts in the heading").
- 800x600 demo pane, which the worst case requires: the Size value is cut ("1.00 × 1.00 ×…"), as are mesh descriptions ("1 primitive…"), the slot names ("Metallic-ro…") and the report note ("The file 'textures/w…"). The report notes only the slot-name cut and still marks the row pass. A truncated fact value means the worst-case row is not met as promised.
- The bar uses icon-only buttons for Frame, Reset, Grid, Axes, Save view and Extract textures. The contract names the buttons, and the profile's voice is "verbs on buttons". No capture shows their tips or labels.
- The cited app captures now show the later M4 additions: Bones and Clips fact rows and a skeleton toggle in the bar. This report's contract does not name them (see Deviations).

## Every State Is Shown — 11

Shown: the inspector's no-model, model, report and worst-case states in both themes and at both sizes (per the manifests). App states shown: model, texture, save dialog and failed. The focus ring on the inspector is visible in model-texture.

Not shown:
- The app's loading state.
- The disabled Extract textures button with its tip.
- The worst-case slots and the 30-note report.
- Any hover or keyboard-focus state of the bar buttons.
- The status-bar messages "Saved …" and "Extracted …" on screen; tests cover these only at view-model level.

The keyboard-only walk is limited to Enter on one slot (posted with the inspector focused) and an Escape key-mapping test. No walk of the bar or the dialog by Tab is evidenced.

## Deviations Are Cited — 11

- The report marks every row pass and cites only one deviation: Summary as the first tree section, a Decision.
- The "Replace it?" copy, the count-less empty "Load report" heading, and the truncation of facts at 800x600 are uncited differences marked pass.
- OP-3 says "none of the out-of-scope items was built". It cites app-shell/1280x800-dark/model.png, which now shows the skeleton toggle and Bones/Clips rows, both out of scope for this row (M4). The capture was overwritten by later work, and the report does not say so.

## Disputed items

- UI-2: the worst-case capture never shows a material with all five slots ("Occlusion" appears nowhere), and the tested empty "Load report" heading has no count, against "counts in the heading".
- UX-2: no capture or test shows "Preparing model…" or the cancel on choosing another asset; both are only read from the code.
- UX-4: the replace question reads "1 file already exists in <folder>. Replace it?", not "Replace N files?". The disabled button with its "No embedded textures" tip has no capture and no test.
- UX-5: the camera kept across a texture, and "Back to model" by pointer, are unproven. Only the Escape-to-command mapping is tested.
- UX-6: the worst case (five slots, 30-note report) is not visible in any capture. At 800x600 the Size fact and the descriptions are cut, and the loading row has no evidence.
- OP-3: the cited model.png shows a skeleton toggle and Bones/Clips rows, which are listed as out of scope, so "none was built" is not what the evidence shows (the capture is stale, recaptured after M4).

Verdict: fix b6e4e8c976f35d13
