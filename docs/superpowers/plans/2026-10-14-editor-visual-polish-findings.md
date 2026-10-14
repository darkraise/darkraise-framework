# Editor visual polish — planning findings (input to the plan)

Gathered 2026-10-14 while drafting the plan for
`docs/superpowers/specs/2026-10-14-editor-visual-polish-design.md`. The plan file
(`docs/superpowers/plans/2026-10-14-editor-visual-polish.md`) is NOT written yet. Everything below was read from the
code or measured on this machine at `67e4dead`; the next session writes the plan from it without re-exploring.

Execution context: sequential (spec). No external executor (codex gate `lane=false`, plugin not enabled).

## Measured (scratch test, Release, editor suite, 2026-10-14; test file deleted afterwards)

- Spacing tokens: Xs 4, Sm 7, Md 10, Lg 14. `OptionsStrip` uses `Gap = StackGap.Lg`, padding Md left and right; groups
  (`AddLabelled`/`AddSlider`) use `StackGap.Sm` between label and control.
- Options strip desired widths (with a document, fonts and gradient editor): Type 1248, Clone 1191, PaintBucket 948,
  Eraser 933, Brush 931, Wand 920, Gradient 809, HealingBrush 715, Crop 695, Pencil 682, SpotHeal 632, Marquee ≤479,
  Move 187, Shapes 97 (chip only), Eyedropper/Hand/Zoom 20 (padding only, no chip).
- Switcher: `SegmentedControl` "Layers|Develop" at FontSize.Sm = 122 wide, group padding Lg 14 → 136. Band 1196 →
  room for options ≈ 1060. Type must lose ≥ ~180 px, Clone ≥ ~121.
- Type children: chip 49, Font 141, Weight 154, Style 142, Size 93, Colour 106, Align 145, Leading 112, Tracking 114,
  4 dividers; 12 gaps.
- Text widths at FontSizeMd: "24.0 pt" 36.4, "100%" 29.2, "20 px" 28.8, "−180.0°" 41.2, "300 PPI" 39.3.
- TextBox inner padding = SpacingSm+1 = 8 per side plus 1 px border → a ValueField needs width ≥ text + 18:
  56 is the minimum for "24.0 pt" (52 clips).
- ComboBox text room ≈ width − 36 (chevron 16 + 2 + padding 7 each side): 92 is the minimum that shows "Semibold".
- Adjustments buttons desired: "Brightness/Contrast" 132, "Hue/Saturation" 107, "Curves" 58 — all fit a 220 px column
  in a WrapPanel.

### D5 decision (proposed, owner has not seen it)

`StripSliderWidth = 72` (was 110), new `StripFieldWidth = 56` (was `ValueField.DefaultWidth` 64), new
`StripChoiceWidth = 92` (was 110 in `AddChoice`), strip gap `StackGap.Sm` (was Lg), group label gap `StackGap.Xs`
(was Sm). Computed Type saving ≈ 204 px (≈ 26 px slack), Clone ≈ 230. `TransformFieldWidth` 84 stays (−180.0°).
If the D5 test still fails for a tool, the implementer stops and reports rather than inventing further cuts.

## Settled design points

- **§4 step one (D4) is predictable:** the Develop panel sits in `DockPane` (`Surface = Sidebar`, rung 1;
  `DockPane.cs:32`); no editor control declares a surface. Dark derives Sunken = lerp(bg, black, .35) and
  Sidebar = lerp(bg, black, .18); light Sunken = lerp(bg, Surface1, .75), Sidebar = lerp(bg, Surface1, .40) — close in
  both themes, matching D4. Step-one test: `PanelRegionView.Build()`, `DevelopPanelView.Attach(region.DevelopHost, …)`,
  first `PanelSlider`'s `HostSurface == SurfaceLevel.Sidebar`; record the contrast in the ledger.
