# Embedded image editor — visual polish of strips, panels and dialogs

**Execution strategy:** sequential — the dialog fixes need the `ModalDialog` change first, and the spelling, unit
and field-width rules (§6) touch the strips, panels and dialogs alike, so the parts share files.

**Approach:** inline - skip 2: each finding has one cause located in this spec; the only open approach question,
how the `ModalDialog` fix reaches other applications, was put to the owner and ruled (R4).

**Written 2026-10-14**, from captures of darkraise-framework at `dcf8308e` (`feat/editor-features`): the demo's
"Image Editor: Surfaces" page, 34 states in dark and light at 1800 × 1300
(`.superpowers/run/capture-20261014-125255`), and the three earlier editor pages. Designed in conversation with the
owner, who chose an open audit, fixes at the root, all four judgment calls (J1 to J4) and sequential execution, and
approved both design sections before this draft.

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
| D1 | Adjustments panel | "Hue/Saturation" and "Brightness/Contrast" clip at both ends | `AdjustmentsPanelView` lays the nine buttons in a fixed three-column grid (`Columns = 3`, `FullWidth = true`) whatever the panel's width |
| D2 | Image Size, Canvas Size, Export As, New Document | the card fills the window's height; below the last field is empty body | `ModalDialog` measures its body at the capped height, and a `ScrollViewer` body — the pattern `ModalDialog`'s own remarks prescribe for long content — fills whatever height it is offered (`ModalDialog.cs`, the body measure) |
| D3 | Canvas Size "Extension color", New Document "Custom color", Gradient Editor "Colour (RRGGBB)" | an empty box | the first two are hex `TextBox`es filled only while their fill option is on (`SyncFields`), so they open blank; the Gradient Editor fills its fields only on `strip.SelectionChanged`, and nothing is selected when it opens |
| D4 | Develop panel | its sliders draw a thumb and no track | `Slider` always paints its track in `Tokens.SurfaceSunken`; the Develop panel's rows are believed to sit on that same surface. Confirmed or replaced by the first step of §4.2 |
| D5 | Clone Stamp strip | the last controls are cropped at the Layers/Develop switch | the strip's sliders and value boxes are wider than the band allows; the band crops by design (`ToolOptionsBarView`, the band's remarks) |
| D6 | Shapes strip | the tool's name and nothing else | `ShapeOptionsViewModel` exists (kind, fill, stroke, stroke width, corner radius) but the strip's `shownOptions switch` has no arm for it |
| D7 | Panel column | the column's resize grip draws over the Color panel's foreground swatch | `DockPane` paints its grip on top of the pane's content at the edge |
| D8 | Develop mode | the strip still shows the Move tool's chip and Auto-Select beside Reset and Edit in Editor | the strip builds the active tool's options whatever the document's view mode |

### 2.2 Inconsistencies

