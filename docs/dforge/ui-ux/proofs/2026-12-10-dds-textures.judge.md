## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 11 / fidelity 14 / states 10 / deviations 9

## What was read

- Criteria: dforge 5.10.0 `criteria/ui-ux-proof.md`.
- Contract: the report's own "## UI/UX contract" (UI-1..UI-4, UX-1..UX-6, OP-1..OP-3), its Decisions, and `docs/dforge/ui-ux/profile.md`.
- Screenshots opened: `1280x800-dark/{dds-cube,dds-volume,dds-single,dds-failed,inspect-zoomed}.png`, `1280x800-light/{dds-mips,dds-cube}.png`, `800x600-dark/{dds-mips,dds-volume}.png`, `800x600-light/{dds-cube,dds-single,dds-failed}.png` (all under `.dforge/ui-ux/app-shell/`). All 20 `dds-*` boards exist.
- Tests read: `darkraise-asset-viewer/tests/DarkraiseAssetViewer.Tests/TextureTests.cs` (all 10 cited tests are there). The board script is `darkraise-asset-viewer/scripts/boards.ps1`, lines 76-80.
- I did not run the tests. The "154 passed" claim is unverified.

## Per-criterion notes

### Every Item Has Evidence (11)
- UI-1, UI-2, UI-3 and UX-4 have screenshots and tests that show them. The facts rows match the test `TheFacts_DescribeTheTexture_InPlaceOfFrames` exactly, and the 1280 volume board shows the Depth fact.
- UX-5 cites only `dds-cube.png`, which shows no focus, no Tab order and no tooltip. The note says "read from the code; not walked by keyboard". Code reading is not evidence under the criteria, and the row has no `**Accepted by:**` line.
- UX-3 cites `inspect-zoomed.png`, which is a capture from before this feature: the tree has 18 assets and no `textures` folder. It cannot show the row hiding after a DDS file. The cited test `AnImageThatIsNotDds_HasNoTexture_AndExportsTheFrameShown` loads a DDS file and sets `Texture = null` by hand, so it tests `SourceFrame`, not a non-DDS file. Nothing shows the pickers resetting when another file is chosen.
- UX-2: the export names and `SourceFrame` are tested. Copy, the menu and Ctrl+S entry points, and Slice sprite sheet acting on the shown sub-image have no test or capture.

### Built Matches Promised (14)
- The texture row, labels ("Mip", "Face", "Item", "Slice"), mip labels ("4 · 1 × 1", "0 · 8 × 4"), face labels with a true minus ("−Y"), the facts order, "DDS · <format>", and the absent Frames row all match UI-1 and UI-2. Dark and light both use the theme's surfaces and accent.
- At 800x600 the row wraps to one pair per line, as UI-1 and UI-4 ask. `BC7_UNORM` wraps after the underscore instead of being cut.
- Two differences: no cube array with mips is shown, so the promised Mip + Face + Item row never appears (see Disputed). The report itself says a mip label longer than four cells is cut inside its picker at 800x600, which breaks UI-4's "keep their width and wrap rather than cut".

### Every State Is Shown (10)
- These states are shown at both sizes and themes: DDS with mips, volume, single BC7, not decodable, and smaller mip chosen (its size is in the strip).
- "cube array with mips" is not shown. The sample `dx10-cube-array.dds` has one mip (Mips 1), so the Mip picker is absent.
- The worst case "the row at 800x600 with all three pickers" is not shown. The widest row captured has two pickers.
- "That mip fitted" (UX-1 and the matrix row "smaller mip chosen") is not shown. `boards.ps1` forces the zoom (`zoom=64`, `zoom=32`, `zoom=16`), so the 6400%, 3200% and 1600% in the captures come from the board, not from a refit.
- Nothing evidences the keyboard walk, focus, the tooltips (UX-5), or the reset on another file (UX-3).

### Deviations Are Cited (9)
- No row is marked deviation. Three differences are marked pass without a user answer or a profile decision:
  1. the cube state has no Mip picker;
  2. the worst case is reinterpreted as a "three-picker row" that no capture shows;
  3. mip labels are cut inside the picker at 800x600 (UI-4).
- "No live walk (owner rule: no visible app run without asking)" names a rule, but no user acceptance is quoted for UX-5.

## Disputed items

- UX-6: the state matrix row "cube array with mips: Mip, Face and Item pickers" is not shown. `dds-cube.png` (all four boards) shows a one-mip cube array with Face and Item only. The worst case "the row at 800x600 with all three pickers" appears in no capture: `800x600-light/dds-cube.png` has two pickers and `800x600-dark/dds-volume.png` has two.
- UX-6: "smaller mip chosen: that mip fitted". The board forces `zoom=64` (`boards.ps1` line 76), so `dds-mips.png` shows a set zoom, not a fit.
- UX-1: "shows that sub-image fitted" is unproven for the same reason: every DDS board passes an explicit `zoom=`. "The other pickers keep their values" has no capture or test. `Resolve_...` covers only the slice clamp and the nearest-place rule.
- UX-5: no keyboard walk, focus capture, Tab-order test or tooltip test exists. The cited `1280x800-dark/dds-cube.png` shows none of these.
- UX-3: `1280x800-dark/inspect-zoomed.png` is a capture from before the feature (18 assets, no textures folder). `AnImageThatIsNotDds_HasNoTexture_...` sets `Texture = null` on a DDS load and never loads a non-DDS file. Nothing shows the pickers resetting on another file.
- UI-4: the report admits a mip label longer than four cells is cut inside its picker at 800x600. The contract says "wrap rather than cut". This is marked pass with no cited decision.
- UX-2: Copy, menu and Ctrl+S export, and Slice sprite sheet have no test or capture. Only the export name and `SourceFrame` are tested.

## To ship

1. Add a DDS sample that is a cube array with mips, and capture it at 800x600 so the row shows all three pickers.
2. Capture one board that chooses a smaller mip without `zoom=`, to show the refit.
3. Add a test for the reset on another file and the row hiding for a real non-DDS file.
4. Add a test, or an owner acceptance, for UX-5's Tab order and tooltips.
5. Get the cut mip label (UI-4) accepted by the owner, or fix it.

Verdict: fix b6e4e8c976f35d13