- **Slider fix:** add `internal static bool IsAboveBaseRung(this SurfaceLevel host) => Rung(host) >= 1;` to
  `SurfaceStepping`; `Slider.cs:492` and `:541` paint `HostSurface.IsAboveBaseRung() ? Tokens.HoverStepFor(HostSurface)
  : Tokens.SurfaceSunken`. Existing pins `SliderRebuildTests.Horizontal_Rail_UsesSurfaceSunken`/`Vertical_…` use a
  parentless slider (Base, rung 0) and stay green. Test: slider inside `new Panel { Surface = level }`, track =
  `RecordingDrawingContext.Rects` op "FillRoundedRect", host colour = `panel.GetPaintedBackground()`.
  `AngleSlider`'s ring (also SurfaceSunken) is out of scope.
- **D8:** on a `ViewMode` change rebuild ONLY the options strip, not the switcher: the switcher's click synchronously
  sets ViewMode (`DevelopCommandRegistrar.cs:106`), and `ContainerControl.Remove` disposes the removed tree, so a full
  rebuild would dispose the clicked control mid-handler. Root keeps `_watched` (active `EditorDocument`), re-pointed on
  `Documents.ActiveChanged`, unsubscribed in `Detach`; `RebuildOptions()` removes/re-adds the `OptionsStrip` (still
  last child for `LastChildFill`). In Develop: no chip, no modes, no options. `BuildViewSwitcher` unchanged. Effect:
  darkfoto's `InDevelopTheBandOffersResetAndEditInEditor` (holds button refs across the change) keeps passing.
- **J1:** chip for every rail tool (gesture strips still none); divider after the chip only when something follows;
  fixed Auto-Select keeps the chip, drops the check box. Four empty-strip asserts to rewrite in
  `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs` lines 44, 215, 402, 510 → chip-only helper
  (`OptionsOf(bar).Children` single, `Name == ToolChipName`).
- **Bar test harness:** `new FakeEditorDocuments()`, `docs.Add(new EditorDocument(new FakeDocumentSurface(), "a",
  post: a => a()))`, `ToolOptionsBarView.Build(manager, viewSwitch: new DocumentViewSwitch(docs, _ => { }))`;
  `doc.ViewMode` is publicly settable. Headless arrange does NOT recurse (`ArrangeOverride` recurses only for visual
  nodes): arrange each level with `c.Layout!.Arrange(c.Children, new Rectangle(0,0,w,h), c.Padding)` — the
  `ArrangeNested` helper in `ImageSizeDialogTests` is the pattern.
- **J3:** `GradientSwatchButton` paints via `GradientPreview.SampleAt(model.BuildSpec(), t)` like
  `GradientStopStrip.OnPaintContent`; seed is `gradient.Authored ?? new GradientStopModel(fg, bg)` — the bar has no
  tool colours, so the swatch needs the seed or a default black→white.
- **D3:** `ColorPicker` (Win32UI) uses `Disabled` (not `Enabled`), cascades to its hex TextBox; `Value` setter no-ops
  on equal values (sync loop safe); children are built lazily on first measure. Keep `ShowHexInput` on in dialogs.
  Names: `extensionColor`, `backgroundColor`, `stopColor`. `GradientStopStrip` is internal and already has a private
  `Select(GradientStopId?, bool alpha)`; add public `Select(GradientStopId id)` selecting a colour stop.
- **J4:** row = DockPanel { AngleSlider { Compact = true } docked left, then a
  `Panel { Layout = new StackLayout(Vertical) { Justify = Center }, Padding left SpacingSm }` holding the ValueField }
  (Field.Trailing would stretch the field to 48 px tall). AngleSlider normalises to [0,360); guard the echo so a
  typed −45 is not rewritten to 315.
