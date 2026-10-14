# Embedded image editor — visual polish of strips, panels and dialogs

**Execution strategy:** sequential — the spelling, unit and field-width rules (§6) touch the strips, panels and
dialogs alike, and the dialog tasks build on the `ValueField` change, so the parts share files.

**Approach:** inline - skip 2: each finding has one cause located in this spec, and each fix uses an API the code
already has except two small seams it names (`ValueField`'s fill option, `GradientStopStrip.Select`).

**Written 2026-10-14**, from captures of darkraise-framework at `dcf8308e` (`feat/editor-features`): the demo's
"Image Editor: Surfaces" page, 34 states in dark and light at 1800 × 1300
(`.superpowers/run/capture-20261014-125255`), and the three earlier editor pages. Designed in conversation with the
owner, who chose an open audit, fixes at the root, judgment calls J1, J3 and J4, and sequential execution, and
approved both design sections. Revised the same day after a review against the code (§12).

**Register.** `docs/superpowers/registers/2026-10-13-editor-consumer-options.md`, row 6 (and row 8, added by this
spec, for what it leaves out).

## 1. Why

The editor-features spec (2026-10-13) made the editor's features opt-in and left the look of its surfaces to a second
pass (owner ruling R3 of that spec): "a visual polish pass over panels, dialogs and option strips … written from the
demo's captures". Before this spec, the captures could not support it: only the Move strip and three panels were ever
on screen, no dialog was, and at the demo's default size the panel column was cut at Color.

The precursor, committed before this spec (`eed20963`, `dcf8308e`):

- `CaptureHarness` captures a page that implements `ICaptureStates` once per state;
  `tools/capture.sh --state <s>[,..]` picks states and `--size <w>x<h>` sets the window (`DRUI_WINDOW_SIZE`).
- "Image Editor: Surfaces" hosts one `EditorFeatures.All` session over the sample picture and has 34 states: a strip
  per `ToolId` (20), a dialog each for Image Size, Canvas Size, Fill, Rotate Canvas, Export As, New Document,
  Gradient Editor and Text Prompt (8), and each panel alone (Layers, History, Color, Properties, Adjustments,
  Develop).

The command that reproduces every picture this spec cites:

```bash
tools/capture.sh --size 1800x1300 --mode dark,light --settle 800 "Image Editor: Surfaces"
```

## 2. Findings

Ids are used through the rest of this spec. Each was seen in both themes unless the row says otherwise.

### 2.1 Defects

| Id | Where | What the capture shows | Cause |
|---|---|---|---|
| D1 | Adjustments panel | "Hue/Saturation" and "Brightness/Contrast" clip at both ends | `AdjustmentsPanelView` lays the nine buttons in a fixed three-column `UniformGrid` (`Columns = 3`, `FullWidth = true`) whatever the panel's width |
| D2 | Image Size, Canvas Size, Export As, New Document | the card fills the window's height; below the last field is empty body | each wraps its body in a `ScrollViewer`, which by default fills the height `ModalDialog` offers it (`ModalDialog.cs`, the body measure). `ScrollViewer.HugContent` exists for exactly this case and none of the four sets it |
| D3 | Canvas Size "Extension color", New Document "Custom color", Gradient Editor "Colour (RRGGBB)" | an empty box | the first two are hex `TextBox`es filled only while their fill option is on (`SyncFields`), so they open blank; the Gradient Editor fills its fields only on `strip.SelectionChanged`, and nothing is selected when it opens (`GradientStopStrip.Selection` has a private setter) |
| D4 | Develop panel | its sliders draw a thumb and no track | `Slider` always paints its track in `Tokens.SurfaceSunken` (`Slider.cs`, the horizontal track paint); the Develop panel's rows are believed to sit on that same surface. Confirmed or replaced by the first step of §4 |
| D5 | Clone Stamp strip | the last controls are cropped at the Layers/Develop switch | the strip's sliders and value boxes are wider than the band allows; the band crops by design (`ToolOptionsBarView`, the band's remarks) |
| D6 | Shapes strip | the tool's name and nothing else | `ShapeOptionsViewModel` exists (kind, fill, stroke, stroke width, corner radius) but the strip's `shownOptions switch` has no arm for it |
| D7 | Panel column | the column's resize grip sits flush against the panels' content, touching the Color panel's swatch | `DockPane` docks its 8 px grip beside the content (`DockPane.EnsureChildOrder`), correctly; the editor's panel groups have no left inset, where the demo shell's Inspector content is padded |
| D8 | Develop mode | the strip still shows the Move tool's chip and Auto-Select beside Reset and Edit in Editor | the strip builds the active tool's options whatever the document's view mode, and it rebuilds only on `ToolManager.ActiveChanged`, the gesture's `OptionsChanged` and `Documents.ActiveChanged`; a view-mode change only toggles the switcher's buttons (`BuildViewSwitcher`) |

