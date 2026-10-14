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

## Session 2 (2026-10-14): plan decisions — supersede the draft shape above; write the plan from these

All code was read at `c84404dc`; the plan was NOT written (budget). Write it directly from this section.

### Header decisions
- Execution: `subagent — claude --model sonnet --effort high`, because repo CLAUDE.md says plans run subagent-driven
  (/next-phase). No task is heavy (max total 4), so plan-lint warns on the majority rule: explain it in Assumptions.
  Parallelism: sequential (spec). Codex gate `lane=false` (plugin-not-enabled): no Executor lines. Review cap 2.
- Register: row 6 → `planned --assigned docs/superpowers/plans/2026-10-14-editor-visual-polish.md`; row 8 →
  `deferred --note "spec section 9: out of scope of the visual polish pass"`. Tasks cite `**Items:** 6`.
- Global constraints to state: editor test files that use the Win32UI colour declare
  `using Color = Darkraise.Win32UI.Graphics.Color;` INSIDE the namespace (`Darkraise.Imaging.Color` is a namespace
  and wins otherwise). CA1305 in tests. `csharpier format <files>`. Dialog tests open on `new Window()`, never shown.

### Contracts (cross-task)
- `ValueField(ValueFormat format, bool fill = false)`; `fill` leaves Width unset (Task 2 → 5, 6, 13).
- `FormLayout.PairName = "form-pair"`, set as the Pair Inline's Name (Task 2 → 13).
- `tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs` (Task 3 → 6, 13, 14): internal static
  `Names`, `ModalDialog Open(Window w, string name)`, `IEnumerable<Control> Descendants(Control root)`. Openers:
  Image Size (`new ImageSizeViewModel(800, 600, 72)`, `new FakeLayerEditPort()`), Canvas Size
  (`new CanvasSizeViewModel(800, 600)`), Export As (`new ExportAsViewModel(new FakeExportPort(), 1_000_000,
  delay: (_, _) => Task.CompletedTask)`, pickPath returning null), New Document (`new NewDocumentViewModel(null, null)`),
  Fill (`FillDialog.AskAsync(w, true, false, ct)`), Rotate Canvas (`RotateArbitraryDialog.AskAsync(w, ct)`), Gradient
  Editor (`EditAsync(w, new GradientStopModel(red, blue), ct)`), Text Prompt (`TextPromptDialog.ShowAsync(w, new
  TextPromptDialogViewModel("Save Preset", "Name", "", _ => null))`). Open returns
  `Assert.IsAssignableFrom<ModalDialog>(w.Children[^1])` (three dialogs use a private ModalDialog subclass).
- Picker names `extensionColor` (Canvas Size, consumed by darkfoto Task 15), `backgroundColor` (New Document),
  `stopColor` (Gradient Editor). `GradientStopStrip.Select(GradientStopId id)` public.
- `tests/.../Dialogs/EditorSurfaceConsistencyTests.cs`: created by Task 13 (test 12), extended by Task 14 (test 11).

### Tasks (16, sequential); score = files-spec-coupling-risk → implementer
1. Slider track on its host surface (D4) + ModalDialog remarks. 2-0-0-2=4 sonnet-medium. Step one: editor test
   `Panels/DevelopPanelSurfaceTests` builds `PanelRegionView.Build()`, attaches Develop to `region.DevelopHost`
   (pattern of `DevelopPanelCropSectionTests.Attach`), asserts the first `Slider` descendant's
   `HostSurface == SurfaceLevel.Sidebar` (DockPane sets Surface = Sidebar); record the ruling in the ledger. Fix:
   internal `SurfaceStepping.IsAboveBaseRung(this SurfaceLevel) => Rung(host) >= 1`; Slider.cs:492 and :541 use a
   private `TrackColor => HostSurface.IsAboveBaseRung() ? Tokens.HoverStepFor(HostSurface) : Tokens.SurfaceSunken`;
   Slider.cs:897 comment "against SurfaceSunken" → "against the track". Win32UI tests in `SliderRebuildTests`: Theory over
   Surface1, Raised, Sunken, Sidebar, Overlay, Surface2, Surface3 with the slider inside `new Panel { Surface = level }`:
   rail ("FillRoundedRect") ≠ `panel.GetPaintedBackground()` and == `HoverStepFor(level)`; Theory over Base, Background,
   Header, None → `SurfaceSunken`. ModalDialog.cs:56-58 and :875 gain one sentence each naming `ScrollViewer.HugContent`.