| Id | What |
|---|---|
| I1 | "colour" and "color" are mixed: Fill "Foreground colour", Export As "Colour", Gradient Editor "Colour (RRGGBB)", the Type strip's "Colour", against the Color panel, "Extension color", "Custom color" and "Color profile" |
| I2 | A unit sits in the value ("640 px", "72 PPI", "24.0 pt"), in the label ("Opacity (%)", "Angle (degrees)", "Position (%)"), or in a separate list (New Document's Pixels) |
| I3 | Fill, Rotate Canvas and the Gradient Editor give their number fields spin buttons; Image Size and Canvas Size do not |
| I4 | One dialog mixes full-width lists, 95 px number boxes and text boxes of three widths |
| I5 | Empty states are body-coloured text (Properties' "Select an adjustment layer to edit it."), or absent (Develop's empty presets list says nothing) |
| I6 | The Layers panel's "Opacity" label touches the blend-mode list |

### 2.3 Judgment calls, all accepted by the owner

| Id | What changes |
|---|---|
| J1 | Eyedropper, Hand, Zoom, and Move with Auto-Select fixed show a completely empty strip, deliberately today (`ToolOptionsBarView`: "keeps a tool with no options showing a genuinely empty band"). Every strip will name its tool |
| J2 | `RulerControl` paints with fixed greys (`Band` 0x333333, `TickInk`, `LabelInk`), so the rulers stay dark in the light theme. They will follow the theme |
| J3 | The Gradient strip's Stops button reads "Gradient..." and truncates; it will paint the gradient. The Gradient Editor's "Apply to stop" sits in the footer beside Cancel and OK; it will sit with the stop fields |
| J4 | Rotate Canvas takes its angle in a bare number field; it will use Win32UI's `AngleSlider` beside a number box |

## 3. Owner rulings

- **R1.** The audit is open: every surface is judged against the framework's own conventions, not a reference app.
- **R2.** A finding whose cause is a shared Win32UI control is fixed in that control, checked on its demo page in both
  themes, and covered by the Win32UI suite (§4).
- **R3.** J1 to J4 are in scope.
- **R4.** The `ModalDialog` fix is opt-in: darkfoto and the modder host `ScrollViewer` bodies in about fifteen files,
  and their dialogs do not change size until they turn the new property on.
- **R5.** Execution is sequential.

## 4. Root fixes in Darkraise.Win32UI

### 4.1 `ModalDialog.FitScrollContent` (D2)

A new property, `public bool FitScrollContent { get; set; }`, default `false`. When it is true and `Content` is a
`ScrollViewer`, the body measures the `ScrollViewer`'s content at the body's width and unbounded height and takes
`min(natural height, maxBodyH)` as the body height, so the card is as tall as its content up to the existing cap
(`MaxAutoHeight`, `CardHeight` and the window margin, unchanged) and scrolls only past it. With it false, or with
`Content` not a `ScrollViewer`, measuring is exactly today's.

Setting it after the dialog is open re-lays the card out (`RequestHostLayout()`), per the setter contract in
CLAUDE.md. The class remarks gain one sentence naming the property next to the existing advice to host a
`ScrollViewer`.

Clipping is not changed: `ModalDialog`'s `ClipChildren = false` belongs to the window-sized overlay, not to a body
region, and a body that can outgrow the cap is a `ScrollViewer`, which clips itself.

Tests (Win32UI suite, no window handle: the dialog is measured and arranged directly):

1. `FitScrollContent` true, a `ScrollViewer` holding content 200 px tall, a 1000 px window: the card's body is 200 px.
2. The same content 2,000 px tall: the body is capped at today's `maxBodyH`, and the `ScrollViewer` scrolls.
3. `FitScrollContent` false: the body is `maxBodyH`, today's behaviour, pinned so R4 holds.
4. Setting the property on an open dialog changes the card's height on the next layout.

Demo: a "Fit scroll content" section on the Dialog page in `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
with the code popover, opening the same short form with the property off and on (standing rule: every new variant
ships with a demo entry).

### 4.2 `Slider` track on its host surface (D4)

Step one confirms the cause: the surface behind the Develop panel's slider rows is read from the running tree (a
test that builds `DevelopPanelView` and reads the rows' resolved host surface) and compared with `SurfaceSunken`.

If they match, the fix is in `Slider`: the track paints in a colour one visible step from the slider's actual host
surface, by the same rule overlay hover fills already follow (`HostSurface` plus `HoverStepFor`, CLAUDE.md, Win32UI
contracts), instead of the fixed `SurfaceSunken`. If they do not match, the cause is wherever step one finds it, the
fix goes there, and the plan records the finding as a ruling before the change.

Tests: for each surface level a slider can sit on, the painted track colour differs from the host surface colour
(the paint is recorded through `PaintContentForTest`); a slider on its default surface keeps today's colour, so the
strips do not change. Demo check: the Slider page captured in both themes, plus the Develop panel state of §1.

### 4.3 `DockPane` resize grip (D7)

The grip moves into the pane's edge gutter: its hit and paint bounds stop intersecting the content rectangle. The
grip keeps its size, cursor and hit width.

Test: with `ShowResizeGrip` true, for each `DockEdge`, the grip's bounds and the content's bounds do not intersect.
Demo check: the demo shell's own Inspector and Output panes (both resizable) captured in both themes, plus the Color
panel state of §1.

## 5. Fixes in the editor

### 5.1 Option strips (`ToolOptionsBarView.cs`)

- **J1, tool chip always.** The chip (icon and name) is built for every rail tool, options or not, so the band is
  never empty while a tool is active. The fixed Auto-Select case keeps its chip and drops only the check box. The
  band's remarks are rewritten to match. A modal gesture's strip still has no chip.
- **D6, Shapes strip.** A `ShapeOptionsViewModel shapes => BuildShapesStrip(options, shapes)` arm and its builder:
  Kind as a segmented control over `ShapeKind`, Fill and Stroke each as a check box (`HasFill`, `HasStroke`) with a
  `ColorPicker` (`Fill`, `Stroke`), Stroke width as a `NumberInput` formatted in px within
  `MinStrokeWidth`..`MaxStrokeWidth`, Corner radius as a `NumberInput` in px up to `MaxCornerRadius`, shown only
  while `SupportsCornerRadius` is true. Two-way binding follows the other builders' attachment pattern.
- **D5, compact sizing.** One slider width and one value-box width, as named constants in `ToolOptionsBarView`, used
  by every strip builder. Acceptance: every strip, Clone Stamp and Type included, fits beside the switcher in the
  1800 × 1300 capture of §1. Narrower windows still crop, as the band's design says.
- **D8, Develop mode.** While the active document is in Develop view mode, the strip builds no tool chip and no tool
  options: it shows Reset, Edit in Editor and the switcher only. The rebuild already runs on a view-mode change
  (the switcher follows it); the mode is read where the options are chosen.
- **J3, gradient preview.** The Stops button paints the current gradient (its stops, left to right) inside the
  button, with the button's text removed and its accessible name kept as "Edit gradient".

### 5.2 Panels

- **D1, Adjustments.** The nine buttons go into a `WrapPanel` and size to their labels, so none clips at the panel
  column's `MinExtentPx` (220).
- **I6, Layers header.** The blend-mode list and the Opacity label get the strip's standard gap between them.
- **I5, empty states.** Properties' message and a new "No presets yet." in Develop's presets list render in
  `ThemeColor.Muted`, centred in their area.
- **J2, themed rulers.** `RulerControl`'s band paints `Tokens.SurfaceSunken`, its ticks and labels
  `Tokens.ForegroundMuted` (glyphs meant to be seen use foreground tokens, CLAUDE.md), read at paint time, so a
  theme switch repaints them. The capture of acceptance 4 confirms the ticks read in both themes.

### 5.3 Dialogs

- **D2.** Image Size, Canvas Size, Export As and New Document set `FitScrollContent = true`. Their comments about
  the `ScrollViewer` workaround are rewritten to name the property.
- **D3, colour fields.** Canvas Size's extension colour, New Document's custom colour and the Gradient Editor's stop
  colour become `ColorPicker`s. Each shows the view-model's current colour from the moment the dialog opens, and is
  disabled, not blank, while its fill option is off. The Gradient Editor selects its first colour stop on open, so
  every field starts filled.
- **J3.** "Apply to stop" leaves the footer and sits below the stop fields, right-aligned; the footer keeps Cancel
  and OK.
- **J4.** Rotate Canvas pairs an `AngleSlider` with a `NumberInput` formatted in degrees, bound to the same value.

## 6. Consistency rules

These apply to every label and input under `src/Darkraise.Imaging.Editor` that §1's captures show.

1. **Spelling (I1).** "Color", the US form, everywhere, matching the Color panel and `CommandId.TogglePanelColor`.
2. **Units (I2).** A unit goes inside the value through `NumberInput.Format` and `Parse` ("72 PPI", "100%", "45°",
   "20 px"). Labels carry no unit in brackets. New Document keeps its unit list, because there the unit is a choice,
   not a label.
3. **Spin buttons (I3).** Every dialog number field shows its stepper (`ShowStepper = true`); strip value boxes do
   not.
4. **Field widths (I4).** In a dialog, every input fills the field column except a width-and-height pair, which
   shares it through `FormLayout.Pair`. A dialog sets no fixed input width of its own.

## 7. Testing

Editor suite (`tools/test.sh --project editor`), one test per finding, each seen failing before its fix:

1. D1: at 220 px every Adjustments button's width covers its measured label.
2. D3: each of the three colour fields shows the view-model's colour as soon as its dialog is built, and is disabled
   while its option is off; the Gradient Editor's fields equal the first stop's values on open.
3. D5: with the bar arranged 1,216 px wide (the editor's width in the 1800 × 1300 capture) and a document present,
   for each `ToolId` no child of the options strip ends to the right of the switcher's left edge.
4. D6: selecting Shapes builds a strip whose controls change `ShapeOptionsViewModel` and follow it back.
5. D8: in Develop view mode the strip holds no tool chip and no tool option.
6. J1: for each `ToolId`, the strip holds the tool chip. `ToolOptionsBarViewTests.TheBarIsEmptyForAToolWithNoOptions`
   is rewritten to assert the chip and nothing else, not deleted.
7. J3: the Stops button paints the gradient's end colours at its ends; "Apply to stop" is not in the footer.
8. J4: moving the angle slider updates the number box and the returned angle, and the reverse.
9. Sweep (I1, I2): every `Field.Label`, `Label.Text`, `CheckBox.Text` and `Button.Text` under the built strips,
   panels and dialogs contains no "colour" (any case) and no bracketed unit; the dialogs are built through the same
   static `ShowAsync` entry points the demo uses, measured and never shown in a window.
10. I3, I4: every `NumberInput` in the built dialogs has `ShowStepper` true and no input under a `Field` has an
    explicit `Width` except inside a `FormLayout.Pair`.

Win32UI suite: §4's tests. No test creates a window handle.

## 8. Acceptance

1. `tools/build.sh` passes for the solution, and `tools/warnings.sh core` and `win32ui` count no new warning.
2. `tools/test.sh --project editor` and `--project win32ui` pass, with §7's tests; `--project core` passes unchanged.
3. darkfoto builds against the branch and its App suite passes; its strip checks
   (`tests/Darkfoto.App.Tests/Shell/ToolOptionsBarViewTests.cs`, `DevelopCommandTests.cs`) are edited where J1 or D8
   changes what they assert, never suppressed. Its GuiVerify harness (`Darkfoto.GuiVerify`, desktop only) is run
   once on this machine, and any failure is reported.
4. The §1 capture command is run after the last task, and every one of the 68 PNGs is opened: each finding of §2 is
   gone from its picture, and no surface has a new clip, overlap or empty state. The Dialog and Slider demo pages
   are captured in both themes for §4, and the demo shell's resizable Inspector and Output panes, which every capture
   shows, are checked for the grip.
5. A case-insensitive search for "colour" under `src/Darkraise.Imaging.Editor` finds it in no user-visible string
   (comments and identifiers may keep it).

## 9. Out of scope

- **The canvas in captures.** `Window.CaptureClient` draws with no render target manager, so the canvas paints a bare
  checkerboard in every capture (editor-features ledger, Task 14). Register row 8.
- Changing the default `ModalDialog` measuring, and the darkfoto and modder dialogs that would follow from it (R4).
- Clipping inside `ModalDialog`.
- New tool options, panels or dialogs, other than the Shapes strip, which surfaces options the model already has.
- The menus and the tool rail, which the editor-features spec reshaped and the captures show as intended.
- Narrow-window behaviour of the strip beyond today's crop.

## 10. Risks

1. **The slider fix reaches every slider.** §4.2 changes a colour every Win32UI application paints. Mitigation: the
   track keeps today's colour on its default surface (test), and the Slider page is captured in both themes.
2. **The grip move reaches every resizable `DockPane`.** Mitigation: the test covers all four edges, and the demo
   shell's own two resizable panes are captured.
3. **darkfoto's strip checks.** J1 and D8 change what the strip holds, and darkfoto's App tests and GuiVerify checks
   read it. Mitigation: acceptance 3, edits not suppressions.
4. **Unit formats change parsing.** Moving units into values (§6.2) changes what `Parse` must accept. Mitigation:
   each formatted field's test types the bare number and the number with its unit, and both are accepted.
5. **The modder is still unmerged.** This work lands on `feat/editor-features`, which waits for register row 7.
   Nothing here changes the editor's public API except adding `ModalDialog.FitScrollContent`.

## 11. Plan shape

Sequential, one commit or more per task:

1. `ModalDialog.FitScrollContent`, its tests and the Dialog demo section (§4.1).
2. Slider track: confirm the cause, then fix and test (§4.2).
3. `DockPane` grip (§4.3).
4. Dialogs: `FitScrollContent` on, colour pickers, Gradient Editor sync and Apply to stop, Rotate Canvas (§5.3).
5. Strips: chip always, Shapes strip, compact sizing, Develop mode, gradient preview (§5.1).
6. Panels: Adjustments wrap, Layers gap, empty states, themed rulers (§5.2).
7. Consistency rules and the sweep test (§6, §7 tests 9 and 10).
8. darkfoto's checks, the full capture pass and the acceptance list (§8), and the changelog entry for
   `ModalDialog.FitScrollContent` and the visible changes.