### 2.2 Inconsistencies

| Id | What |
|---|---|
| I1 | "colour" and "color" are mixed: Fill's "Foreground colour" (a combo item), Export As "Colour", Gradient Editor "Colour (RRGGBB)", the Type strip's "Colour", against the Color panel, "Extension color", "Custom color" and "Color profile" |
| I2 | A unit sits in the value ("640 px", "72 PPI", "24.0 pt"), in the label ("Opacity (%)", "Angle (degrees)", "Position (%)"), or in a separate list (New Document's Pixels) |
| I3 | Fill, Rotate Canvas and the Gradient Editor give their number fields spin buttons; Image Size and Canvas Size do not |
| I4 | One dialog mixes full-width lists, 64 px value fields and text boxes of three widths |
| I5 | Empty states are body-coloured text (Properties' "Select an adjustment layer to edit it."), or absent (Develop's empty presets list says nothing) |
| I6 | The Layers panel's "Opacity" label touches the blend-mode list |

### 2.3 Judgment calls

| Id | Owner's call | What changes |
|---|---|---|
| J1 | in | Eyedropper, Hand, Zoom, and Move with Auto-Select fixed show a completely empty strip, deliberately today (`ToolOptionsBarView`: "keeps a tool with no options showing a genuinely empty band"). Every strip will name its tool |
| J2 | out | `RulerControl` paints fixed greys on purpose, matching `CanvasControl`'s fixed checkerboard (`RulerControl.cs`, the `Band` remarks), so rulers and canvas read as one neutral block in both themes. Kept as is (R3) |
| J3 | in | The Gradient strip's Stops button reads "Gradient..." and truncates; it will paint the gradient. The Gradient Editor's "Apply to stop" sits in the footer beside Cancel and OK; it will sit with the stop fields |
| J4 | in | Rotate Canvas takes its angle in a bare number field; it will use Win32UI's `AngleSlider` beside a number box |

## 3. Owner rulings

- **R1.** The audit is open: every surface is judged against the framework's own conventions, not a reference app.
- **R2.** A finding whose cause is a shared Win32UI control is fixed in that control, checked on its demo page in both
  themes, and covered by the Win32UI suite (§4). A finding where the shared control behaves correctly is fixed in
  the editor (D2, D7).
- **R3.** J1, J3 and J4 are in scope; J2 is not, and the rulers stay dark with the canvas.
- **R4.** No change reaches the dialogs of darkfoto or the modder, which host `ScrollViewer` bodies in about fifteen
  files: the D2 fix is the existing opt-in `ScrollViewer.HugContent`, set only on the editor's four dialogs.
- **R5.** Execution is sequential.

## 4. Root fix in Darkraise.Win32UI: `Slider` track on its host surface (D4)

Step one confirms the cause: a test builds `DevelopPanelView`, reads the resolved host surface of a slider row, and
compares it with `SurfaceSunken`. The result is recorded in the plan's ledger as a ruling before any change.

If they match, the fix is in `Slider`. The track paints `Tokens.SurfaceSunken` when the slider's `HostSurface` is
below rung 1 (the base and background levels), which keeps every slider on those surfaces exactly as it is today,
and `Tokens.HoverStepFor(HostSurface)` when the host is at rung 1 or above (sunken, sidebar, raised and overlay
levels), the step rule overlay hover fills already follow (`SurfaceStepping`, CLAUDE.md Win32UI contracts). If they
do not match, the cause is wherever step one finds it, the fix goes there, and this section is amended through the
plan before the change.

Tests (Win32UI suite, paint recorded through `Slider.PaintContentForTest`, no window handle):

1. For a slider whose host is each `SurfaceLevel` at rung 1 or above, the track colour differs from the host's
   surface colour.
2. For a host below rung 1, the track colour is `SurfaceSunken`, unchanged.

Amended 2026-10-14 (register row 13, owner approval): rule 2 is withdrawn. On a dark page `SurfaceSunken` measures
1.05:1 against `Background`, so a mostly unfilled track vanished; every host now takes `Tokens.HoverStepFor(HostSurface)`.

Demo check: the Slider page captured in both themes, and the Develop panel state of §1.

The stale remarks in `ModalDialog` (the class comment that long content "should host a ScrollViewer, which fills
the capped body height", and the same claim at the body measure) gain one sentence each naming
`ScrollViewer.HugContent` for a body that should fit short content. Comments only.

## 5. Fixes in the editor

### 5.1 Option strips (`ToolOptionsBarView.cs`)

- **J1, tool chip always.** The chip (icon and name) is built for every rail tool, options or not, so the band is
  never empty while a tool is active. The fixed Auto-Select case keeps its chip and drops only the check box. The
  band's remarks are rewritten to match. A modal gesture's strip still has no chip.
- **D6, Shapes strip.** A `ShapeOptionsViewModel shapes => BuildShapesStrip(options, shapes)` arm and its builder:
  Kind as a segmented control over `ShapeKind` (Rectangle, Ellipse, Line), Fill and Stroke each as a check box
  (`HasFill`, `HasStroke`) beside a `ColorPicker` (`Fill`, `Stroke`), the same control the Type strip uses for its
  colour, Stroke width as a `ValueField` in px within `MinStrokeWidth`..`MaxStrokeWidth`, Corner radius as a
  `ValueField` in px up to `MaxCornerRadius`, shown only while `SupportsCornerRadius` is true. Two-way binding follows
  the other builders' attachment pattern.
- **D5, compact sizing.** One slider width and one value-box width, as named constants in `ToolOptionsBarView`, used
  by every strip builder. Acceptance: every strip, Clone Stamp and Type included, fits beside the switcher in the
  1800 × 1300 capture of §1. Narrower windows still crop, as the band's design says.
- **D8, Develop mode.** The strip subscribes to the active workspace's view-mode change and rebuilds on it, the
  subscription moving with `Documents.ActiveChanged` the way the switcher's does. While the active document is in
  `DocumentViewMode.Develop`, the strip builds no tool chip and no tool options: it shows Reset, Edit in Editor and
  the switcher only.
- **J3, gradient preview.** The Stops button is replaced by `GradientSwatchButton`, a small editor control in
  `Controls/` that paints the current gradient's stops left to right inside a button-sized frame and raises the same
  edit request on click. Its `Name` is "edit-gradient" and its tooltip "Edit gradient".

### 5.2 Panels

- **D1, Adjustments.** The nine buttons go into a `WrapPanel` and size to their labels, so none clips at the panel
  column's `MinExtentPx` (220). `AdjustmentsPanelView.ButtonsForTest`, which reads the `UniformGrid` today, reads
  the `WrapPanel`.
- **D7, panel inset.** `PanelRegionView` gives the panel groups a left inset of `SpacingSm`, so the first content
  pixel of every panel sits at least that far from the grip's right edge.
- **I6, Layers header.** The blend-mode list and the Opacity label get the strip's standard gap between them.
- **I5, empty states.** Properties' message renders in `ThemeColor.Muted`. Develop's presets group shows a muted
  "No presets yet." label in place of its list while the list is empty, and the list again once it has a row;
  `ListBox` itself gains no empty-text API.

### 5.3 Dialogs

- **D2.** Image Size, Canvas Size, Export As and New Document set `HugContent = true` on their body's `ScrollViewer`.
  Their comments about the `ScrollViewer` are rewritten to name it.
- **D3, colour fields.** Canvas Size's extension colour, New Document's custom colour and the Gradient Editor's stop
  colour become `ColorPicker`s. Each shows the view-model's current colour from the moment the dialog is built, and is
  disabled, not blank, while its fill option is off. `GradientStopStrip` gains `Select(GradientStopId id)`, which sets
  `Selection` and raises `SelectionChanged`; the Gradient Editor calls it with the first colour stop when it is
  built, so every field starts filled.
- **J3.** "Apply to stop" leaves the footer and sits below the stop fields, right-aligned; the footer keeps Cancel
  and OK.
- **J4.** Rotate Canvas pairs an `AngleSlider` with a `ValueField` formatted in degrees, bound to the same value.

## 6. Consistency rules

These apply to every user-visible string and input under `src/Darkraise.Imaging.Editor` that §1's captures show.

1. **Spelling (I1).** "Color", the US form, everywhere, matching the Color panel and `CommandId.TogglePanelColor`,
   combo items included.
2. **Units (I2).** Every number field in a strip or dialog is a `ValueField` with a `ValueFormat` that carries its
   unit ("72 PPI", "100%", "45°", "20 px"); `ValueFormat.Parse` already accepts the bare number and the number with
   its unit. Labels carry no unit in brackets. New Document keeps its unit list, because there the unit is a choice,
   not a label.
3. **Spin buttons (I3).** Every dialog `ValueField` sets `ShowStepper = true` (`ValueField` defaults it to false,
   which strips keep).
4. **Field widths (I4).** `ValueField` gains a constructor option `fill` (default false) that leaves `Width` unset
   instead of `DefaultWidth`. In a dialog, every input fills the field column, `ValueField`s through `fill: true`,
   except a width-and-height pair, which shares it through `FormLayout.Pair`. A dialog sets no other fixed input
   width.

## 7. Testing

Editor suite (`tools/test.sh --project editor`), one test per finding, each seen failing before its fix:

1. D1: at 220 px every Adjustments button's width covers its measured label.
2. D2: each of the four dialogs' body `ScrollViewer` has `HugContent` true, and Image Size's body, measured through
   the public `Control.Measure` against a 1,000 px height, returns less than 1,000 px. (`ModalDialog.CardRectForTests`
   is internal to Win32UI and not visible to the editor's tests.)
3. D3: each of the three colour fields shows the view-model's colour as soon as its dialog is built, and is disabled
   while its option is off; the Gradient Editor's fields equal the first stop's values when it is built.
4. D5: with the bar arranged 1,196 px wide (the band's width in the 1800 × 1300 capture, from x 272 to x 1468) and a
   document present, for each `ToolId` no child of the options strip ends to the right of the switcher's left edge.
5. D6: selecting Shapes builds a strip whose controls change `ShapeOptionsViewModel` and follow it back, and the
   corner radius field shows only for the rectangle.
6. D7: in the built panel region, the first content child of each panel group starts at least `SpacingSm` right of
   the grip's right edge.
7. D8: switching the active document to Develop rebuilds the strip, which then holds no tool chip and no tool option;
   switching back restores them.
8. J1: for each `ToolId`, the strip holds the tool chip. The four tests that assert an empty strip are rewritten to
   assert the chip and nothing else, not deleted: `ToolOptionsBarViewTests.TheBarIsEmptyForAToolWithNoOptions` and
   the three `Assert.Empty(bar.Root.Children)` checks for Hand in the same file.
9. J3: the gradient swatch paints the gradient's end colours at its ends; "Apply to stop" is not in the footer.
10. J4: moving the angle slider updates the number field and the returned angle, and the reverse.
11. Sweep (I1, I2): every `Field.Label`, `Label.Text`, `CheckBox.Text`, `Button.Text`, `ComboBox.Items` entry and
    `SegmentedControl` item under the built strips, panels and dialogs contains no "colour" (any case) and no
    bracketed unit; the dialogs are built through the same static entry points the demo uses, measured and never
    shown in a window.
12. I3, I4: every `ValueField` in the built dialogs has `ShowStepper` true, and no input under a dialog `Field` has
    an explicit `Width` except inside a `FormLayout.Pair`.

Win32UI suite: §4's tests. No test creates a window handle.

## 8. Acceptance

1. `tools/build.sh` passes for the solution, and `tools/warnings.sh core` and `win32ui` count no new warning.
2. `tools/test.sh --project editor` and `--project win32ui` pass, with §7's and §4's tests; `--project core` passes
   unchanged.
3. darkfoto builds against the branch and its App suite passes. Its strip checks are edited where J1 or D8 changes
   what they assert, never suppressed: `tests/Darkfoto.App.Tests/Shell/ToolOptionsBarViewTests.cs` (including
   `InDevelopTheBandOffersResetAndEditInEditor`, which holds button references across a view-mode change that now
   rebuilds the strip) and `DevelopCommandTests.cs`. Its GuiVerify harness (`Darkfoto.GuiVerify`, desktop only) is
   run once on this machine, and any failure is reported.
4. The §1 capture command is run after the last task, and every one of the 68 PNGs is opened: each finding of §2.1
   and §2.2 and each of J1, J3 and J4 is resolved in its picture, and no surface has a new clip, overlap or empty
   state. The Slider demo page is captured in both themes for §4.
5. A case-insensitive search for "colour" under `src/Darkraise.Imaging.Editor` finds it in no user-visible string
   (comments and identifiers may keep it).

## 9. Out of scope

- **The canvas in captures.** `Window.CaptureClient` draws with no render target manager, so the canvas paints a bare
  checkerboard in every capture (editor-features ledger, Task 14). Register row 8.
- Theming the rulers, the pasteboard or the checkerboard (J2, R3).
- Any change to `ModalDialog`'s or `ScrollViewer`'s behaviour, and to the dialogs of darkfoto and the modder (R4).
- An empty-text API on `ListBox`.
- New tool options, panels or dialogs, other than the Shapes strip, which surfaces options the model already has.
- The menus and the tool rail, which the editor-features spec reshaped and the captures show as intended.
- Narrow-window behaviour of the strip beyond today's crop.

## 10. Risks

1. **The slider fix reaches every slider.** §4 changes a colour every Win32UI application paints on rung-1-and-above
   surfaces. Mitigation: sliders below rung 1 keep today's colour (test 2), and the Slider page is captured in both
   themes.
2. **darkfoto's strip checks.** J1 and D8 change what the strip holds and when it rebuilds, and darkfoto's App tests
   and GuiVerify checks read it. Mitigation: acceptance 3, edits not suppressions.
3. **`ValueField` swaps.** Moving dialog fields from `NumberInput` or `TextBox` to `ValueField` changes their parse
   and submit behaviour (`ValueField` returns focus on submit). Mitigation: each swapped field's existing dialog tests
   run unchanged, and test 12 covers the steppers and widths.
4. **The modder is still unmerged.** This work lands on `feat/editor-features`, which waits for register row 7.
   Public API added: `ValueField`'s `fill` option and `GradientStopStrip.Select`, both in the editor.

## 11. Plan shape

Sequential, one commit or more per task:

1. Slider track: confirm the cause, then fix and test (§4), and the `ModalDialog` remarks.
2. Dialogs: `HugContent`, colour pickers, `GradientStopStrip.Select` and the Gradient Editor, Rotate Canvas (§5.3).
3. Strips: chip always, Shapes strip, compact sizing, Develop rebuild, gradient swatch (§5.1).
4. Panels: Adjustments wrap, panel inset, Layers gap, empty states (§5.2).
5. Consistency rules: `ValueField`'s `fill` option, the swaps, spelling and units, and the sweep tests (§6, §7 tests
   11 and 12).
6. darkfoto's checks, the full capture pass and the acceptance list (§8), and the changelog entry.

## 12. Revision after review

A review of the first draft against the code (2026-10-14) changed:

- D2: the draft added `ModalDialog.FitScrollContent`; `ScrollViewer.HugContent` already does this, opt-in, with its
  own tests (`ScrollViewerHugContentTests`), so the fix is one property per editor dialog and no Win32UI change.
- D7: the draft moved `DockPane`'s grip; the grip is already docked beside the content, so the fix is the editor's
  panel inset.
- D8: the draft said the strip already rebuilt on a view-mode change; it does not, so the fix adds the subscription.
- §4: the draft's step rule (`HoverStepFor` everywhere) contradicted its own "default surface unchanged" test; the
  rule now steps only on rung-1-and-above hosts.
- J2: the rulers' greys are deliberate (they match the canvas), and the owner dropped J2.
- §6 and §7: `ValueField` (fixed width, stepper off) is the editor's number field, so the width and stepper rules
  name it and add its `fill` option; the sweep covers combo and segmented items; the J1 test list names all four
  empty-strip tests; the D5 band width comes from the capture.