2. ValueField `fill` + `FormLayout.PairName`. 1-0-2-0=3 sonnet-medium. Tests in ValueFieldTests (fill →
   `!HasExplicitWidth`; default → `Width == DefaultWidth`) and FormLayoutTests (Pair's Name).
3. Dialog bodies hug (D2) + DialogFixtures. 1-0-2-1=4 sonnet-medium. `new ScrollViewer { HugContent = true }` in the
   Image Size, Canvas Size, Export As and New Document views; rewrite their viewport comments. New `DialogBodyTests`
   ([Collection("ThemeManager")]): the four have HugContent; Image Size `Content.Measure(new Size(440, 1000)).Height < 1000`.
4. Canvas Size + New Document pickers (D3). 2-0-0-1=3 sonnet-medium. Canvas: `ColorPicker { Name = "extensionColor" }`;
   SyncFields always sets Value from `vm.ExtensionColor` (VM default white) and `Disabled = !vm.FillExtension`;
   ValueChanged writes `new ColorRgba(c.R, c.G, c.B, 255)`; delete CommitExtensionColorHex and its unsubscribes.
   New Doc: `ColorPicker { Name = "backgroundColor", Value = white }`; Disabled unless kind is Color, Value from
   DecomposeBackgroundColor when it is; ValueChanged commits only while kind is Color; delete CommitBackgroundHex; fix
   DecomposeBackgroundColor's doc. Tests: rewrite the three NewDocumentDialogTests hex tests (custom enables and commits
   #3366cc; Custom starts white; back to White disables), delete unused RaiseSubmitted; add a CanvasSizeDialogTests test
   (0x102030 shown, disabled until `fillExtension` ticked, picker write reaches vm).
5. Gradient Editor (D3, J3 part 2). 1-0-1-1=3 sonnet-medium. Strip: public `Select(GradientStopId id)` → private
   `Select(id, alpha: false)` + Invalidate. Dialog: position, midpoint, alpha → `ValueField(ValueFormat.Percent, fill:
   true) { ShowStepper = true }` (ranges 0-100, 1-99, 0-100); colour → `ColorPicker { Name = "stopColor" }`; labels
   Position, Midpoint, Color, Opacity; ApplyFields reads the picker; delete TryParseHex (no other caller); "Apply to stop"
   in a right-justified horizontal Panel after the fields, footer Cancel and OK only; after subscribing,
   `strip.Select(working.Colors.Stops[0].Id)`. New `GradientEditorDialogTests` (red→blue: picker red, position 0;
   footer Cancel/OK only; pick green, Apply, OK → stop 0 green).
6. Rotate Canvas AngleSlider (J4). 1-0-1-1=3 sonnet-medium. `AngleSlider { Name = "angleDial", Compact = true }` docked
   left in `DockPanel { LastChildFill = true }`, then a `Panel { Layout = new StackLayout(Orientation.Vertical, 0) {
   Justify = StackJustify.Center }, Padding = (SpacingSm, 0, 0, 0) }` holding `ValueField(ValueFormat.Degrees, fill:
   true) { Name = "angle", ShowStepper = true }`; label "Angle". Field → dial inside a try/finally guard so a typed −45
   stays −45 (dial normalises to 315). New `RotateArbitraryDialogTests` (dial 90 → field 90; field −45 → dial 315,
   field −45; OK returns −45).
7. Strip: chip always (J1) + Develop rebuild (D8). 1-0-0-2=3 sonnet-medium. Root watches the active EditorDocument
   (re-pointed in a new OnDocumentsActiveChanged, dropped in Detach); a ViewMode change calls `RebuildOptions()`, which
   replaces only the child named OptionsStripName (never the switcher: its click sets ViewMode synchronously and Remove
   disposes). `BuildOptions(workspace)` returns an empty strip in Develop; otherwise a chip for every rail tool (none for
   a gesture), fixed Auto-Select → chip only, divider via `options.Insert(1, NewSeparator())` only when something
   follows. Always add the strip; rewrite the band remarks. Tests: the four empty asserts (ToolOptionsBarViewTests ~44,
   ~215, ~402, ~510) → chip-only helper; every ToolId starts with the chip; fixed Auto-Select via `new ToolManager(...,
   selection: new ToolSelection(EditorFeatures.None))` → chip only; Develop → empty strip and visible Edit in Editor,
   back to Layers → chip and 3 sliders (Brush); a second active document stops the first's ViewMode from rebuilding.
   darkfoto's ToolOptionsBarViewTests and DevelopCommandTests were read: neither breaks.
8. Strip: Shapes (D6). 1-0-0-0=1 sonnet-low. Arm before the default; SegmentedControl "Shape" over Rectangle, Ellipse,
   Line; `AddSwitchedColor` helper (CheckBox + ColorPicker{ShowTrigger, ShowAlpha, ShowHexInput=false}) for Fill and
   Stroke; "Stroke width" `new ValueFormat("px", 1)` within Min/MaxStrokeWidth; "Corner radius" Pixels up to
   MaxCornerRadius, its group (`radius.Parent`) Visible only while SupportsCornerRadius. Rewrite the VM's "offered for
   every kind" paragraph. Tests: two-way binding; radius hidden for Line.
9. Strip: GradientSwatchButton (J3 part 1). 1-0-0-1=2 sonnet-low. New internal Control in `Controls/`: Name
   "edit-gradient", Width 72, Height `ControlHeightSm`, paints 1-px columns of `GradientPreview.SampleAt(
   gradient.BuildSpec(black, white), t)` plus a Border frame (protected override, CS0507), `PaintForTest`. Replaces
   "Gradient..." (label stays "Stops"), tooltip "Edit gradient", Invalidate on Authored; add to MeasureStripHeight's
   probe. Test with the Testing `RecordingDrawingContext.Fills`: ends black/white by default, red/blue when authored.
10. Strip: compact sizing (D5). 1-0-0-1=2 sonnet-low. Strip gap Lg→Sm; label groups Sm→Xs; StripSliderWidth 72;
   StripFieldWidth 56; StripChoiceWidth 92; TransformFieldWidth 84 stays. Test: bar with `FakeFontCatalog("Arial",
   "Consolas", "Segoe UI")`, `editGradient: _ => { }`, a document; per ToolId arrange root at 1196 and the strip's own
   layout; every strip child's `options.X + Bounds.Right <= switcher.X`. A failure is reported, not cut further. The
   owner has not seen these constants: say so in the plan summary.
11. Panels: Adjustments WrapPanel (D1) + inset (D7). 2-0-0-1=3 sonnet-medium. WrapPanel HSpacing/VSpacing SpacingSm,
   no FullWidth, ButtonsForTest reads it; `groups.Padding = new Padding(SpacingSm, 0, 0, 0)`. Tests: buttons fit 220;
   pane arranged at 280 → scroll.X ≥ grip.Right and visible groups X ≥ SpacingSm.
12. Panels: Layers gap (I6) + empty states (I5). 2-0-0-1=3 sonnet-medium. `opacityRow.Padding = (SpacingSm, 0, 0, 0)`;
   Properties label Muted (extend WithNothingSelectedItSaysSo); Develop muted "No presets yet." label named
   "PresetEmpty", RefreshPresets toggles list and label. Tests in LayersPanelStripTests and DevelopPanelViewPresetsTests.
13. Dialog number fields and widths (I2, I3, I4). 1-0-1-2=4 sonnet-medium. Fill opacity → ValueField(Percent, fill),
   label "Opacity"; Image Size ppi fill, physical pair widths 80→96, pair steppers; New Doc ppi fill, pair steppers;
   Canvas pair steppers; Export resize value ValueField (format Percent or Pixels set in SyncResize), JPEG/WebP quality
   ValueField(Plain); Export preset row a DockPanel (buttons docked right, TextBox fills). Test 12 over DialogFixtures.
14. Spelling and units sweep (I1, I2). 1-0-1-0=2 sonnet-low. Export "Color", Type strip "Color", Fill items
   "Foreground color"/"Background color", ColorPanelView tooltips, csproj Description; README prose keeps "colour".
   No test asserts the old strings. Test 11 over every strip, `EditorTestHost.AddWorkspace().Panels.Groups` and every
   DialogFixtures dialog: no "colour" and no `\((?:%|px|pt|ppi|°|degrees?|rrggbb|in|cm)\)` (ignore case).
15. darkfoto (branch feat/editor-features). 1-0-1-1=3 sonnet-medium. DocumentCommandTests ~497 sets the
   `extensionColor` picker's Value; delete RaiseSubmitted if unused. GuiVerify CanvasSizeDialogCheck ~399 and
   SetFillExtension ~485-533: Require<ColorPicker>("extensionColor"), `picker.Disabled == !fill`, type into its first
   descendant TextBox, expect "#00ffff". Run `dotnet test --project tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj`
   then `dotnet build-server shutdown`; GuiVerify once in Release: `dotnet run -c Release --project
   tests/Darkfoto.GuiVerify`; report failures. Commit in darkfoto.
16. Capture pass, acceptance, changelog. 0-1-0-0=1 sonnet-low. Surfaces capture (68 PNGs, open all), `tools/capture.sh
   --mode dark,light Slider` (RangeDemos page), `tools/warnings.sh core|win32ui`, `tools/test.sh --project all`
   backgrounded, "colour" grep, CHANGELOG [Unreleased], register row 6 to done or verify.

## Session 3 (2026-10-14): additions found while drafting; the plan is still NOT written

Code was re-read at `df8381c8`. Everything in Session 2 held; these are new or corrected.

- **Missed darkfoto test (add to Task 15):** `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs:1749-1751`
  `RotateCanvasArbitrary_OkIssuesTheCommandWithTheTypedAngle` does `Assert.IsType<NumberInput>(content.Input)` on
  the Rotate dialog's Field. After J4 the Input is a DockPanel: find the field with the file's own
  `Descendants(ContainerControl)` helper (line 295): `.OfType<NumberInput>().Single(n => n.Name == "angle")`.
- darkfoto `DocumentCommandTests.cs:491-499`: replace the hex lines with
  `Find<ColorPicker>(content, p => p.Name == "extensionColor").Value = new Darkraise.Win32UI.Graphics.Color(0x10, 0x20, 0x30);`
  (fully qualified: the file imports `Darkraise.Imaging.Color`); delete `RaiseSubmitted` (lines 129-139, no other caller).
- darkfoto GuiVerify `CanvasSizeDialogCheck.cs`: `hex` is required at 399-403 and passed at 452 into
  `SetFillExtension(ctx, fillBox, TextBox hex, fill)` (486-533). The picker names no children: add a
  `FirstTextBox(Control)` walk; `DialogProbe.Find/Require` (Checks/DialogProbe.cs:172-198) only match by name.
- **Task 3 test-12 helper must not descend into inputs:** NumberInput holds a stepper with `Width = 28`
  (NumberInput.cs:38). Treat NumberInput, TextBox, ComboBox, ColorPicker, AngleSlider as leaves. Add to test 12:
  any NumberInput under a dialog Field that is not a ValueField fails (spec §6 rule 2). Also switch the Export As
  "Format" combo through every item and re-check, so the JPEG/WebP quality fields are covered.
- `TextPromptDialog.ShowAsync(Window owner, TextPromptDialogViewModel vm)` (TextPromptDialog.cs:90); that it adds
  the dialog as `window.Children[^1]` is unverified — test 12's Theory over every fixture verifies it.
- **Task 1:** `SurfaceStepping` is a public class, `Rung` private; add `internal static bool IsAboveBaseRung(this
  SurfaceLevel host) => Rung(host) >= 1;`. Slider rail paints at Slider.cs:492 and :541; the step-dot doc comment
  is at :896-897. Win32UI `RecordingDrawingContext.Rects` op names: rail "FillRoundedRect", fill
  "FillRoundedRectSides". `Panel.GetPaintedBackground()` maps each SurfaceLevel to its token (Panel.cs:113-131).
  If `Assert.NotEqual(panel.GetPaintedBackground(), rail.Color)` fails for Raised or Overlay (their tokens may equal
  a ladder step in some palette), report it rather than weaken the test. Step one uses
  `DevelopPanelView.SlidersForTest(region.DevelopHost).First().HostSurface` (DevelopPanelView.cs:407).
  Record the `tools/warnings.sh core|win32ui` baseline in Task 1's report, since Task 16 compares against it.
- **Task 5:** GradientEditorDialog.cs usings sit inside the namespace; add `Darkraise.Imaging.Editor.Controls` and
  `Darkraise.Win32UI.Graphics`. `TryParseHex` has no caller outside the dialog (grep of framework and darkfoto).
- **Task 6:** add `using Darkraise.Win32UI.Controls.LayoutPrimitives;` (DockPanel, as ExportAsDialog.View.cs uses).
  `AngleSlider.ValueDegrees` is float; the setter normalises and raises `ValueChanged` (AngleSlider.cs:52-56, 82).
- **Task 7 shape:** keep `Rebuild()` for tool, gesture and tab changes; the ctor calls `Watch(Documents.Active)`
  before `Rebuild()` and subscribes `Documents.ActiveChanged` to a new `OnDocumentsActiveChanged` (Watch, then
  Rebuild). New `BuildOptions(EditorDocument?)` returns the OptionsStrip: empty in Develop; otherwise modes, options
  switch, then `options.Insert(0, BuildToolChip(...))` and `Insert(1, NewSeparator())` when Count > 1, for a
  non-gesture strip. `ContainerControl.Insert(int, Control)` exists (ContainerControl.cs:54). Develop test harness:
  `docs.Add(doc)` BEFORE `Build(...)`. Line numbers of the four empty asserts confirmed: 44, 215, 402, 510.
- **Task 8:** `ShapeKind` is in `Darkraise.Imaging.Vector` (add the using to ToolOptionsBarView.cs). Toggle a
  separator before the corner-radius group together with the group's Visible, or a trailing divider shows for
  Line and Ellipse. Tests need the `Color` alias and `Darkraise.Imaging.Primitives`, `Darkraise.Imaging.Vector`.
- **Task 9:** `Control.OnPaintContent` is `protected internal virtual` (Control.cs:899): override as `protected`.
  `Tokens` is `protected static` on Control (:1620). Testing `RecordingDrawingContext.Fills` records only
  `FillRectangle`, so `Fills[0]`/`Fills[^1]` are the swatch's end columns. `GradientOptionsViewModel` has a
  parameterless ctor; `BuildSpec(ColorRgba fg, ColorRgba bg)` (GradientOptionsViewModel.cs:67).
- **Task 10:** `StackGap` is an enum (LayoutPrimitives/StackPanel.cs:12), so `private const StackGap StripGap =
  StackGap.Sm; GroupGap = StackGap.Xs;` work. The AddSlider value field has no width today (64 by default): set
  `StripFieldWidth` on it too. Test: `TheoryData<ToolId>` over `Enum.GetValues<ToolId>()` (20 values).
- **Task 11:** `DockPaneResizeGrip` is internal to Win32UI: find it as `pane.Children.Single(c => c is not
  ScrollViewer)`. `Accordion` sets `Padding = Padding.Zero` in its ctor (Accordion.cs:16), so set the inset after
  construction. PanelRegionView.cs needs `Darkraise.Win32UI.Layout` and `Darkraise.Win32UI.Theming` usings.
- **Task 12:** LayersPanelView.cs has no `Darkraise.Win32UI.Theming` using (add it for `ThemeManager`).
  `ThemeColor` is an enum in `Darkraise.Win32UI.Theming`. Properties' message is at PropertiesPanelView.cs:357.
  Develop presets: `_presetList` built at DevelopPanelView.cs:565, `RefreshPresets` at :778; the test adds a row with
  `presets.SaveCurrentAs("Mine", DevelopPresetGroups.Tone)`.
- **Task 14:** use a `[GeneratedRegex]` on a `partial` test class for the bracketed-unit pattern.
- **Task 16:** the Slider demo page label is "Slider" (RangeDemos.cs:18). CHANGELOG [Unreleased] has `### Added`
  (line 8) and `### Changed` (line 115). Register CLI: `register set FILE ID STATE [--note] [--assigned]
  [--acceptance]`.
- Adjacent defect, out of scope: `ExportAsDialogTests.DepthsReadAsPeopleSayThem` carries `[InlineData]` with no
  `[Theory]`, so it never runs.