- **I4/I3:** `FormLayout.Pair` gets `Name = FormLayout.PairName` so test 12 can exempt it; "inputs" = NumberInput,
  TextBox, ComboBox, ColorPicker, AngleSlider (do not descend into ColorPicker). Export As preset row becomes a
  DockPanel (Save/Delete in an Inline docked right, TextBox fills) to drop `Width = 160`. Fixed widths outside Pair to
  remove: Image Size `ppi` 96, New Document `ppi` 96. Swaps to ValueField: Fill opacity, Rotate angle, Gradient
  position/midpoint/alpha, Export resize value (Percent vs Pixels by mode) and JPEG/WebP quality (Plain).
  `CanvasFocus.ReturnFrom` stops at a ModalDialog, so ValueField is safe in dialogs.
- **Spelling (I1):** also `ColorPanelView.cs:199-200` tooltips ("Swap colours (X)", "Default colours (D)") and the
  csproj `<Description>`; README prose keeps "colour" (documentation, not UI) — record as an assumption.
- **Sweep tests (11, 12):** `EditorTestHost.AddWorkspace()` exposes `workspace.Options` (bar) and `workspace.Panels`;
  dialogs via `ImageSizeDialog.ShowAsync(window, vm, new FakeLayerEditPort(), _ => {})`, `CanvasSizeDialog.ShowAsync`,
  `FillDialog.AskAsync(window, true, false)`, `RotateArbitraryDialog.AskAsync(window)`,
  `ExportAsDialog.ShowAsync(window, new ExportAsViewModel(new FakeExportPort(), canvasPixels: 1_000_000,
  delay: (_, _) => Task.CompletedTask), (_, _) => Task.FromResult<string?>(null), _ => {})`,
  `NewDocumentDialog.ShowAsync(window, new NewDocumentViewModel(null, null))`, `GradientEditorDialog.EditAsync`,
  `TextPromptDialog.ShowAsync(window, vm)`; dialog = `window.Children[^1]`. String sources: `Field.Label`,
  `Label.Text`, `CheckBox.Text`, `Button.Text`, `ComboBox.Items`, `SegmentedControl.Items`.
- **Analyzer gotcha:** the editor test project fails the build on CA1305 (culture-sensitive interpolation) — every
  `StringBuilder.AppendLine($"…")`/format call in a test needs `CultureInfo.InvariantCulture`.

## Tests that must be edited (not suppressed)

- Framework `NewDocumentDialogTests`: `ChoosingCustomBackgroundRevealsTheHexFieldAndCommitsTheColour`,
  `ARejectedHexCommitLeavesTheColourUnchangedAndRevertsTheBox`, `SwitchingBackToWhiteHidesTheHexFieldAndRestoresTheKind`
  (drive `backgroundHex`) → the picker.
- darkfoto `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs:497` (`extensionColorHex`, and `width`/`height`
  found as NumberInput — ValueField still is one) → set the picker's Value.
- darkfoto `tests/Darkfoto.GuiVerify/Checks/CanvasSizeDialogCheck.cs:399` `Require<TextBox>("extensionColorHex")` →
  `Require<ColorPicker>("extensionColor")` then its descendant TextBox; the Enabled and "#00ffff" read-backs still hold.
- darkfoto `ToolOptionsBarViewTests` / `DevelopCommandTests`: re-run; edit only what J1 changes.

## Draft task shape (sequential, spec §11)

1. Slider track on its host surface + step-one confirmation test + ModalDialog remarks (Win32UI).
2. Dialog body hug (D2, four dialogs) and Canvas Size / New Document colour pickers (D3).
3. Gradient Editor: `GradientStopStrip.Select`, colour picker, Apply-to-stop below the fields (D3, J3 part 2).
4. Rotate Canvas AngleSlider pairing (J4).
5. Strip: chip always (J1) and Develop-mode options rebuild (D8).
6. Strip: compact sizing constants (D5) and Shapes strip (D6).
7. Strip: `GradientSwatchButton` (J3 part 1).
8. Panels: Adjustments wrap (D1), panel inset (D7), Layers gap (I6), empty states (I5).
9. `ValueField` fill option, `FormLayout.PairName`, the dialog swaps, spelling and units, sweep tests 11–12 (§6).
10. darkfoto edits, full capture pass at 1800×1300 dark+light and the Slider page, acceptance list, changelog.
