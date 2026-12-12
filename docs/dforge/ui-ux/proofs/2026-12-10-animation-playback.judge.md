## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 9 / fidelity 12 / states 10 / deviations 10

## Inputs read

- Criteria: ui-ux-proof.md (dforge 5.10.0)
- Contract and report: docs/dforge/ui-ux/proofs/2026-12-10-animation-playback.md; profile docs/dforge/ui-ux/profile.md
- Screenshots opened: ModelView 1280x800 dark and light `animated`, `skeleton`, `direct3d-skeleton` (dark and light), `animated-worst-case` (dark and light); 800x600 dark `animated`, light `skeleton`, dark and light `animated-worst-case`; ModelInspector 1280x800 dark and light, 800x600 light `animated`; app `1280x800-light/model.png`, `1280x800-dark/model-animated.png`, `800x600-dark/model-animated.png`, `800x600-light/model-animated.png`; boards `board-1280x800-dark.png`, `board-800x600-light.png`; both `manifest.tsv`.
- Tests read: `tests/Darkraise.Win32UI.Tests/ModelViewPlaybackTests.cs` (lines 100-250; others located by name: `AModelWithoutSkins_HasNoSkeletonToDraw`), `ModelInspectorTests.cs` (names located), app `DarkraiseAssetViewer.Tests/ModelCommandsTests.cs` (names located).

## What the evidence shows

- UI-1, UI-2: the ModelInspector `animated` captures (both themes, both sizes) show Bones 8, Clips 2, a "Clips (2)" section after Materials with "Sway 2.00 s" and "Curl 3.00 s". App `model.png` (crate) shows "Bones 0" and "Clips 0" rows. Kept.
- UI-3: the 1280 `skeleton` and `direct3d-skeleton` captures and the app's `model-animated` show amber bones and joints with a dark halo over the model. Kept. The not-skinned case rests on the test only.
- UI-5: the app's `model-animated` at 1280 and 800 shows clip box, previous/play/next, loop, speed, slider and "0.50 / 1.25 s" under the model bar, wrapping at 800x600 with the transport group kept together. `model.png` shows no playback row and the skeleton toggle greyed out. Kept, except the "No skeleton" tip.
- UX-1, UX-2, UX-4, UX-5, UX-6: the playback tests cover start-playing, looping, stopping at the end and restarting from 0, a zero-length clip, stepping by 1/30 s within the clip, the keys, speed scaling, clip choice keeping the play state, and keys doing nothing without clips.

## Disputed items

- UI-4: the cited dark 1280x800 `animated` capture shows an **empty canvas**. Only the axis gizmo is drawn: no tentacle and no grid, even in the section above. The light capture renders correctly. At 800x600 (both themes) the demo's "2×" speed segment and the clip box are cut off at the column edge, and the canvas below the fold shows no model. The note blames "demo page width", but the item is still marked pass and no decision is cited.
- UX-7: the worst-case evidence the row cites (dark `animated-worst-case` at 1280x800 and 800x600) shows an **empty canvas**, not the 64-joint skeleton the note claims. Only the uncited light 1280 capture shows the skeleton. None of the captures shows the 40 long-named clips: the clip box is closed and shows only one truncated name. The playing state has no picture.
- UX-3: nothing shows that dragging the time slider pauses. The note says it was "read from the code", and the cited test `SettingTheTime_HoldsItInTheClip_DoesNotPause_AndSaysSo` asserts that setting the time does **not** pause. The item is marked pass, not unverifiable, and has no `**Accepted by:**` line.
- UX-1: the tips "Play (Space)" and "Pause (Space)", and the icon switching to Pause while playing, have no screenshot or test ("read from the code"). The item is marked pass with no acceptance.
- UI-5: the report itself says the "No skeleton" tip has no picture, yet the item is marked pass with no acceptance.
- OP-1: the cited `manifest.tsv` files (1280x800 and 800x600) list only `ModelInspector [animated]`. None of the four ModelView states (`animated`, `skeleton`, `direct3d-skeleton`, `animated-worst-case`) is in either manifest, although the PNGs exist.
- OP-2: at 800x600 the demo ModelView captures do not show the rendered model, skeleton or pose: the canvas falls below the fold and is blank. For the demo states, "proven at 800x600" holds only for the controls.

## Criterion notes

- Coverage (9): every item has a row. However, the UI-4 and UX-7 evidence shows a blank viewport, OP-1's manifests do not show the states they are cited for, and UX-1, UX-3 and UI-5 have parts with no evidence and no acceptance line.
- Fidelity (12): the components, tokens, copy and hierarchy match where the canvas renders, and the documented overlay colours are theme-exempt. The dark `animated` and `animated-worst-case` captures render no model, which is a build or capture defect that no test catches. The demo's speed control is clipped at 800x600.
- States (10): the paused, skeleton-on, Direct3D, inspector-with-clips, static-model and app 800x600 states are shown. Missing: playing (no picture), skeleton on a not-skinned model (test only), the open clip list for the 40-clip worst case, a slider drag, tooltips, hover and focus, and any keyboard walk in the demo or the app.
- Deviations (10): the 800x600 demo clipping, the tips that were not driven and the slider-drag pause are all marked pass with no user answer or profile decision cited. The blank dark viewports are not mentioned at all.

Verdict: fix b6e4e8c976f35d13
