## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 13 / fidelity 13 / states 11 / deviations 9

## What was read

- Criteria: ui-ux-proof.md (dforge 5.10.0).
- Contract: the report's own Delta (UI-1..3, UX-1..4, OP-1) plus docs/dforge/ui-ux/profile.md.
- Report: docs/dforge/ui-ux/proofs/2026-12-11-unity-sprites.md.
- Screenshots opened: 1280x800-dark unity-sprites-overlay, unity-sprites-drill, unity-sprites-unreadable, unity-sprites-back; 1280x800-light unity-sprite-single, unity-sprites-overlay; 800x600-dark unity-sprites-drill; 800x600-light unity-sprites-hidden. All 24 board captures the report names exist on disk.
- Tests read: ShellKeysTests.cs, SpriteCommandsTests.cs, SpriteSheetsTests.cs (app repo). I found every cited test name, in the framework's tests (UnitySpritesTests, ImageInspectorTests, AssetPreviewTests) or the app's tests. Two names the report gives as framework tests are app tests: Guides_PlaceThePivotInTheSheetsPixels_AndCarryTheBorder and Summary_CountsTheSpritesAndTheirMode... are in SpriteSheetsTests. I grepped ShellView.cs and ShellView.Sprites.cs for the key, activation and EnsureVisible wiring.

## Per item

- UI-1: The dark overlay capture shows sprites 0, 1 and 2 numbered, each with a cyan rectangle and a pivot ring. The fourth sprite, which has a border, has its nine-slice lines, but its number "3" is covered by the border lines and cannot be read. The light single capture shows the pivot ring and border lines over the whole texture. The Guides tests cover the ring, the halo and the border lines inside the bounds. The report's note admits the hidden number and still marks the row pass.
- UI-2: The drill captures at 1280x800 and 800x600 show the "Sprites of unity-hero-sheet.png" header with a back arrow, cropped thumbnails named hero_idle, hero_walk, spike and button, and the selected sprite inspected alone at 64 x 64 with its own pivot and border. This matches the contract. The status bar still reads "1 of 44 assets" while the sprites are listed. The contract makes no promise about the status bar, so I note this but do not dispute it.
- UI-3: The overlay capture shows "Sprites 4 (Multiple)" after Frames. The unreadable capture shows "Unreadable .meta: Sprite 1 could not be read." The drill capture shows the sprite's facts: Kind Sprite, Sheet, Rect "64, 64 · 64 × 64" (top-down, which is correct for the bottom-right sprite), Pivot and Border. The "outside the texture" wording is proven by Summary_... At 800x600 the Border row is clipped at the fold, and a scrollbar is visible.
- UX-1: The back capture shows the sheet selected and in view among five assets, but the report says the captures open and close through the view model. Nothing I read evidences the keys: Enter or double click to open, Backspace, Alt+Left, or the header arrow. The cited EachShortcut_GivesItsCommand_WhereverTheFocusIs has no sprite command in its table. ChangingTheFilter_GoesBackFromTheSprites proves the filter path. The report itself names an open defect: opening the sprites does not move the focus. It still marks the row pass.
- UX-2: The 800x600 light hidden capture shows the guides toggle off and the texture with no overlay. The unreadable capture shows no toggle. SettingGuides_Repaints_AndRejectsNull covers the repaint. Proven.
- UX-3: ExportSprites_WritesEachChosenSpriteUnderItsName, ExportSprites_OverAnExistingFile_ThatIsNotReplaced_WritesNothing (the question is asked, the file is left unchanged and nothing is written) and FileNames_... (`_` for invalid characters, repeats numbered in any case) prove it. Proven.
- UX-4: The unreadable capture shows the reason and no toggle. Tests cover a texture without a `.meta`, with another importer, or not of the Sprite type, and a texture that is not a sprite getting no Sprites row. "Does not open" is proven for a Single sprite (OpenSprites_OfASingleSprite_ListsNothing_AndSaysSo) and for a Multiple sheet with no sprites (OnlyAMultipleSheetWithSprites_Opens). Proven.
- OP-1: SpriteCounts_... and Read_... cover the reading side. The off-thread placement rests on the report's reading of the code and is not measured. I accept it as weak but adequate.

## Disputed items

- UI-1: The contract promises each Multiple sprite numbered in file order. In unity-sprites-overlay.png (both themes), sprite 3's number is hidden under its border lines and cannot be read. The row is marked pass, not deviation, and cites no decision.
- UX-1: No evidence shows the keyboard path (Enter or double click to open, Backspace, Alt+Left, the header arrow). The captures drive the view model, and the cited shortcut test contains no sprite command. The report also records that opening does not move the focus (an open item). The row is marked pass.

## Criteria notes

- Coverage (13): Every item has a row, and every cited file exists. UX-1's evidence does not show the interaction it claims.
- Fidelity (13): The components, copy and tokens match the delta in every capture I opened. The illegible number on bordered sprites is a visible gap in UI-1.
- States (11): Each board state is captured at both sizes and both themes. Still missing: a keyboard-only walk through the drill-in and back, focus on opening, the worst-case 240-sprite sheet (the report gives only a local read, with no capture or test), and a loading state for the sprite thumbnails.
- Deviations (9): Two differences the report itself found, the hidden sprite number and the focus not moving on opening, are marked pass and cite no owner answer, profile decision or accessibility need. The status-bar count during drill-in is also left uncited, though the contract does not cover it.

Verdict: fix b6e4e8c976f35d13
