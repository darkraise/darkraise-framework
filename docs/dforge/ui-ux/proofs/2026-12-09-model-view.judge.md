## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 11 / fidelity 16 / states 12 / deviations 16

## What was read

- Criteria: `C:/Users/quang/.claude-game.quangtc94/plugins/cache/darkraise/dforge/5.10.0/criteria/ui-ux-proof.md`
- Contract and report: `docs/dforge/ui-ux/proofs/2026-12-09-model-view.md`; profile `docs/dforge/ui-ux/profile.md`
- Screenshots I opened (all under `.dforge/ui-ux/model-view/`):
  - 1280x800: dark shaded, dark wireframe, dark no-grid, dark empty, dark worst-case, dark background, light uv-checker, light unlit, light empty, light failed
  - 800x600: light shaded, light wire-shaded, dark normals, light worst-case
- Tests read: `tests/Darkraise.Win32UI.Tests/ModelViewTests.cs` (the whole file, including `ModelViewShiftTests`), `tests/Darkraise.Win32UI.Tests/ModelOrbitTests.cs` and `tests/Darkraise.Core.Tests/Models/Rendering/QualityTests.cs`. I also confirmed that `ModeTests` and `GridTests` exist, along with the named `Normals_…` and `UvChecker_…` tests.
- Missing evidence: neither `.dforge/ui-ux/model-view/1280x800/manifest.tsv` nor `.dforge/ui-ux/model-view/800x600/manifest.tsv` exists. Those directories hold only the 44 PNGs, 11 states x 2 sizes x 2 themes.

## Every Item Has Evidence: 11

Most UI and UX rows cite screenshots or tests that exist and show the item. Several cited items, or parts of them, have no evidence I could open:
- OP-1 and OP-2 cite only the two `manifest.tsv` files, and neither exists. The PNG set happens to cover the promised states, sizes and themes, but the row's own evidence cannot be opened.
- UX-2's "Shift with an arrow key pans by a tenth of the view" is "read from the code". No test drives it. `ModelViewTests` only checks the arrow keys without Shift.
- UX-4's `0` reset key has no test. `FrameAndReset_…` drives `Home` and `F` only, but the row says pass without qualification.
- UI-7's token claim rests partly on reading the code. The test `TheModeGridAndBackground_ReachTheRenderer` does prove that the default background is `SurfaceSunken` and that the wire colour adapts to the background. No test or capture checks that the empty or failure text uses a token colour. The captures look consistent with muted text for the empty state.
- UI-6 is proven by a test only (`KeyboardFocus_ShowsTheFocusRing`), which sets `IsFocusVisible` directly. That is acceptable for the ring itself.

No row is marked unverifiable, so no `**Accepted by:**` lines apply.

## Built Matches Promised: 16

- UI-1: the model fills the canvas over the sunken surface in both themes, and nothing is drawn outside it.
- UI-2: all six modes are present.
  - Wireframe shows the background between hidden-line-removed edges, and the cube shows its quad diagonals.
  - Wire on shaded draws dark wires over shaded surfaces in light.
  - Normals colours the cube faces distinctly, and the bare triangle reads as about (128,128,255).
  - UV checker shows tinted checker cells, unlit.
  - Unlit draws flat colours.
- UI-3: the floor grid fades with distance, the X axis is a red line and the Z axis a blue one, the grid is hidden behind the models, and no-grid removes both the grid and the gizmo.
- UI-4: the gizmo sits in the bottom-left with X red, Y green and Z blue, and the test confirms it turns with the camera and can be hidden.
- UI-5: the empty state shows "Select a model to view." centred and muted. The failed state shows the reason ("The scene draws more than 1000 triangles."). Neither shows a grid or gizmo.
- Custom background: the Light background shows on the dark theme.

Minor observations, none of them contract breaks:
- At 1280x800 the Output dock covers the canvas's lower edge.
- At 800x600 the page is scrolled so that the mode selector is off-screen, and the narrow column makes the shaded wire read as a texture. The report already notes the second point.
- The failed reason is drawn in foreground colour, not muted. The contract does not specify a style for the failed text.

## Every State Is Shown: 12

Every row of the state matrix has a capture at both sizes and both themes, except the two below:
- Preparing has only a test (`WhileTheModelIsPrepared_TheViewSaysSo`).
- The 2,000,000-triangle model in motion is covered only by `QualityTests` together with `InMotion_…` with the rule substituted. I confirmed that `ModelView.cs` uses `RenderQuality.For` when no test override is set.

There are gaps:
- The keyboard-only walk is not evidenced. The report says "No live walk". No test shows the view taking focus by keyboard (Tab), and key handling is driven only through `OnKeyDown`.
- Shift with an arrow key and the `0` key have no test.
- The focus ring is shown only by a test that forces `IsFocusVisible`, with no capture.

The data states are well covered. The interaction and keyboard path is only partly covered.

## Deviations Are Cited: 16

The report marks no row as a deviation. I found no difference from the contract that needed a citation. The demo's "Too large" failure comes from a demo-imposed limit, which is a legitimate way to produce the failed state. The failed text's colour is unspecified by the contract. Score is not higher only because the UX-2 and UX-4 sub-promises are marked pass without the qualification that they were not tested.

## Disputed items

- OP-1: the cited evidence `.dforge/ui-ux/model-view/1280x800/manifest.tsv` does not exist. Only the PNGs are present.
- OP-2: the cited evidence `.dforge/ui-ux/model-view/800x600/manifest.tsv` does not exist. Only the PNGs are present.
- UX-2: Shift with an arrow key panning by a tenth of the view has no test or capture. The report's only evidence is "read from the code", yet the row is marked pass.
- UX-4: the `0` reset key has no test. Only `Home`, `F` and a double click are driven, yet the row is marked pass without qualification.

## Fixes needed

1. Write the two `manifest.tsv` files, or re-cite OP-1 and OP-2 to the PNG set.
2. Add a test for Shift with an arrow key panning by a tenth of the view, and extend `FrameAndReset_…` (or add a case) to cover the `0` key.
3. Evidence the keyboard-only walk. Either add a test that the view is a tab stop and responds to keys once focused, or record a live walk with `tools/drive.ps1`.

Verdict: fix b6e4e8c976f35d13
