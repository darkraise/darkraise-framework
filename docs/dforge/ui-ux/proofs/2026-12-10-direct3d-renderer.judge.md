## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 13 / fidelity 14 / states 12 / deviations 11

## What was opened

- Criteria: dforge 5.10.0 `criteria/ui-ux-proof.md`.
- Contract: the report's own "## UI/UX contract" (UI-1..4, UX-1..4, OP-1..3) and `docs/dforge/ui-ux/profile.md`.
- Screenshots opened: `.dforge/ui-ux/direct3d/1280x800/` dark `direct3d`, `shaded`, `direct3d-wireframe`, `direct3d-too-large`, `worst-case`; light `direct3d-uv`, `no-direct3d`; `.dforge/ui-ux/direct3d/800x600/` dark `no-direct3d`, `direct3d`; light `worst-case`, `direct3d-too-large`; `.dforge/ui-ux/app-shell/1280x800-dark/model.png`, `.dforge/ui-ux/app-shell/800x600-light/model.png`. All 28 demo captures and the 4 app `model.png` files exist.
- Tests read: `tests/Darkraise.Win32UI.Tests/ModelViewTests.cs` (`AnotherRenderer_PreparesTheModelAgain_AndDrawsIt`, `AnotherRenderer_KeepsTheCamera`, `AnotherRenderer_WhileTheModelIsFirstPrepared_StillFramesTheModel`); `tests/Darkraise.Win32UI.Tests/Direct3DRendererTests.cs` (10 test methods, tolerance, golden scenes, each mode and grid against the software renderer).
- Code read (not evidence under the criteria, only for context): `samples/Darkraise.Win32UIDemo/Demos/ModelViewDemos.cs` (capture states, `ShowModel`, `ShowAvailability`, `ShowStatus`), app `src/DarkraiseAssetViewer/Views/ShellView.Model.cs` lines 64-71 and `ShellView.cs` `OnCleanup` line 141.

## Per criterion

### Every Item Has Evidence: 13
- UI-1, UI-2, UI-3, UX-2: the screenshots show them at 1280x800 (switch on the first row with the model choice; disabled switch and the note; "3,340 triangles · Direct3D 11 · full frame", "1 triangle · Direct3D 11 · full frame"; Direct3D 11 pictures in shaded, wireframe, UV checker and Normals; too large showing "Failed" and the view's failure text with the switch still on Direct3D 11). `Direct3DRendererTests` covers the agreement.
- UI-4: the app captures show the crate in the preview pane, but nothing in a picture tells which renderer drew it. The pixel comparison with the software-drawn pictures (2,969 to 3,869 pixels, 1 level) is a claim in the report with no file cited.
- UX-3: the row is marked pass, but its evidence is source code read by the session ("the fallback is read from the code; no device-less host was available"). It has no test or capture and no `**Accepted by:**` line, so it counts as unproven, not as an accepted unverifiable row.
- UX-1: the tests prove the camera is kept and the model is prepared again. Nothing shows that the mode, grid, axes and background are kept, or that the status line shows "Preparing".
- OP-1/OP-2: the files exist at both sizes and themes.

### Built Matches Promised: 14
- At 1280x800 the components, copy and tokens match: the segmented "Software | Direct3D 11", the muted note with the exact promised text, the status line format, teal selection, and dark and light themes on tokens.
- UI-1 says the note sits "beside" the switch. The build puts it on its own line below the switch row and "Reset view".
- At 800x600 the playground overflows. The model-choice row is cut after "Bare triangle", the mode row after "Unlit", and the status line is truncated ("3,340 triangles · Software · f…"). In the `direct3d`, `worst-case` and `direct3d-too-large` captures the status line is cut by the top edge of the page. The contract names "the page at 800x600" as its worst case, and that page drops visible elements.
- The failure text "more than 1000 triangles" is ungrouped, unlike the status line's "3,340". The report owns this as open item 146 in core.

### Every State Is Shown: 12
- The demo data states are all captured at both sizes and themes: software shaded, Direct3D shaded, wireframe and UV, unavailable, too large, and worst case.
- Not shown: the "Preparing" status during a renderer switch, a switch made with the pointer or the keyboard, the switch's hover and keyboard focus states, and the keyboard-only walk to the new control. The profile requires a keyboard walk and focus visibility for accessibility, and the report admits that switching was "Not driven live".
- Not shown: the app with no device and the renderer released at close.
- Not shown: that the switch keeps its value for the next model after "Too large" (UX-2's second clause).
- The `no-direct3d` state is forced through the page's capture seam, which is acceptable for the look.

### Deviations Are Cited: 11
- The note moved from beside the switch to its own line is marked pass. The report explains it (cut off at 800x600) but cites no user answer, profile decision or accessibility need.
- The 800x600 overflow of the segmented rows is noted as "already wider than the page area" and marked pass, with no cited decision.
- UX-3 and the "not driven live" items are marked pass where they should be marked unverifiable with an acceptance.
- The decisions on renderer selection, snapping and filtering are dated and reasoned, and are fine.

## Disputed items

- UX-4: the worst-case row "the page at 800x600" is marked pass. The 800x600 captures show the model-choice row cut after "Bare triangle", the mode row cut after "Unlit", the status line truncated ("… · Software · f…"), and in `direct3d`, `worst-case` and `direct3d-too-large` the status line cut off at the top edge.
- UI-1: the promise puts the muted note "beside" the switch. The captures show it on its own line below the switch and "Reset view" row, marked pass without a cited decision.
- UI-4: `app-shell/*/model.png` shows the crate, but no picture or test shows that Direct3D 11 drew it. The pixel-diff figures are uncited, and `TheDefault_IsDirect3DWhenADeviceCanBeCreated…` tests `ModelRenderers.CreateDefault`, not the app's `Direct3DRenderer.TryCreate` path.
- UX-3: the evidence is the app's source only (`TryCreate` fallback, `_direct3D?.Dispose()` in `OnCleanup`). There is no test, no capture and no `**Accepted by:**` line, yet the row is marked pass.
- UX-1: the tests cover only the camera and the re-preparation. Nothing shows the mode, grid, axes and background kept across a switch, or the "Preparing" status line.

Verdict: fix b6e4e8c976f35d13
