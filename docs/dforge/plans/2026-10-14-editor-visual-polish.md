# Editor Visual Polish Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix every defect, inconsistency and in-scope judgment call the "Image Editor: Surfaces" captures showed in the embedded editor's option strips, panels and dialogs, with one root fix in Win32UI's `Slider`.

**Architecture:** One Win32UI change (the slider track steps off its host surface) and the rest in `Darkraise.Imaging.Editor`: two small seams (`ValueField`'s `fill` option, `GradientStopStrip.Select`), a new `GradientSwatchButton`, the strip's rebuild on a view-mode change, and per-surface fixes. Each finding gets one editor or Win32UI test that fails before its fix; two sweep tests pin the spelling, unit, stepper and width rules over every dialog, strip and panel.

**Tech Stack:** .NET 10, C#, Darkraise.Win32UI (Direct2D, retained visual nodes), xUnit v3 on the Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-10-14-editor-visual-polish-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repository's CLAUDE.md runs plans subagent-driven (`/next-phase`); no task is heavy (Assumptions explains the majority-rule warning).

**Plan review:** 2026-10-14 — dr-superpowers:judge-opus — executability 17 / coherence 17 / coverage 18 / assumptions 16 (round 1)

**Parallelism:** sequential — the spec's execution strategy: the dialog tasks build on the `ValueField` change, and the strip tasks edit one file in turn.

## Global Constraints

- Target `net10.0-windows` for `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`; `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` hold in both, so a new analyzer warning fails the build.
- No test creates a window handle. Dialogs are opened on `new Window()` that is never shown; panels and strips are built and arranged headlessly. Headless `ArrangeOverride` does not recurse: arrange each nested level with `container.Layout!.Arrange(container.Children, new Rectangle(0, 0, w, h), container.Padding)`.
- An editor test file that uses the Win32UI colour declares `using Color = Darkraise.Win32UI.Graphics.Color;` INSIDE the file-scoped namespace (below the `namespace` line). Outside it, `Darkraise.Imaging.Color` (a namespace) wins and the file does not compile. The same holds for `ColorRgba` and `ShapeKind` where this plan says to alias them.
- The editor test project fails the build on CA1305: a `StringBuilder.AppendLine($"…")` or `string.Format` call needs `CultureInfo.InvariantCulture`. A plain `$"…"` assertion message compiles.
- Win32UI internals are not visible to the editor's tests (for example `DockPaneResizeGrip`, `ModalDialog.CardRectForTests`). Editor internals are visible to the editor's tests.
- A test that reads `ThemeManager.Current` goes in `[Collection("ThemeManager")]`.
- Format every changed C# file with `csharpier format <files>` (the standalone CLI, printWidth 130), never `dotnet csharpier`.
- Run tests through `tools/test.sh` (`--project editor`, `--project win32ui`, or `--project all`), with a filter text while iterating; it builds, runs, kills leftover test processes and shuts the build server down. Builds go through `tools/build.sh`.
- User-visible text is US English: "Color", never "colour" (spec §6 rule 1). Comments and identifiers may keep "colour".
- Comments follow the repository CLAUDE.md: none that explain WHAT, none that name a task, finding id or plan; keep every existing comment unless the code it describes is removed or it is now wrong.
- Commits are local only, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters). Never push, never merge `feat/editor-features`. darkfoto edits are allowed (Task 15); the modder repository is never touched.
- Spec §6 rules for every dialog input: a number field is a `ValueField` whose `ValueFormat` carries its unit, with `ShowStepper = true`; it fills the field column through `fill: true` unless it sits in a `FormLayout.Pair`; no dialog sets any other fixed input width; labels carry no bracketed unit.

## Contracts

- **`ValueField(ValueFormat format, bool fill = false)`** (`src/Darkraise.Imaging.Editor/Controls/ValueField.cs`, Task 2). `fill: true` leaves `Width` unset (`HasExplicitWidth` false); the default keeps `Width = ValueField.DefaultWidth` (64). Consumed by Tasks 5, 6, 13.
- **`FormLayout.PairName = "form-pair"`** (`src/Darkraise.Imaging.Editor/Dialogs/FormLayout.cs`, Task 2), set as the `Name` of the `Inline` that `FormLayout.Pair` returns. Consumed by Task 13.
- **`DialogFixtures`** (`tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs`, Task 3), `internal static class` in namespace `Darkraise.Imaging.Editor.Tests.Dialogs`:
  - `internal static readonly string[] Names` = `"Image Size"`, `"Canvas Size"`, `"Export As"`, `"New Document"`, `"Fill"`, `"Rotate Canvas"`, `"Gradient Editor"`, `"Text Prompt"`;
  - `internal static TheoryData<string> All` (one row per name);
  - `internal static ModalDialog Open(Window window, string name)` opens that dialog and returns `window.Children[^1]` as a `ModalDialog`;
  - `internal static IEnumerable<Control> Descendants(Control root)` yields every descendant of `root` (not `root` itself), depth first.
  Consumed by Tasks 5, 6, 13, 14.
- **Picker names:** Canvas Size's extension colour picker is `ColorPicker { Name = "extensionColor" }` (Task 4, consumed by darkfoto in Task 15); New Document's is `"backgroundColor"` (Task 4); the Gradient Editor's stop colour is `"stopColor"` (Task 5).
- **`GradientStopStrip.Select(GradientStopId id)`** public (Task 5): selects colour stop `id`, raises `SelectionChanged`, invalidates.
- **Rotate Canvas names:** `AngleSlider { Name = "angleDial" }` and `ValueField { Name = "angle" }` (Task 6, consumed by darkfoto in Task 15). The dialog's `Content` stays the `Field`; its `Input` becomes a `DockPanel`.
- **`ToolOptionsBarView` private helper `NewSeparator()`** returning the vertical `Divider` (Task 7), used by Tasks 8 and 10. `OptionsStripName` and `ViewSwitcherGroupName` (existing internal constants) name the band's two children; the options strip is always the band's last child.
- **`EditorSurfaceConsistencyTests`** (`tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs`, `public sealed partial class`, `[Collection("ThemeManager")]`): created by Task 13 (spec §7 test 12), extended by Task 14 (test 11).
- **`ToolOptionsBarView.AddSwitchedColor`** (Task 8): `private static (CheckBox Toggle, ColorPicker Picker) AddSwitchedColor(…)`, the check box and colour picker pair the Shapes strip uses for Fill and Stroke. Consumed by Task 10.
- **`GradientSwatchButton`** (`src/Darkraise.Imaging.Editor/Controls/GradientSwatchButton.cs`, Task 9), constructed as `new GradientSwatchButton(GradientOptionsViewModel)`. Consumed by Task 10 (`MeasureStripHeight`'s probe).
- **Strip constants** (Task 10, private in `ToolOptionsBarView`): `StripSliderWidth = 72`, `StripFieldWidth = 56`, `StripChoiceWidth = 92`, `StripGap = StackGap.Sm`, `GroupGap = StackGap.Xs`; `TransformFieldWidth = 84` unchanged.

## Assumptions (evidence)

- The Develop panel sits in `DockPane`, whose constructor sets `Surface = SurfaceLevel.Sidebar` (`src/Darkraise.Win32UI/Controls/DockPane.cs:32`), and no editor control between them declares a surface; `Sidebar` is rung 1 in `SurfaceStepping.Rung`. Unverified at runtime — Task 1 Step 1 verifies it before any change.
- `Slider` paints its rail with `Tokens.SurfaceSunken` at `src/Darkraise.Win32UI/Controls/Slider.cs:492` (horizontal) and `:541` (vertical); its step-dot doc comment names `SurfaceSunken` at `:896-897`. Read 2026-10-14.
- `SliderRebuildTests.Horizontal_Rail_UsesSurfaceSunken` and `Vertical_Rail_UsesSurfaceSunken` use a parentless slider, whose host is rung 0, so they stay green under the rung rule (`tests/Darkraise.Win32UI.Tests/SliderRebuildTests.cs:171-190`).
- `ScrollViewer.HugContent` exists and is tested (`src/Darkraise.Win32UI/Controls/ScrollViewer.cs:562`, `ScrollViewerHugContentTests`); none of the four editor dialogs sets it (`ImageSizeDialog.View.cs:211`, `CanvasSizeDialog.View.cs:148`, `ExportAsDialog.View.cs:332`, `NewDocumentDialog.View.cs:214`).
- `ColorPicker` exposes `Value`, `ValueChanged(Color)`, `Disabled`, `ShowHexInput` (default true), `ShowTrigger`, `ShowAlpha`; its children are built lazily on first measure (`src/Darkraise.Win32UI/Controls/ColorPicker.cs:40-185`).
- `NumberInput.Value` raises `ValueChanged` only on a change (`NumberInput.cs:334-344`); `AngleSlider.ValueDegrees` normalises to `[0, 360)` and raises only on a change (`AngleSlider.cs:95-103`).
- `FakeEditorDocuments.Add` makes the added document active and raises `ActiveChanged` (`tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorDocuments.cs:21-31`); `EditorDocument.ViewMode` is publicly settable (`EditorDocument.cs:153-157`).
- `TextPromptDialog.ShowAsync(Window owner, …)` adds its dialog to `owner` (`TextPromptDialog.cs:177`), so `window.Children[^1]` is the dialog for every fixture. Task 13's Theory over every fixture verifies all eight.
- `ToolManager(…, ToolSelection? selection = null)` and `new ToolSelection(EditorFeatures.None)` give a Move tool with `AutoSelectFixed` true. Unverified — Task 7's test asserts the precondition before it asserts the strip.
- `SegmentedControl.Items` is `IList<string>`, `ComboBox.Items` is `List<string>`, and `Label.Text`, `CheckBox.Text`, `Button.Text`, `Field.Label` are non-null strings (read 2026-10-14).
- `GradientEditorDialog.TryParseHex` has no caller outside the dialog (search of framework and darkfoto, 2026-10-14).
- The README keeps "colour" in its prose: it is documentation, not user-visible UI (spec §8 acceptance 5 limits the rule to user-visible strings under `src/Darkraise.Imaging.Editor`).
- **D5 constants (owner has not seen them).** Measured 2026-10-14 in Release: the Type strip wants 1,248 px and Clone Stamp 1,191 against about 1,060 px of room. `StripFieldWidth = 56` is the narrowest field showing "24.0 pt"; a four-digit brush size ("5000 px", `BrushOptionsViewModel.MaxSize`) needs about 60 and scrolls inside 56. If Task 10's test still fails for a tool, the implementer stops and reports instead of cutting further.
- **Execution line.** plan-lint warns that no task is heavy (highest total 4) yet the line names `subagent`: the repository CLAUDE.md's standing rule "Plans are executed subagent-driven (`/next-phase`)" outranks the majority rule. The external executor lane is off (`codex-gate lane=false reason=plugin-not-enabled`, 2026-10-14), so no task carries an Executor line.
- **Transform field width.** Spec §5.1 (D5) asks for one value-box width across every strip builder; `TransformFieldWidth = 84` stays separate from `StripFieldWidth` because the transform fields must show "−180.00°", which 56 px scrolls. This is a deliberate exception to the spec's single-width wording, recorded here for the owner (plan review round 1, 2026-10-14).
- darkfoto's `tests/Darkfoto.App.Tests/Shell/ToolOptionsBarViewTests.cs` and `DevelopCommandTests.cs` are expected to stay green: they read `Root.Children` and the switcher's `SegmentedControl`, and the switcher survives the options-only rebuild (plan review round 1 spot-check, 2026-10-14). Unverified by a run — Task 15 Step 1 runs them, and its edit rule covers a failure.
- **Execution effort.** Every Implementer line is Sonnet at medium or low effort, while the Execution line's `--effort high` sets the controller session, which runs the reviews and rulings for the whole plan (writing-plans: a `subagent` plan's controller runs `claude --model sonnet --effort high`). The two are not meant to match.
- darkfoto's `PreferencesDialog.Pages.cs:786` labels a field "Colour"; it is darkfoto's own dialog and out of scope (spec R4).

## Task index

1. Slider track on its host surface
2. ValueField fill option and FormLayout pair name
3. Dialog bodies hug their content
4. Canvas Size and New Document color pickers
5. Gradient Editor opens filled
6. Rotate Canvas angle dial
7. Strip chip always and Develop-mode rebuild
8. Shapes options strip
9. Gradient swatch on the strip
10. Compact strip sizing
11. Adjustments wrap and panel inset
12. Layers gap and empty states
13. Dialog number fields and widths
14. Spelling and units sweep
15. darkfoto checks follow the polish
16. Capture pass, acceptance and changelog

---

### Task 1: Slider track on its host surface

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelSurfaceTests.cs`
- Modify: `src/Darkraise.Win32UI/Controls/SurfaceStepping.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:492`, `:541`, `:896-897`
- Modify: `src/Darkraise.Win32UI/Controls/ModalDialog.cs:56-58`, `:875-877`
- Test: `tests/Darkraise.Win32UI.Tests/SliderRebuildTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `SurfaceStepping.IsAboveBaseRung(this SurfaceLevel)` (internal to Win32UI; no other task uses it)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 2 = 4

- [ ] **Step 1: Record the warnings baseline**

Run: `tools/warnings.sh core > .superpowers/sdd/2026-10-14-editor-visual-polish/warnings-baseline-core.txt` and `tools/warnings.sh win32ui > .superpowers/sdd/2026-10-14-editor-visual-polish/warnings-baseline-win32ui.txt`
Leave both files untracked (do not `git add` them): Task 16 compares against them. Put both outputs' per-rule totals in your task report as well.

- [ ] **Step 2: Confirm the cause (spec §4 step one)**

Create `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelSurfaceTests.cs`:

```csharp
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The surface the Develop panel's sliders rest on. The slider paints its track from its host surface, so this
/// is what decides whether a track can vanish into the panel behind it.
/// </summary>
[Collection("ThemeManager")]
public sealed class DevelopPanelSurfaceTests
{
    [Fact]
    public void TheDevelopSlidersRestOnTheSidebarSurface()
    {
        var region = PanelRegionView.Build();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        var presets = new DevelopPresetsViewModel(
            new DevelopPresetStore(Path.Combine(Path.GetTempPath(), "df-develop-surface-" + Path.GetRandomFileName())),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );
        using var view = DevelopPanelView.Attach(region.DevelopHost, model, presets, _ => false, (_, _) => { });

        var slider = DevelopPanelView.SlidersForTest(region.DevelopHost).First();

        Assert.Equal(SurfaceLevel.Sidebar, slider.HostSurface);
    }
}
```

Run: `tools/test.sh --project editor DevelopPanelSurfaceTests`
Expected: PASS. Report "step one: the Develop sliders rest on Sidebar (rung 1), the cause is the Slider track colour" in your task report; the controller records it in the ledger as a ruling. If it FAILS, stop here and report the surface it found: the spec routes that case through a plan amendment, and nothing below applies.

- [ ] **Step 3: Write the failing Win32UI tests**

In `tests/Darkraise.Win32UI.Tests/SliderRebuildTests.cs`, add after `Vertical_Rail_UsesSurfaceSunken` (line 190):

```csharp
    [Theory]
    [InlineData(SurfaceLevel.Surface1)]
    [InlineData(SurfaceLevel.Surface2)]
    [InlineData(SurfaceLevel.Surface3)]
    [InlineData(SurfaceLevel.Raised)]
    [InlineData(SurfaceLevel.Overlay)]
    [InlineData(SurfaceLevel.Sunken)]
    [InlineData(SurfaceLevel.Sidebar)]
    public void Rail_OnARaisedOrRecessedHost_StepsOffTheHost(SurfaceLevel level)
    {
        var panel = new Panel { Surface = level };
        var slider = new Slider { Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(level), rail.Color);
        Assert.NotEqual(panel.GetPaintedBackground(), rail.Color);
    }

    [Theory]
    [InlineData(SurfaceLevel.None)]
    [InlineData(SurfaceLevel.Background)]
    [InlineData(SurfaceLevel.Base)]
    [InlineData(SurfaceLevel.Header)]
    public void Rail_OnThePageOrAHeader_KeepsSurfaceSunken(SurfaceLevel level)
    {
        var panel = new Panel { Surface = level };
        var slider = new Slider { Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 32));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.SurfaceSunken, rail.Color);
    }

    [Fact]
    public void Vertical_Rail_OnASidebar_StepsOffTheHost()
    {
        var panel = new Panel { Surface = SurfaceLevel.Sidebar };
        var slider = new Slider { Orientation = Orientation.Vertical, Value = 50 };
        panel.Add(slider);
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 200));

        var rail = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.HoverStepFor(SurfaceLevel.Sidebar), rail.Color);
    }
```

- [ ] **Step 4: Run them to verify they fail**

Run: `tools/test.sh --project win32ui SliderRebuildTests`
Expected: the seven `Rail_OnARaisedOrRecessedHost_StepsOffTheHost` rows and `Vertical_Rail_OnASidebar_StepsOffTheHost` FAIL (the rail is `SurfaceSunken`); the four `Rail_OnThePageOrAHeader_KeepsSurfaceSunken` rows PASS.

- [ ] **Step 5: Implement**

In `src/Darkraise.Win32UI/Controls/SurfaceStepping.cs`, after `IsOverlayFamily` add:

```csharp
    /// <summary>
    /// True when <paramref name="host"/> sits at rung 1 or above (the raised, recessed and overlay levels), where a
    /// recessed fill such as <c>SurfaceSunken</c> can land on the host's own colour.
    /// </summary>
    internal static bool IsAboveBaseRung(this SurfaceLevel host) => Rung(host) >= 1;
```

In `src/Darkraise.Win32UI/Controls/Slider.cs`, replace the horizontal rail line (492):

```csharp
        ctx.FillRoundedRect(trackLeft, trackY, trackWidth, TrackHeight, trackRadius, TrackColor);
```

and the vertical rail line (541):

```csharp
        ctx.FillRoundedRect(trackX, trackTop, TrackHeight, trackLength, trackRadius, TrackColor);
```

Add this member directly above `PaintTrackAndThumbHorizontal`:

```csharp
    // On the page the recessed rail reads as a groove. On a raised, recessed or overlay host it can be the host's
    // own colour (a Sidebar and SurfaceSunken are near-identical in both modes), so there it takes the host's
    // visible step instead, the same step an overlay hover fill takes.
    private Color TrackColor => HostSurface.IsAboveBaseRung() ? Tokens.HoverStepFor(HostSurface) : Tokens.SurfaceSunken;
```

In the `StepDotColor` doc comment (lines 896-897), replace `(legible against <c>SurfaceSunken</c>)` with `(legible against the track)`.

In `src/Darkraise.Win32UI/Controls/ModalDialog.cs`, replace lines 55-58:

```csharp
    // Card sizes to its content, clamped to these bounds (and to the window minus
    // a margin). Long content should host a ScrollViewer, which fills the capped
    // body height and scrolls.
```

with:

```csharp
    // Card sizes to its content, clamped to these bounds (and to the window minus
    // a margin). Long content should host a ScrollViewer, which fills the capped
    // body height and scrolls. A ScrollViewer with HugContent set instead takes
    // its content's height up to the cap, for a body that is usually short.
```

and replace lines 875-877:

```csharp
        // Measure the body. A ScrollViewer fills the finite height we offer (and
        // scrolls); natural content (Stack/Label/etc.) returns its own height, so
        // the card ends up exactly as tall as the content up to maxH.
```

with:

```csharp
        // Measure the body. A ScrollViewer fills the finite height we offer (and
        // scrolls), unless its HugContent is set, when it returns its content's
        // height up to the offer; natural content (Stack/Label/etc.) returns its own
        // height, so the card ends up exactly as tall as the content up to maxH.
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui SliderRebuildTests`
Expected: PASS, including the two existing `*_Rail_UsesSurfaceSunken` pins. If `Assert.NotEqual(panel.GetPaintedBackground(), …)` fails for `Raised` or `Overlay`, report the palette and level; do not weaken the assertion.

Run: `tools/test.sh --project win32ui Slider`
Expected: PASS.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/SurfaceStepping.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/SliderRebuildTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelSurfaceTests.cs
git add src/Darkraise.Win32UI/Controls/SurfaceStepping.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/ModalDialog.cs tests/Darkraise.Win32UI.Tests/SliderRebuildTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelSurfaceTests.cs
git commit -m "fix(win32ui): step the slider track off its host"
```

### Task 2: ValueField fill option and FormLayout pair name

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Controls/ValueField.cs:14-23`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/FormLayout.cs:40-49`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Controls/ValueFieldTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/FormLayoutTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `ValueField(ValueFormat format, bool fill = false)` and `FormLayout.PairName` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Append to the class in `tests/Darkraise.Imaging.Editor.Tests/Controls/ValueFieldTests.cs`:

```csharp
    [Fact]
    public void AFieldIsDefaultWidthUnlessItFills()
    {
        var fixedWidth = new ValueField(ValueFormat.Plain);
        Assert.True(fixedWidth.HasExplicitWidth);
        Assert.Equal(ValueField.DefaultWidth, fixedWidth.Width);

        Assert.False(new ValueField(ValueFormat.Plain, fill: true).HasExplicitWidth);
    }
```

Append to the class in `tests/Darkraise.Imaging.Editor.Tests/Dialogs/FormLayoutTests.cs`:

```csharp
    [Fact]
    public void APairIsNamedSoItsFixedWidthsCanBeTold()
    {
        var pair = FormLayout.Pair(new NumberInput(), "×", new NumberInput());
        Assert.Equal(FormLayout.PairName, pair.Name);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor ValueFieldTests`
Expected: build FAILS (no `fill` parameter, no `FormLayout.PairName`).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Controls/ValueField.cs`, replace the constructor's first lines:

```csharp
    public ValueField(ValueFormat format)
    {
        ValueFormat = format;
        ShowStepper = false;
        Width = DefaultWidth;
```

with:

```csharp
    /// <param name="fill">Leaves <see cref="Control.Width"/> unset, so a dialog's field column sizes the field.</param>
    public ValueField(ValueFormat format, bool fill = false)
    {
        ValueFormat = format;
        ShowStepper = false;
        if (!fill)
            Width = DefaultWidth;
```

In `src/Darkraise.Imaging.Editor/Dialogs/FormLayout.cs`, add above `Apply`:

```csharp
    /// <summary>The name <see cref="Pair"/> gives its row: the one place a dialog input keeps a fixed width.</summary>
    public const string PairName = "form-pair";
```

and in `Pair`, replace `var row = new Inline { Gap = StackGap.Sm };` with:

```csharp
        var row = new Inline { Gap = StackGap.Sm, Name = PairName };
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor ValueFieldTests` and `tools/test.sh --project editor FormLayoutTests`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Controls/ValueField.cs src/Darkraise.Imaging.Editor/Dialogs/FormLayout.cs tests/Darkraise.Imaging.Editor.Tests/Controls/ValueFieldTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/FormLayoutTests.cs
git add src/Darkraise.Imaging.Editor/Controls/ValueField.cs src/Darkraise.Imaging.Editor/Dialogs/FormLayout.cs tests/Darkraise.Imaging.Editor.Tests/Controls/ValueFieldTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/FormLayoutTests.cs
git commit -m "feat(editor): add field fill and pair name"
```

### Task 3: Dialog bodies hug their content

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogBodyTests.cs`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs:205-211`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs:145-148`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs:330-332`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs:211-214`

**Interfaces:**
- Consumes: none
- Produces: `DialogFixtures` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the fixtures and the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs`:

```csharp
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// Opens each editor dialog through the same static entry point the Surfaces demo page uses, on a window that is
/// never shown. Three of them build a private <see cref="ModalDialog"/> subclass, so the dialog is read back as
/// assignable rather than as the exact type.
/// </summary>
internal static class DialogFixtures
{
    internal static readonly string[] Names =
    [
        "Image Size",
        "Canvas Size",
        "Export As",
        "New Document",
        "Fill",
        "Rotate Canvas",
        "Gradient Editor",
        "Text Prompt",
    ];

    internal static TheoryData<string> All => new(Names);

    internal static ModalDialog Open(Window window, string name)
    {
        _ = Show(window, name, TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static Task Show(Window window, string name, CancellationToken ct) =>
        name switch
        {
            "Image Size" => ImageSizeDialog.ShowAsync(window, new ImageSizeViewModel(800, 600, 72), new FakeLayerEditPort(), _ => { }, ct),
            "Canvas Size" => CanvasSizeDialog.ShowAsync(window, new CanvasSizeViewModel(800, 600), new FakeLayerEditPort(), _ => { }, ct),
            "Export As" => ExportAsDialog.ShowAsync(
                window,
                new ExportAsViewModel(new FakeExportPort(), 1_000_000, delay: (_, _) => Task.CompletedTask),
                (_, _) => Task.FromResult<string?>(null),
                _ => { },
                ct: ct
            ),
            "New Document" => NewDocumentDialog.ShowAsync(window, new NewDocumentViewModel(null, null), ct),
            "Fill" => FillDialog.AskAsync(window, true, false, ct),
            "Rotate Canvas" => RotateArbitraryDialog.AskAsync(window, ct),
            "Gradient Editor" => GradientEditorDialog.EditAsync(
                window,
                new GradientStopModel(new ColorRgba(255, 0, 0, 255), new ColorRgba(0, 0, 255, 255)),
                ct
            ),
            "Text Prompt" => TextPromptDialog.ShowAsync(window, new TextPromptDialogViewModel("Save Preset", "Name", "", _ => null)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    internal static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
```

Create `tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogBodyTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// A dialog's card is as tall as its body. A plain <see cref="ScrollViewer"/> body fills whatever height the
/// dialog offers, which left the four scrolling dialogs as tall as the window with empty body below the last row.
/// </summary>
[Collection("ThemeManager")]
public sealed class DialogBodyTests
{
    [Theory]
    [InlineData("Image Size")]
    [InlineData("Canvas Size")]
    [InlineData("Export As")]
    [InlineData("New Document")]
    public void TheBodyScrollerHugsItsContent(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);
        Assert.True(Assert.IsType<ScrollViewer>(dialog.Content).HugContent);
    }

    [Fact]
    public void ImageSizeIsAsTallAsItsRowsNotAsTheOffer()
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, "Image Size");

        int height = dialog.Content!.Measure(new Size(440, 1000)).Height;

        Assert.True(height < 1000, $"the body measured {height} px against a 1000 px offer");
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor DialogBodyTests`
Expected: the four `TheBodyScrollerHugsItsContent` rows FAIL (`HugContent` false) and `ImageSizeIsAsTallAsItsRowsNotAsTheOffer` FAILS (1000).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs`, replace lines 205-211:

```csharp
        // ModalDialog sizes its card to the body and then caps it — 600 DIPs, and the host region less
        // a margin — but leaves ClipChildren false, so a body taller than that cap is arranged and
        // hit-tested PAST the card, beneath a footer that is a later sibling and therefore wins the hit
        // test. Nine rows exceed the cap in the region the shell leaves this dialog at ordinary window
        // sizes, which put "Resample image" and the filter combo it governs out of reach of both mouse
        // and keyboard. A scroll viewport fills the capped height instead of overflowing it.
        var viewport = new ScrollViewer();
```

with:

```csharp
        // ModalDialog sizes its card to the body and then caps it — 600 DIPs, and the host region less
        // a margin — but leaves ClipChildren false, so a body taller than that cap is arranged and
        // hit-tested PAST the card, beneath a footer that is a later sibling and therefore wins the hit
        // test. Nine rows exceed the cap in the region the shell leaves this dialog at ordinary window
        // sizes, which put "Resample image" and the filter combo it governs out of reach of both mouse
        // and keyboard. A scroll viewport scrolls the capped height instead of overflowing it, and
        // HugContent keeps it as short as its rows when they fit, rather than filling the window.
        var viewport = new ScrollViewer { HugContent = true };
```

In `CanvasSizeDialog.View.cs`, replace lines 145-148:

```csharp
        // Mirrors ImageSizeDialog's and NewDocumentDialog's own fix for the same defect: ModalDialog caps
        // its card height but leaves ClipChildren false, so a body taller than the cap is arranged and
        // hit-tested past the card, under the footer.
        var viewport = new ScrollViewer();
```

with:

```csharp
        // Mirrors ImageSizeDialog's and NewDocumentDialog's own fix for the same defect: ModalDialog caps
        // its card height but leaves ClipChildren false, so a body taller than the cap is arranged and
        // hit-tested past the card, under the footer. HugContent keeps the card as short as its rows.
        var viewport = new ScrollViewer { HugContent = true };
```

In `ExportAsDialog.View.cs`, replace lines 330-332:

```csharp
        // A scroll viewport, like Image Size's: a tall options pane must never be arranged under the
        // footer, which is the overlap the tour captured.
        var viewport = new ScrollViewer();
```

with:

```csharp
        // A scroll viewport, like Image Size's: a tall options pane must never be arranged under the
        // footer, which is the overlap the tour captured. HugContent keeps the card as short as its rows.
        var viewport = new ScrollViewer { HugContent = true };
```

In `NewDocumentDialog.View.cs`, replace lines 211-214:

```csharp
        // Mirrors ImageSizeDialog's own fix for the same defect: ModalDialog caps its card height but
        // leaves ClipChildren false, so a body taller than the cap is arranged and hit-tested past the
        // card, under the footer. Ten rows is enough to hit that at ordinary window sizes.
        var viewport = new ScrollViewer();
```

with:

```csharp
        // Mirrors ImageSizeDialog's own fix for the same defect: ModalDialog caps its card height but
        // leaves ClipChildren false, so a body taller than the cap is arranged and hit-tested past the
        // card, under the footer. Ten rows is enough to hit that at ordinary window sizes. HugContent
        // keeps the card as short as its rows when they fit.
        var viewport = new ScrollViewer { HugContent = true };
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Dialogs`
Expected: PASS, including the existing `ImageSizeDialogTests.ShowAsync_InASmallRegion_KeepsEveryRowInsideTheBody`.

- [ ] **Step 5: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogBodyTests.cs src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs
git add tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogFixtures.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/DialogBodyTests.cs src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs
git commit -m "fix(editor): hug short dialog bodies"
```

### Task 4: Canvas Size and New Document color pickers

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs:80`, `:97-106`, `:127-136`, `:142`, `:184-185`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs:114`, `:126-135`, `:150`, `:190-198`, `:208`, `:242-243`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.cs:26-28`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/NewDocumentDialogTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/CanvasSizeDialogTests.cs`

**Interfaces:**
- Consumes: none
- Produces: picker names `extensionColor` and `backgroundColor` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Dialogs/NewDocumentDialogTests.cs`, delete the `RaiseSubmitted` helper (its doc comment and body, lines 54-61), then replace the three tests `ChoosingCustomBackgroundRevealsTheHexFieldAndCommitsTheColour`, `ARejectedHexCommitLeavesTheColourUnchangedAndRevertsTheBox` and `SwitchingBackToWhiteHidesTheHexFieldAndRestoresTheKind` (lines 138-196) with:

```csharp
    [Fact]
    public async Task ChoosingCustomBackgroundEnablesThePickerAndCommitsTheColour()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        var picker = Find<ColorPicker>(dialog, p => p.Name == "backgroundColor");
        Assert.True(picker.Disabled);

        Find<ComboBox>(dialog, c => c.Name == "background").SelectedIndex = 2; // Custom
        Assert.False(picker.Disabled);

        picker.Value = new Color(0x33, 0x66, 0xcc);

        Assert.Equal(BackgroundFill.Color(NewDocumentDialog.ComposeBackgroundColor(0x33, 0x66, 0xcc)), vm.Background);
        RaiseClick(OkButton(dialog));
        Assert.True(await shown);
        Assert.Equal(BackgroundFillKind.Color, vm.CreateSpec().Background.Kind);
    }

    [Fact]
    public async Task TheCustomColourStartsWhiteAndThePickerShowsIt()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);

        Find<ComboBox>(dialog, c => c.Name == "background").SelectedIndex = 2; // Custom

        Assert.Equal(BackgroundFill.Color(0xFFFF_FFFF), vm.Background);
        Assert.Equal(new Color(0xFF, 0xFF, 0xFF), Find<ColorPicker>(dialog, p => p.Name == "backgroundColor").Value);
        RaiseClick(CancelButton(dialog));
        Assert.False(await shown);
    }

    [Fact]
    public async Task SwitchingBackToWhiteDisablesThePickerAndRestoresTheKind()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        var backgroundCombo = Find<ComboBox>(dialog, c => c.Name == "background");

        backgroundCombo.SelectedIndex = 2; // Custom
        backgroundCombo.SelectedIndex = 0; // back to White

        Assert.True(Find<ColorPicker>(dialog, p => p.Name == "backgroundColor").Disabled);
        Assert.Equal(BackgroundFill.White, vm.Background);
        RaiseClick(CancelButton(dialog));
        Assert.False(await shown);
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/Dialogs/CanvasSizeDialogTests.cs`, add these two lines directly below `namespace Darkraise.Imaging.Editor.Tests.Dialogs;`:

```csharp
using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;
```

and add to the class:

```csharp
    [Fact]
    public void TheExtensionColourIsShownFromTheStartAndDisabledUntilTheFillIsTicked()
    {
        using var window = new Window();
        var vm = new CanvasSizeViewModel(800, 600) { ExtensionColor = new ColorRgba(0x10, 0x20, 0x30, 255) };
        _ = CanvasSizeDialog.ShowAsync(window, vm, new FakeLayerEditPort(), _ => { }, TestContext.Current.CancellationToken);
        var content = (ContainerControl)Assert.IsType<ModalDialog>(window.Children[^1]).Content!;
        var picker = Descendants(content).OfType<ColorPicker>().Single(p => p.Name == "extensionColor");

        Assert.Equal(new Color(0x10, 0x20, 0x30), picker.Value);
        Assert.True(picker.Disabled);

        Descendants(content).OfType<CheckBox>().Single(c => c.Name == "fillExtension").IsChecked = true;
        Assert.False(picker.Disabled);

        picker.Value = new Color(0x40, 0x50, 0x60);
        Assert.Equal(new ColorRgba(0x40, 0x50, 0x60, 255), vm.ExtensionColor);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor NewDocumentDialogTests` and `tools/test.sh --project editor CanvasSizeDialogTests`
Expected: the four new tests FAIL (no `ColorPicker` named `backgroundColor` or `extensionColor`).

- [ ] **Step 3: Implement Canvas Size**

In `CanvasSizeDialog.View.cs`:

Replace line 80 `var extensionColorHex = new TextBox { Name = "extensionColorHex", Width = 100 };` with:

```csharp
        var extensionColor = new ColorPicker { Name = "extensionColor" };
```

In `SyncFields`, replace:

```csharp
            fillExtensionCheckbox.IsChecked = vm.FillExtension;
            // Mirrors NewDocumentDialog's own backgroundHex remarks: while extension fill is off,
            // vm.ExtensionColor is meaningless, so the box is left showing whatever colour was last
            // chosen instead of decoding a colour nothing is about to use.
            extensionColorHex.Enabled = vm.FillExtension;
            if (vm.FillExtension)
                extensionColorHex.Text = ColorMath.ToHex(
                    new Color(vm.ExtensionColor.R, vm.ExtensionColor.G, vm.ExtensionColor.B)
                );
```

with:

```csharp
            fillExtensionCheckbox.IsChecked = vm.FillExtension;
            // Shown whether or not the extension is filled, so the picker never opens blank; disabled
            // while it is not, because vm.ExtensionColor then reaches no command.
            extensionColor.Value = new Color(vm.ExtensionColor.R, vm.ExtensionColor.G, vm.ExtensionColor.B);
            extensionColor.Disabled = !vm.FillExtension;
```

Replace the commit block:

```csharp
        void CommitExtensionColorHex()
        {
            if (ColorMath.NormalizeHex(extensionColorHex.Text) is { } normalized && ColorMath.HexToColor(normalized) is { } color)
                vm.ExtensionColor = new ColorRgba(color.R, color.G, color.B, 255);
            else
                SyncFields(); // rejected edit: revert the box rather than leave garbage showing
        }
        extensionColorHex.Submitted += CommitExtensionColorHex;
        extensionColorHex.FocusLost += CommitExtensionColorHex;
```

with:

```csharp
        extensionColor.ValueChanged += c => vm.ExtensionColor = new ColorRgba(c.R, c.G, c.B, 255);
```

Replace `body.Add(new Field { Label = "Extension color", Input = extensionColorHex });` with:

```csharp
        body.Add(new Field { Label = "Extension color", Input = extensionColor });
```

In `dialog.Closed`, delete the two lines `extensionColorHex.Submitted -= CommitExtensionColorHex;` and `extensionColorHex.FocusLost -= CommitExtensionColorHex;`.

- [ ] **Step 4: Implement New Document**

In `NewDocumentDialog.View.cs`:

Replace line 114 `var backgroundHex = new TextBox { Name = "backgroundHex", Width = 100 };` with:

```csharp
        var backgroundColor = new ColorPicker { Name = "backgroundColor", Value = new Color(0xFF, 0xFF, 0xFF) };
```

Replace the `SyncBackgroundHex` comment and method:

```csharp
        // The hex field only ever reflects vm.Background when its Kind is already Custom — while White
        // or Transparent is selected, vm.Background.ColorBgra is meaningless (both are always 0) so the
        // box is left showing whatever custom colour was last chosen instead of decoding that zero.
        void SyncBackgroundHex()
        {
            bool custom = vm.Background.Kind == BackgroundFillKind.Color;
            backgroundHex.Enabled = custom;
            if (custom)
                backgroundHex.Text = ColorMath.ToHex(DecomposeBackgroundColor(vm.Background.ColorBgra));
        }
```

with:

```csharp
        // The picker only ever reflects vm.Background when its Kind is already Custom — while White or
        // Transparent is selected, vm.Background.ColorBgra is meaningless (both are always 0), so the
        // picker keeps the custom colour last chosen, disabled, instead of decoding that zero.
        void SyncBackgroundColor()
        {
            bool custom = vm.Background.Kind == BackgroundFillKind.Color;
            backgroundColor.Disabled = !custom;
            if (custom)
                backgroundColor.Value = DecomposeBackgroundColor(vm.Background.ColorBgra);
        }
```

In `SyncFields`, replace `SyncBackgroundHex();` with `SyncBackgroundColor();`.

Replace the commit block:

```csharp
        void CommitBackgroundHex()
        {
            if (ColorMath.NormalizeHex(backgroundHex.Text) is { } normalized && ColorMath.HexToColor(normalized) is { } color)
                vm.Background = BackgroundFill.Color(ComposeBackgroundColor(color.R, color.G, color.B));
            else
                SyncBackgroundHex(); // rejected edit: revert the box rather than leave garbage showing
        }
        backgroundHex.Submitted += CommitBackgroundHex;
        backgroundHex.FocusLost += CommitBackgroundHex;
```

with:

```csharp
        backgroundColor.ValueChanged += c =>
        {
            if (vm.Background.Kind == BackgroundFillKind.Color)
                vm.Background = BackgroundFill.Color(ComposeBackgroundColor(c.R, c.G, c.B));
        };
```

Replace `body.Add(new Field { Label = "Custom color", Input = backgroundHex });` with:

```csharp
        body.Add(new Field { Label = "Custom color", Input = backgroundColor });
```

In `dialog.Closed`, delete `backgroundHex.Submitted -= CommitBackgroundHex;` and `backgroundHex.FocusLost -= CommitBackgroundHex;`.

In `NewDocumentDialog.cs`, replace the `DecomposeBackgroundColor` summary:

```csharp
    /// <summary>The inverse of <see cref="ComposeBackgroundColor"/>, for rendering a stored custom
    /// colour back onto the hex field after a commit, a preset seed, or a rejected edit's revert.</summary>
```

with:

```csharp
    /// <summary>The inverse of <see cref="ComposeBackgroundColor"/>, for showing a stored custom colour
    /// in the background picker after a commit or a preset seed.</summary>
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Dialogs`
Expected: PASS.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/NewDocumentDialogTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/CanvasSizeDialogTests.cs
git add src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/NewDocumentDialogTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/CanvasSizeDialogTests.cs
git commit -m "fix(editor): show size dialog colors in pickers"
```

### Task 5: Gradient Editor opens filled

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/GradientEditorDialogTests.cs`
- Modify: `src/Darkraise.Imaging.Editor/Panels/GradientStopStrip.cs:146-151`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/GradientEditorDialog.cs:3-7`, `:52-161`, `:189-222`

**Interfaces:**
- Consumes: `ValueField(ValueFormat, bool fill)` (Task 2), `DialogFixtures.Descendants` (Task 3)
- Produces: `GradientStopStrip.Select(GradientStopId id)` and the `stopColor` picker (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Dialogs/GradientEditorDialogTests.cs`:

```csharp
using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;

public sealed class GradientEditorDialogTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba Blue = new(0, 0, 255, 255);

    private static ModalDialog Open(Window window, out Task<GradientStopModel?> edited)
    {
        edited = GradientEditorDialog.EditAsync(window, new GradientStopModel(Red, Blue), TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static T Find<T>(ModalDialog dialog, string name)
        where T : Control => DialogFixtures.Descendants(dialog.Content!).OfType<T>().Single(c => c.Name == name);

    private static Button ButtonIn(Control root, string text) =>
        DialogFixtures.Descendants(root).OfType<Button>().Single(b => b.Text == text);

    /// <summary>Raises <see cref="Control.Click"/> as a real click would; the field-like event can only be
    /// raised from inside <see cref="Control"/>.</summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    [Fact]
    public void TheFirstColorStopIsSelectedWhenItOpens()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        Assert.Equal(new Color(255, 0, 0), Find<ColorPicker>(dialog, "stopColor").Value);
        Assert.Equal(0, Find<ValueField>(dialog, "position").Value);
    }

    [Fact]
    public void ApplyToStopSitsWithTheFieldsAndTheFooterKeepsCancelAndOk()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        var footer = DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Select(b => b.Text).ToArray();
        Assert.Equal(new[] { "Cancel", "OK" }, footer);
        Assert.NotNull(ButtonIn(dialog.Content!, "Apply to stop"));
    }

    [Fact]
    public async Task AColorAppliedToTheStopIsWhatOkReturns()
    {
        using var window = new Window();
        var dialog = Open(window, out var edited);

        Find<ColorPicker>(dialog, "stopColor").Value = new Color(0, 255, 0);
        RaiseClick(ButtonIn(dialog.Content!, "Apply to stop"));
        RaiseClick(ButtonIn(dialog.Footer!, "OK"));

        var result = Assert.IsType<GradientStopModel>(await edited);
        Assert.Equal(new ColorRgba(0, 255, 0, 255), result.Colors.Stops[0].Value);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor GradientEditorDialogTests`
Expected: FAIL (no `stopColor` picker; "Apply to stop" is in the footer).

- [ ] **Step 3: Implement the strip's public selection**

In `src/Darkraise.Imaging.Editor/Panels/GradientStopStrip.cs`, add above the private `Select(GradientStopId? id, bool alpha)`:

```csharp
    /// <summary>Selects colour stop <paramref name="id"/>, as a click on it would.</summary>
    public void Select(GradientStopId id)
    {
        Select(id, alpha: false);
        Invalidate();
    }
```

- [ ] **Step 4: Implement the dialog**

In `src/Darkraise.Imaging.Editor/Dialogs/GradientEditorDialog.cs`, the usings sit inside the namespace; make them:

```csharp
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
```

Replace everything from `var positionInput = new NumberInput` through `dialog.Content = body;` with:

```csharp
        var positionInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "position",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 0,
        };
        var midpointInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "midpoint",
            ShowStepper = true,
            Min = 1,
            Max = 99,
            Value = 50,
        };
        var colorPicker = new ColorPicker { Name = "stopColor" };
        var alphaInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "alpha",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 100,
        };

        // With the fields it applies rather than in the footer, whose buttons close the dialog.
        var apply = new Button { Text = "Apply to stop" };
        var applyRow = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm) { Justify = StackJustify.End },
        };
        applyRow.Add(apply);

        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, ThemeManager.Current.SpacingSm) };
        body.Add(strip);
        body.Add(new Field { Label = "Position", Input = positionInput });
        body.Add(new Field { Label = "Midpoint", Input = midpointInput });
        body.Add(new Field { Label = "Color", Input = colorPicker });
        body.Add(new Field { Label = "Opacity", Input = alphaInput });
        body.Add(applyRow);
        FormLayout.Apply(body);
        dialog.Content = body;
```

In `SyncFields`, replace `colorHex.Text = $"{stop.Value.R:X2}{stop.Value.G:X2}{stop.Value.B:X2}";` with:

```csharp
                        colorPicker.Value = new Color(stop.Value.R, stop.Value.G, stop.Value.B);
```

Replace `strip.SelectionChanged += SyncFields;` with:

```csharp
        strip.SelectionChanged += SyncFields;
        // A stop selected from the start, so every field opens filled rather than blank.
        strip.Select(working.Colors.Stops[0].Id);
```

In `ApplyFields`, replace:

```csharp
                if (TryParseHex(colorHex.Text, out var parsed))
                    working.Colors.SetValue(id, parsed);
```

with:

```csharp
                var picked = colorPicker.Value;
                working.Colors.SetValue(id, new ColorRgba(picked.R, picked.G, picked.B, 255));
```

In the footer block, delete `var apply = new Button { Text = "Apply to stop" };` and `footer.Add(apply);` (keep `apply.Click += ApplyFields;`, `footer.Add(cancel);`, `footer.Add(ok);`).

Delete the whole `TryParseHex` method.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Dialogs`
Expected: PASS. Then `tools/test.sh --project editor GradientStop` — Expected: PASS.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Panels/GradientStopStrip.cs src/Darkraise.Imaging.Editor/Dialogs/GradientEditorDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/GradientEditorDialogTests.cs
git add src/Darkraise.Imaging.Editor/Panels/GradientStopStrip.cs src/Darkraise.Imaging.Editor/Dialogs/GradientEditorDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/GradientEditorDialogTests.cs
git commit -m "fix(editor): open the gradient editor filled"
```

### Task 6: Rotate Canvas angle dial

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/RotateArbitraryDialogTests.cs`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/RotateArbitraryDialog.cs:3-5`, `:40-43`, `:59`

**Interfaces:**
- Consumes: `ValueField(ValueFormat, bool fill)` (Task 2), `DialogFixtures.Descendants` (Task 3)
- Produces: the `angleDial` and `angle` names (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Dialogs/RotateArbitraryDialogTests.cs`:

```csharp
using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class RotateArbitraryDialogTests
{
    private static ModalDialog Open(Window window, out Task<double?> asked)
    {
        asked = RotateArbitraryDialog.AskAsync(window, TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static T Find<T>(ModalDialog dialog, string name)
        where T : Control => DialogFixtures.Descendants(dialog.Content!).OfType<T>().Single(c => c.Name == name);

    /// <summary>Raises <see cref="Control.Click"/> as a real click would; the field-like event can only be
    /// raised from inside <see cref="Control"/>.</summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    [Fact]
    public void TurningTheDialMovesTheField()
    {
        using var window = new Window();
        var dialog = Open(window, out _);

        Find<AngleSlider>(dialog, "angleDial").ValueDegrees = 90;

        Assert.Equal(90, Find<ValueField>(dialog, "angle").Value);
    }

    [Fact]
    public async Task ATypedNegativeAngleTurnsTheDialAndIsReturnedAsTyped()
    {
        using var window = new Window();
        var dialog = Open(window, out var asked);
        var field = Find<ValueField>(dialog, "angle");

        field.Value = -45;

        Assert.Equal(315f, Find<AngleSlider>(dialog, "angleDial").ValueDegrees);
        Assert.Equal(-45, field.Value);
        RaiseClick(DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Single(b => b.Text == "OK"));
        Assert.Equal(-45, await asked);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor RotateArbitraryDialogTests`
Expected: FAIL (no `AngleSlider` named `angleDial`).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Dialogs/RotateArbitraryDialog.cs`, make the usings (inside the namespace):

```csharp
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
```

Replace:

```csharp
        var angleInput = new NumberInput { Value = 0 };
        var angleField = new Field { Label = "Angle (degrees)", Input = angleInput };
```

with:

```csharp
        var angleDial = new AngleSlider { Name = "angleDial", Compact = true };
        var angleInput = new ValueField(ValueFormat.Degrees, fill: true)
        {
            Name = "angle",
            ShowStepper = true,
            Value = 0,
        };
        // The dial normalises to [0, 360) and the field does not, so each echo is guarded: a typed -45
        // must stay -45 rather than come back from the dial as 315.
        bool syncing = false;
        angleDial.ValueChanged += degrees =>
        {
            if (syncing)
                return;
            syncing = true;
            try
            {
                angleInput.Value = degrees;
            }
            finally
            {
                syncing = false;
            }
        };
        angleInput.ValueChanged += value =>
        {
            if (syncing)
                return;
            syncing = true;
            try
            {
                angleDial.ValueDegrees = (float)value;
            }
            finally
            {
                syncing = false;
            }
        };
        // The field sits in a vertically centred column of its own: as a direct child of the row it would be
        // stretched to the dial's height.
        var fieldColumn = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, 0) { Justify = StackJustify.Center },
            Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0),
        };
        fieldColumn.Add(angleInput);
        var angleRow = new DockPanel { LastChildFill = true };
        angleRow.Add(angleDial);
        angleRow.SetDock(angleDial, DockPosition.Left);
        angleRow.Add(fieldColumn);
        var angleField = new Field { Label = "Angle", Input = angleRow };
```

`captured = angleInput.Value;` in the OK handler stays as it is.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Dialogs`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Dialogs/RotateArbitraryDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/RotateArbitraryDialogTests.cs
git add src/Darkraise.Imaging.Editor/Dialogs/RotateArbitraryDialog.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/RotateArbitraryDialogTests.cs
git commit -m "feat(editor): pair rotate angle with a dial"
```

### Task 7: Strip chip always and Develop-mode rebuild

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs:95-276` (class `Root`), `:1153-1154` (`AddSeparator`)
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs:33-45`, `:215`, `:402`, `:510`, `:513`

**Interfaces:**
- Consumes: none
- Produces: `NewSeparator()` (Contracts); the options strip is always the band's last child, named `OptionsStripName`

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`:

Replace the test at lines 32-45:

```csharp
    [Fact]
    public void TheBarIsEmptyForAToolWithNoOptions()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        // Populated first so the later emptiness is a rebuild's RESULT, not just the bar's starting
        // state — Move (the manager's own starting tool) has no options either, so asserting Empty
        // straight after Build would pass even against a bar that never rebuilds at all.
        manager.Select(ToolId.Brush);

        manager.Select(ToolId.Hand);

        Assert.Empty(bar.Root.Children);
    }
```

with:

```csharp
    [Fact]
    public void AToolWithNoOptionsShowsOnlyItsChip()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        // Populated first so the chip-only strip is a rebuild's RESULT, not just the bar's starting state.
        manager.Select(ToolId.Brush);

        manager.Select(ToolId.Hand);

        AssertChipOnly(bar);
    }
```

Replace the `Assert.Empty(bar.Root.Children);` lines at 215, 402 and 510 with `AssertChipOnly(bar);`.

Below `private static Inline OptionsOf(ToolOptionsBar bar) => (Inline)bar.Root.Children[^1];` (line 513) add:

```csharp
    private static void AssertChipOnly(ToolOptionsBar bar) =>
        Assert.Equal(ToolOptionsBarView.ToolChipName, Assert.Single(OptionsOf(bar).Children).Name);

    private static Control StripOf(ToolOptionsBar bar) =>
        bar.Root.Children.Single(c => c.Name == ToolOptionsBarView.OptionsStripName);

    public static TheoryData<ToolId> EveryTool => new(Enum.GetValues<ToolId>());

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void EveryToolsStripStartsWithItsChip(ToolId id)
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(id);

        Assert.Equal(ToolOptionsBarView.ToolChipName, OptionsOf(bar).Children[0].Name);
    }

    [Fact]
    public void AFixedAutoSelectLeavesTheMoveToolItsChip()
    {
        var manager = new ToolManager(
            new CommandDispatcher(),
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.None)
        );
        manager.Attach();
        Assert.True(Assert.IsType<MoveOptionsViewModel>(manager.Active.Options).AutoSelectFixed);

        var bar = ToolOptionsBarView.Build(manager);

        AssertChipOnly(bar);
    }

    private static (ToolManager Manager, ToolOptionsBar Bar, FakeEditorDocuments Docs, EditorDocument Doc) WithADocument()
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        var doc = new EditorDocument(new FakeDocumentSurface(), "a", post: a => a());
        docs.Add(doc);
        var bar = ToolOptionsBarView.Build(manager, viewSwitch: new DocumentViewSwitch(docs, _ => { }));
        return (manager, bar, docs, doc);
    }

    [Fact]
    public void DevelopModeEmptiesTheStripAndLayersModeRestoresIt()
    {
        var (manager, bar, _, doc) = WithADocument();
        manager.Select(ToolId.Brush);

        doc.ViewMode = DocumentViewMode.Develop;

        Assert.Empty(((ContainerControl)StripOf(bar)).Children);
        Assert.Contains(
            ToolOptionsBarView.ControlsForTest<Button>(bar),
            b => b.Text == ToolOptionsBarView.DevelopCommitText && b.Visible
        );

        doc.ViewMode = DocumentViewMode.Layers;

        Assert.Equal(ToolOptionsBarView.ToolChipName, ((ContainerControl)StripOf(bar)).Children[0].Name);
        Assert.Equal(3, ToolOptionsBarView.SliderCountForTest(bar));
    }

    [Fact]
    public void OnlyTheActiveDocumentsViewModeRebuildsTheStrip()
    {
        var (manager, bar, docs, first) = WithADocument();
        manager.Select(ToolId.Brush);
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "b", post: a => a()));
        var strip = StripOf(bar);

        first.ViewMode = DocumentViewMode.Develop;

        Assert.Same(strip, StripOf(bar));
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor ToolOptionsBarViewTests`
Expected: FAIL: the four rewritten tests (Hand has no chip), `EveryToolsStripStartsWithItsChip` for Eyedropper, Hand and Zoom (Shapes already shows its chip, because it has a view model), `AFixedAutoSelectLeavesTheMoveToolItsChip`, and `DevelopModeEmptiesTheStripAndLayersModeRestoresIt`. `OnlyTheActiveDocumentsViewModeRebuildsTheStrip` is a regression guard for the new subscription and passes today (nothing rebuilds on a view mode); it is not expected to fail.

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`, in the `Root` class remarks, replace:

```csharp
    /// the canvas below loses. Left unpinned, switching to a tool with no options would empty it out and —
```

with:

```csharp
    /// the canvas below loses. Left unpinned, entering Develop, which empties the options, would shrink it and —
```

Add a field after `private Attachment? _switcherAttachment;`:

```csharp
        private EditorDocument? _watched;
```

Replace the code from `public Root(` through the closing brace of `Rebuild()` (the method ends just before `private static bool IsSelectionTool`) with:

```csharp
        public Root(
            ToolManager tools,
            IGestureOptionsSource? gesture,
            IFontCatalogPort? fonts,
            Action? returnFocus,
            Action<GradientOptionsViewModel>? editGradient,
            DocumentViewSwitch? viewSwitch
        )
        {
            _tools = tools;
            _gesture = gesture;
            _fonts = fonts;
            _returnFocus = returnFocus;
            _editGradient = editGradient;
            _viewSwitch = viewSwitch;
            // The GUI layout check exempts the band by this name: it clips its content on purpose.
            Name = "options-band";
            // DockPanel's own default, restated because Rebuild depends on it: the options container is
            // added LAST and so is the child that fills whatever the switcher left.
            LastChildFill = true;
            Height = MeasureStripHeight();
            Watch(_viewSwitch?.Documents.Active);
            Rebuild();
            _tools.ActiveChanged += OnActiveChanged;
            if (_gesture is not null)
                _gesture.OptionsChanged += OnActiveChanged;
            // A tab switch changes WHICH workspace the switcher must follow, not just what it shows, so
            // the strip is rebuilt rather than re-read: the segment's subscription has to move with it.
            if (_viewSwitch is not null)
                _viewSwitch.Documents.ActiveChanged += OnDocumentsActiveChanged;
        }

        public void Detach()
        {
            _tools.ActiveChanged -= OnActiveChanged;
            if (_gesture is not null)
                _gesture.OptionsChanged -= OnActiveChanged;
            if (_viewSwitch is not null)
                _viewSwitch.Documents.ActiveChanged -= OnDocumentsActiveChanged;
            Watch(null);
            DisposeOptionAttachments();
            _switcherAttachment?.Dispose();
            _switcherAttachment = null;
        }

        // Pinning Height stops the CANVAS from moving, but says nothing about a tool whose options
        // outgrow this band — Inline centres its children on the cross axis, so without this a strip
        // too tall for the reserved height would paint outside it in both directions, over the tab
        // strip above and the canvas below, rather than simply being cropped to the band it was given.
        protected override bool ClipsContent => true;

        private void OnActiveChanged(object? sender, EventArgs e) => Rebuild();

        private void OnDocumentsActiveChanged(object? sender, EventArgs e)
        {
            Watch(_viewSwitch?.Documents.Active);
            Rebuild();
        }

        private void Watch(EditorDocument? document)
        {
            if (ReferenceEquals(_watched, document))
                return;
            if (_watched is not null)
                _watched.PropertyChanged -= OnWatchedChanged;
            _watched = document;
            if (_watched is not null)
                _watched.PropertyChanged += OnWatchedChanged;
        }

        // Only the options are rebuilt: the switcher's own click sets the view mode synchronously, and
        // removing the switcher here would dispose the control whose handler is still running.
        private void OnWatchedChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EditorDocument.ViewMode))
                RebuildOptions();
        }

        private void Rebuild()
        {
            DisposeOptionAttachments();
            _switcherAttachment?.Dispose();
            _switcherAttachment = null;
            foreach (var child in Children.ToArray())
                Remove(child);

            var workspace = _viewSwitch?.Documents.Active;

            // FIRST, and before the options: DockLayout consumes space in child order, so the switcher
            // has to claim its width before the filling child is handed the remainder. No document, no
            // switcher — there is no view to switch, and an empty window says so better than a greyed
            // control would, the same principle DevelopCommandRegistrar's predicate follows.
            if (_viewSwitch is { } viewSwitch && workspace is not null)
            {
                // Its own container rather than the bare SegmentedControl: a Right dock is handed the
                // band's FULL height, which would stretch a control designed at FontSize.Sm, whereas an
                // Inline centres it. The padding is the gap to the options on its left, which
                // DockLayout — unlike StackLayout — provides no spacing of its own for.
                var group = new Inline { Name = ViewSwitcherGroupName, Padding = new Padding(Tokens.SpacingLg, 0, 0, 0) };
                SetDock(group, DockPosition.Right);
                Add(group);
                _switcherAttachment = BuildViewSwitcher(group, workspace, viewSwitch.Invoke);
            }

            // Added last, so LastChildFill gives it the band minus the switcher.
            Add(BuildOptions(workspace));
        }

        private void RebuildOptions()
        {
            DisposeOptionAttachments();
            foreach (var child in Children.Where(c => c.Name == OptionsStripName).ToArray())
                Remove(child);
            // Still the last child, so LastChildFill still hands it the band minus the switcher.
            Add(BuildOptions(_viewSwitch?.Documents.Active));
        }

        private void DisposeOptionAttachments()
        {
            _optionsAttachment?.Dispose();
            _optionsAttachment = null;
            _modeAttachment?.Dispose();
            _modeAttachment = null;
        }

        private OptionsStrip BuildOptions(EditorDocument? workspace)
        {
            // The tool's own controls go into one child of this strip rather than straight into it, so
            // that the switcher can be pushed to the far end: Justify spreads CHILDREN, and with the
            // options loose in the band it would spread those apart instead.
            var options = new OptionsStrip { Gap = StackGap.Lg, Name = OptionsStripName };
            options.Padding = new Padding(Tokens.SpacingMd, 0, Tokens.SpacingMd, 0);

            // Develop has no tools: the band keeps the switcher, with Reset and Edit in Editor beside it, and
            // nothing that would act on the layers the develop view hides.
            if (workspace?.ViewMode == DocumentViewMode.Develop)
                return options;

            // A live modal gesture owns the whole band, the mode buttons included: Ctrl+T overrides
            // whatever the rail has highlighted, and a combine mode left standing there would go on
            // offering to change the very selection the transform is in the middle of moving.
            var gestureOptions = _gesture?.Options;
            var shownOptions = gestureOptions ?? _tools.Active.Options;
            // A fixed Auto-Select has nothing to offer, so the Move tool shows its chip alone.
            if (shownOptions is MoveOptionsViewModel { AutoSelectFixed: true })
                shownOptions = null;
            bool showsModes = gestureOptions is null && IsSelectionTool(_tools.Active.Id);

            // The four boolean modes come FIRST and belong to every selection tool, so they are built
            // from ToolManager.SelectionModes rather than from the active tool's own options — a
            // selection's combine mode is a property of the selection, not of whichever tool is drawing
            // it, and Photoshop carries it across a tool switch.
            if (showsModes)
            {
                _modeAttachment = BuildModeStrip(options, _tools.SelectionModes);
                if (shownOptions is not null)
                    AddSeparator(options);
            }

            _optionsAttachment = shownOptions switch
            {
                // Before the BrushOptionsViewModel arm, deliberately: CloneOptionsViewModel derives
                // from it, and a type-pattern switch takes the first arm that matches — the base arm
                // would swallow the clone stamp and its two toggles would never be built.
                CloneOptionsViewModel clone => BuildCloneStrip(options, clone),
                SpotHealOptionsViewModel heal => BuildSpotHealStrip(options, heal),
                BrushOptionsViewModel brush => BuildBrushStrip(options, brush),
                WandOptionsViewModel wand => BuildWandStrip(options, wand),
                CropOptionsViewModel crop => BuildCropStrip(options, crop),
                MoveOptionsViewModel move => BuildMoveStrip(options, move),
                TextOptionsViewModel text => BuildTextStrip(options, text, _fonts, _returnFocus),
                TransformOptionsViewModel transform => BuildTransformStrip(options, transform),
                BucketOptionsViewModel bucket => BuildBucketStrip(options, bucket),
                GradientOptionsViewModel gradient => BuildGradientStrip(options, gradient, _editGradient),
                _ => null,
            };

            // The tool chip names whose options these are (v0.32, §3.2), on every rail tool's strip, so the
            // band is never blank while a tool is active. A gesture's strip has no chip: the gesture is not
            // the rail tool, and naming the rail tool there would be wrong.
            if (gestureOptions is null)
            {
                options.Insert(0, BuildToolChip(_tools.Active.Id));
                if (options.Children.Count > 1)
                    options.Insert(1, NewSeparator());
            }
            return options;
        }
```

Replace `AddSeparator`:

```csharp
    private static void AddSeparator(Inline root) =>
        root.Add(new Divider { Orientation = Orientation.Vertical, Height = SeparatorHeight });
```

with:

```csharp
    private static void AddSeparator(Inline root) => root.Add(NewSeparator());

    private static Divider NewSeparator() => new() { Orientation = Orientation.Vertical, Height = SeparatorHeight };
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor ToolOptionsBar`
Expected: PASS (including `SeparatorsSplitTheBrushGroups`, still two dividers, and `TheStripStartsWithTheToolsNameAndIsPaddedOffTheEdge`).

Run: `tools/test.sh --project editor Develop`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git add src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git commit -m "feat(editor): always chip the strip; clear Develop"
```

### Task 8: Shapes options strip

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs` (the `shownOptions switch` in `BuildOptions`, a new `BuildShapesStrip` and `AddSwitchedColor`)
- Modify: `src/Darkraise.Imaging.Editor/Tools/ShapeOptionsViewModel.cs:17-20`
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`

**Interfaces:**
- Consumes: `NewSeparator()` (Task 7)
- Produces: `AddSwitchedColor` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`, add these lines directly below `namespace Darkraise.Imaging.Editor.Tests;`:

```csharp
using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;
using ShapeKind = Darkraise.Imaging.Vector.ShapeKind;
```

Add to the class:

```csharp
    [Fact]
    public void TheShapesStripDrivesItsOptionsAndFollowsThemBack()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Shapes);
        var shapes = Assert.IsType<ShapeOptionsViewModel>(manager.Active.Options);
        var kind = Assert.Single(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));
        var strokeWidth = ToolOptionsBarView.ControlsForTest<ValueField>(bar)[0];

        kind.SelectedIndex = 1;
        CheckBoxNamed(bar, "Stroke").IsChecked = true;
        strokeWidth.Value = 5;
        ToolOptionsBarView.ControlsForTest<ColorPicker>(bar)[0].Value = new Color(10, 20, 30);

        Assert.Equal(ShapeKind.Ellipse, shapes.Kind);
        Assert.True(shapes.HasStroke);
        Assert.Equal(5, shapes.StrokeWidth);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), shapes.Fill);

        shapes.Kind = ShapeKind.Line;
        shapes.HasFill = false;
        shapes.StrokeWidth = 8;

        Assert.Equal(2, kind.SelectedIndex);
        Assert.False(CheckBoxNamed(bar, "Fill").IsChecked);
        Assert.Equal(8, strokeWidth.Value);
    }

    [Fact]
    public void TheCornerRadiusShowsOnlyForARectangle()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Shapes);
        var shapes = (ShapeOptionsViewModel)manager.Active.Options!;
        var radiusGroup = ToolOptionsBarView.ControlsForTest<ValueField>(bar)[1].Parent!;
        var radiusDivider = OptionsOf(bar).Children[^2];
        Assert.True(radiusGroup.Visible);

        shapes.Kind = ShapeKind.Line;
        Assert.False(radiusGroup.Visible);
        Assert.False(radiusDivider.Visible);

        shapes.Kind = ShapeKind.Ellipse;
        Assert.False(radiusGroup.Visible);

        shapes.Kind = ShapeKind.Rectangle;
        Assert.True(radiusGroup.Visible);
        Assert.True(radiusDivider.Visible);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor ToolOptionsBarViewTests`
Expected: the two new tests FAIL (the Shapes strip holds only its chip).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`, add below `using Color = Darkraise.Win32UI.Graphics.Color;`:

```csharp
using ShapeKind = Darkraise.Imaging.Vector.ShapeKind;
```

In `BuildOptions`'s `shownOptions switch`, add before `_ => null,`:

```csharp
                ShapeOptionsViewModel shapes => BuildShapesStrip(options, shapes),
```

Add after `BuildBucketStrip`:

```csharp
    private static readonly ShapeKind[] ShapeKindOrder = [ShapeKind.Rectangle, ShapeKind.Ellipse, ShapeKind.Line];

    /// <summary>
    /// FR-TXT-07's options, bound the same two ways the brush sliders are. The corner radius shows only for a
    /// rectangle, the one kind it changes, and its divider goes with it so Ellipse and Line do not end on one.
    /// </summary>
    private static Attachment BuildShapesStrip(Inline root, ShapeOptionsViewModel shapes)
    {
        var kind = new SegmentedControl { SizeVariant = FontSize.Sm };
        foreach (var value in ShapeKindOrder)
            kind.AddItem(value.ToString());
        kind.SelectedIndex = Array.IndexOf(ShapeKindOrder, shapes.Kind);
        kind.SelectionChanged += index =>
        {
            if (index >= 0 && index < ShapeKindOrder.Length)
                shapes.Kind = ShapeKindOrder[index];
        };
        AddLabelled(root, "Shape", kind);
        AddSeparator(root);

        var (hasFill, fill) = AddSwitchedColor(
            root,
            "Fill",
            shapes.HasFill,
            shapes.Fill,
            v => shapes.HasFill = v,
            c => shapes.Fill = c
        );
        var (hasStroke, stroke) = AddSwitchedColor(
            root,
            "Stroke",
            shapes.HasStroke,
            shapes.Stroke,
            v => shapes.HasStroke = v,
            c => shapes.Stroke = c
        );
        var strokeWidth = AddNumber(
            root,
            "Stroke width",
            shapes.StrokeWidth,
            v => shapes.StrokeWidth = v,
            new ValueFormat("px", 1),
            ShapeOptionsViewModel.MinStrokeWidth,
            ShapeOptionsViewModel.MaxStrokeWidth
        );

        var radiusDivider = NewSeparator();
        root.Add(radiusDivider);
        var radius = AddNumber(
            root,
            "Corner radius",
            shapes.CornerRadius,
            v => shapes.CornerRadius = v,
            ValueFormat.Pixels,
            0,
            ShapeOptionsViewModel.MaxCornerRadius
        );
        var radiusGroup = radius.Parent!;
        void ShowRadius()
        {
            radiusDivider.Visible = shapes.SupportsCornerRadius;
            radiusGroup.Visible = shapes.SupportsCornerRadius;
        }
        ShowRadius();

        void OnShapesPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ShapeOptionsViewModel.Kind):
                    kind.SelectedIndex = Array.IndexOf(ShapeKindOrder, shapes.Kind);
                    ShowRadius();
                    break;
                case nameof(ShapeOptionsViewModel.HasFill):
                    hasFill.IsChecked = shapes.HasFill;
                    break;
                case nameof(ShapeOptionsViewModel.Fill):
                    fill.Value = ToColor(shapes.Fill);
                    break;
                case nameof(ShapeOptionsViewModel.HasStroke):
                    hasStroke.IsChecked = shapes.HasStroke;
                    break;
                case nameof(ShapeOptionsViewModel.Stroke):
                    stroke.Value = ToColor(shapes.Stroke);
                    break;
                case nameof(ShapeOptionsViewModel.StrokeWidth):
                    strokeWidth.Value = shapes.StrokeWidth;
                    break;
                case nameof(ShapeOptionsViewModel.CornerRadius):
                    radius.Value = shapes.CornerRadius;
                    break;
            }
        }

        shapes.PropertyChanged += OnShapesPropertyChanged;
        return new Attachment(() => shapes.PropertyChanged -= OnShapesPropertyChanged);
    }

    /// <summary>
    /// A colour that can be switched off: the check box says whether it is used, the swatch beside it picks it.
    /// "No fill" is a real answer a colour alone cannot express (<see cref="ShapeOptionsViewModel"/>'s remarks).
    /// </summary>
    private static (CheckBox Toggle, ColorPicker Picker) AddSwitchedColor(
        Inline root,
        string label,
        bool on,
        ColorRgba initial,
        Action<bool> onToggled,
        Action<ColorRgba> onPicked
    )
    {
        var toggle = new CheckBox { Text = label, IsChecked = on };
        toggle.CheckedChanged += onToggled;
        var picker = new ColorPicker
        {
            ShowTrigger = true,
            ShowAlpha = true,
            ShowHexInput = false,
            Value = ToColor(initial),
        };
        picker.ValueChanged += c => onPicked(ToRgba(c));
        var group = new Inline { Gap = StackGap.Sm, Name = "opt:" + label };
        group.Add(toggle);
        group.Add(picker);
        root.Add(group);
        return (toggle, picker);
    }
```

In `src/Darkraise.Imaging.Editor/Tools/ShapeOptionsViewModel.cs`, replace the paragraph:

```csharp
/// <para>Corner radius is offered for every kind rather than hidden for ellipses and lines, and
/// <see cref="ToContent"/> simply ignores it where it has no meaning — the same shape
/// <see cref="BrushOptionsViewModel.SupportsHardness"/> uses, so a strip rebuild is never needed just
/// because the kind changed.</para>
```

with:

```csharp
/// <para>Corner radius is held for every kind, and <see cref="ToContent"/> simply ignores it where it has
/// no meaning. The strip shows its control only while <see cref="SupportsCornerRadius"/> is true, hiding
/// it on a kind change rather than rebuilding.</para>
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor ToolOptionsBar`
Expected: PASS. Then `tools/test.sh --project editor ShapeOptionsViewModelTests` — Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Tools/ShapeOptionsViewModel.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git add src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Tools/ShapeOptionsViewModel.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git commit -m "feat(editor): add the Shapes options strip"
```

### Task 9: Gradient swatch on the strip

**Files:**
- Create: `src/Darkraise.Imaging.Editor/Controls/GradientSwatchButton.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/Controls/GradientSwatchButtonTests.cs`
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs` (`BuildGradientStrip`, `MeasureStripHeight`)
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `GradientSwatchButton` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Controls/GradientSwatchButtonTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;

[Collection("ThemeManager")]
public sealed class GradientSwatchButtonTests
{
    private static (Color First, Color Last) Ends(GradientSwatchButton swatch)
    {
        var ctx = new RecordingDrawingContext();
        swatch.PaintSwatch(ctx, new Rectangle(0, 0, 72, 24));
        return (ctx.Fills[0].Color, ctx.Fills[^1].Color);
    }

    [Fact]
    public void WithNoAuthoredGradientItRunsBlackToWhite()
    {
        var swatch = new GradientSwatchButton(new GradientOptionsViewModel());

        Assert.Equal((new Color(0, 0, 0), new Color(255, 255, 255)), Ends(swatch));
    }

    [Fact]
    public void AnAuthoredGradientPaintsItsOwnEnds()
    {
        var gradient = new GradientOptionsViewModel
        {
            Authored = new GradientStopModel(new ColorRgba(255, 0, 0, 255), new ColorRgba(0, 0, 255, 255)),
        };

        Assert.Equal((new Color(255, 0, 0), new Color(0, 0, 255)), Ends(new GradientSwatchButton(gradient)));
    }
}
```

In `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`, add to the class:

```csharp
    /// <summary>Raises <see cref="Control.Click"/> as a real click would; the field-like event can only be
    /// raised from inside <see cref="Control"/>.</summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(nameof(Control.Click), BindingFlags.NonPublic | BindingFlags.Instance);
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    [Fact]
    public void TheGradientsStopsSwatchOpensTheEditor()
    {
        var manager = NewAttachedManager();
        GradientOptionsViewModel? opened = null;
        var bar = ToolOptionsBarView.Build(manager, editGradient: g => opened = g);
        manager.Select(ToolId.Gradient);

        var swatch = Assert.Single(ToolOptionsBarView.ControlsForTest<GradientSwatchButton>(bar));
        Assert.Equal("edit-gradient", swatch.Name);
        Assert.DoesNotContain(ToolOptionsBarView.ControlsForTest<Button>(bar), b => b.Text == "Gradient...");

        RaiseClick(swatch);

        Assert.Same(manager.Active.Options, opened);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor GradientSwatch`
Expected: build FAILS (no `GradientSwatchButton`).

- [ ] **Step 3: Implement the control**

Create `src/Darkraise.Imaging.Editor/Controls/GradientSwatchButton.cs`:

```csharp
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Controls;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The gradient strip's way into the stop editor: the gradient itself, painted left to right, where a button
/// named it. The strip has no tool colours to resolve the default foreground-to-background ramp from, so black
/// to white stands in for it until a gradient is authored.
/// </summary>
internal sealed class GradientSwatchButton : Control
{
    internal const string SwatchName = "edit-gradient";

    private const int SwatchWidth = 72;

    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);

    private readonly GradientOptionsViewModel _gradient;

    public GradientSwatchButton(GradientOptionsViewModel gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        _gradient = gradient;
        Name = SwatchName;
        Width = SwatchWidth;
        Height = ThemeManager.Current.ControlHeightSm;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    // The framework declares OnPaintContent protected internal, which an override may only narrow to protected
    // across an assembly boundary (CS0507), so it forwards to an internal twin a test can drive.
    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintSwatch(ctx, contentArea);

    internal void PaintSwatch(IDrawingContext ctx, Rectangle contentArea)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // Built once per paint rather than per column: BuildSpec allocates two arrays.
        var spec = _gradient.BuildSpec(Black, White);
        int span = Math.Max(contentArea.Width - 1, 1);
        for (int i = 0; i < contentArea.Width; i++)
        {
            var sample = GradientPreview.SampleAt(spec, (double)i / span);
            ctx.FillRectangle(
                contentArea.X + i,
                contentArea.Y,
                1,
                contentArea.Height,
                new Color(sample.R, sample.G, sample.B, sample.A)
            );
        }
        ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.Border);
    }
}
```

- [ ] **Step 4: Put it on the strip**

In `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`, in `BuildGradientStrip`, replace:

```csharp
        if (editGradient is not null)
        {
            var edit = new Button { Text = "Gradient..." };
            edit.Click += () => editGradient(gradient);
            AddLabelled(root, "Stops", edit);
        }
```

with:

```csharp
        GradientSwatchButton? swatch = null;
        Tooltip? swatchTip = null;
        if (editGradient is not null)
        {
            swatch = new GradientSwatchButton(gradient);
            swatch.Click += () => editGradient(gradient);
            swatchTip = new Tooltip { Target = swatch, Text = "Edit gradient" };
            AddLabelled(root, "Stops", swatch);
        }
```

At the end of the same method, replace:

```csharp
        return new Attachment(() => gradient.PropertyChanged -= OnChanged);
```

with:

```csharp
        return new Attachment(() =>
        {
            gradient.PropertyChanged -= OnChanged;
            // Clearing Target unhooks the tip from the discarded swatch and closes it if it is open.
            if (swatchTip is not null)
                swatchTip.Target = null;
        });
```

In the same method's `OnChanged` switch, add a case:

```csharp
                case nameof(GradientOptionsViewModel.Authored):
                    swatch?.Invalidate();
                    break;
```

In `MeasureStripHeight`, after `AddChoice(probe, "Ratio", ["Free"], 0, _ => { });` add:

```csharp
            probe.Add(new GradientSwatchButton(new GradientOptionsViewModel()));
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project editor GradientSwatch` and `tools/test.sh --project editor ToolOptionsBar`
Expected: PASS.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Controls/GradientSwatchButton.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/Controls/GradientSwatchButtonTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git add src/Darkraise.Imaging.Editor/Controls/GradientSwatchButton.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/Controls/GradientSwatchButtonTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git commit -m "feat(editor): preview the gradient on its strip"
```

### Task 10: Compact strip sizing

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs` (`BuildOptions`, `MeasureStripHeight`, `AddNumber`, `AddChoice`, `AddLabelled`, `AddSlider`, `AddSwitchedColor`, the constants)
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`

**Interfaces:**
- Consumes: `NewSeparator()` (Task 7), `AddSwitchedColor` (Task 8), `GradientSwatchButton` (Task 9)
- Produces: the strip constants (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs`, add to the class:

```csharp
    // The band's width in the 1800 x 1300 Surfaces capture, from x 272 to x 1468.
    private const int CapturedBandWidth = 1196;

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void EveryStripFitsBesideTheSwitcherAtTheCapturedWidth(ToolId id)
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "a", post: a => a()));
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"),
            editGradient: _ => { },
            viewSwitch: new DocumentViewSwitch(docs, _ => { })
        );
        manager.Select(id);

        var root = bar.Root;
        root.Measure(new Size(CapturedBandWidth, root.Height));
        root.Layout!.Arrange(root.Children, new Rectangle(0, 0, CapturedBandWidth, root.Height), root.Padding);
        var options = (ContainerControl)StripOf(bar);
        options.Layout!.Arrange(options.Children, new Rectangle(0, 0, options.Width, options.Height), options.Padding);
        var switcher = root.Children.Single(c => c.Name == ToolOptionsBarView.ViewSwitcherGroupName);

        foreach (var child in options.Children)
        {
            int right = options.X + child.X + child.Width;
            Assert.True(
                right <= switcher.X,
                $"{id}: the {child.GetType().Name} '{child.Name}' ends at {right}, the switcher starts at {switcher.X}"
            );
        }
    }
```

- [ ] **Step 2: Run it to verify it fails**

Run: `tools/test.sh --project editor EveryStripFitsBesideTheSwitcher`
Expected: FAIL for `Type` and `Clone` (their last groups end right of the switcher); every other row PASSES.

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`:

1. Replace the constants block:

```csharp
    /// <summary>A slider in the strip is short: its value field carries the precision (v0.32, D72).</summary>
    private const int StripSliderWidth = 110;
```

with:

```csharp
    /// <summary>A slider in the strip is short: its value field carries the precision (v0.32, D72).</summary>
    private const int StripSliderWidth = 72;

    // The narrowest field that shows "24.0 pt" whole, and the narrowest combo that shows "Semibold". With the
    // tighter gaps below they let the widest strips, Type and Clone Stamp, fit beside the switcher in a
    // 1,196 px band; a narrower band still crops.
    private const int StripFieldWidth = 56;
    private const int StripChoiceWidth = 92;
    private const StackGap StripGap = StackGap.Sm;
    private const StackGap GroupGap = StackGap.Xs;
```

2. In `BuildOptions`, replace `var options = new OptionsStrip { Gap = StackGap.Lg, Name = OptionsStripName };` with:

```csharp
            var options = new OptionsStrip { Gap = StripGap, Name = OptionsStripName };
```

3. In `MeasureStripHeight`, replace `var probe = new Inline { Gap = StackGap.Lg };` with:

```csharp
            var probe = new Inline { Gap = StripGap };
```

4. In `AddNumber`'s parameters, replace `int width = ValueField.DefaultWidth` with:

```csharp
        int width = StripFieldWidth
```

5. In `AddChoice`, replace `var combo = new ComboBox { Width = 110 };` with:

```csharp
        var combo = new ComboBox { Width = StripChoiceWidth };
```

6. In `AddSlider`, replace the value field's initializer:

```csharp
        var field = new ValueField(format)
        {
            Min = min,
            Max = max,
            Value = initial,
        };
```

with:

```csharp
        var field = new ValueField(format)
        {
            Width = StripFieldWidth,
            Min = min,
            Max = max,
            Value = initial,
        };
```

7. Replace every `new Inline { Gap = StackGap.Sm, Name = "opt:" + label }` (in `AddLabelled`, `AddSlider` and `AddSwitchedColor`, three occurrences) with:

```csharp
new Inline { Gap = GroupGap, Name = "opt:" + label }
```

`TransformFieldWidth = 84` stays: the transform fields must show "−180.00°".

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor ToolOptionsBar`
Expected: PASS. If `EveryStripFitsBesideTheSwitcherAtTheCapturedWidth` still fails for any tool, STOP and report the tool, the child and the overrun: do not shrink anything further.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git add src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs tests/Darkraise.Imaging.Editor.Tests/ToolOptionsBarViewTests.cs
git commit -m "fix(editor): fit every option strip at 1800 px"
```

### Task 11: Adjustments wrap and panel inset

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs:37-70`
- Modify: `src/Darkraise.Imaging.Editor/PanelRegionView.cs:1`, `:70`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/Panels/PanelRegionInsetTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`, add `using Darkraise.Win32UI.Layout;` to the usings and add to the class:

```csharp
    [Fact]
    public void AtTheNarrowestColumnEveryButtonIsAsWideAsItsLabel()
    {
        var host = new Panel();
        using var attachment = AdjustmentsPanelView.Attach(host, new CommandDispatcher());
        var buttons = AdjustmentsPanelView.ButtonsForTest(host);
        var wanted = buttons.ToDictionary(b => b, b => b.Measure(new Size(int.MaxValue, int.MaxValue)).Width);
        var container = (ContainerControl)host.Children.Single();

        container.Measure(new Size(PanelRegionView.MinExtentPx, int.MaxValue));
        container.Layout!.Arrange(container.Children, new Rectangle(0, 0, PanelRegionView.MinExtentPx, 400), container.Padding);

        foreach (var (button, width) in wanted)
            Assert.True(button.Width >= width, $"'{button.Text}' is {button.Width} px wide and wants {width}");
    }
```

Create `tests/Darkraise.Imaging.Editor.Tests/Panels/PanelRegionInsetTests.cs`:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The panel column's resize grip is docked beside its content; the inset keeps the panels' first pixels off it.
/// </summary>
[Collection("ThemeManager")]
public sealed class PanelRegionInsetTests
{
    [Fact]
    public void EveryPanelGroupStartsAnInsetRightOfTheGrip()
    {
        var region = PanelRegionView.Build();
        var pane = region.Pane;
        pane.Measure(new Size(PanelRegionView.DefaultExtentPx, 800));
        pane.Layout!.Arrange(pane.Children, new Rectangle(0, 0, PanelRegionView.DefaultExtentPx, 800), pane.Padding);
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        // The grip type is internal to Win32UI; it is the pane's one other child.
        var grip = pane.Children.Single(c => c is not ScrollViewer);
        Assert.True(scroll.X >= grip.X + grip.Width, $"the content starts at {scroll.X}, the grip ends at {grip.X + grip.Width}");

        var groups = region.Groups;
        groups.Measure(new Size(scroll.Width, int.MaxValue));
        groups.Layout!.Arrange(groups.Children, new Rectangle(0, 0, scroll.Width, 2000), groups.Padding);

        foreach (var group in groups.Children.Where(c => c.Visible))
            Assert.True(
                group.X >= ThemeManager.Current.SpacingSm,
                $"a panel group starts {group.X} px from the column's edge"
            );
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor AdjustmentsPanelViewTests` and `tools/test.sh --project editor PanelRegionInsetTests`
Expected: `AtTheNarrowestColumnEveryButtonIsAsWideAsItsLabel` FAILS ("Brightness/Contrast" gets a third of the column) and `EveryPanelGroupStartsAnInsetRightOfTheGrip` FAILS (groups start at 0).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs`:

Replace `ButtonsForTest`:

```csharp
    internal static IReadOnlyList<Button> ButtonsForTest(Panel host) =>
        host.Children.OfType<UniformGrid>().SelectMany(grid => grid.Children).OfType<Button>().ToArray();
```

with:

```csharp
    internal static IReadOnlyList<Button> ButtonsForTest(Panel host) =>
        host.Children.OfType<WrapPanel>().SelectMany(wrap => wrap.Children).OfType<Button>().ToArray();
```

Replace `private readonly UniformGrid _grid;` with `private readonly WrapPanel _grid;`, and replace:

```csharp
            _grid = new UniformGrid
            {
                Columns = 3,
                HSpacing = ThemeManager.Current.SpacingSm,
                VSpacing = ThemeManager.Current.SpacingSm,
            };
```

with:

```csharp
            // Wrapped at their own widths rather than in fixed columns: "Brightness/Contrast" alone is wider than
            // a third of the narrowest panel column.
            _grid = new WrapPanel { HSpacing = ThemeManager.Current.SpacingSm, VSpacing = ThemeManager.Current.SpacingSm };
```

In the button initializer, delete the line `FullWidth = true,`.

In `src/Darkraise.Imaging.Editor/PanelRegionView.cs`, make the usings:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
```

and replace `var groups = new Accordion { SingleExpansion = false };` with:

```csharp
        var groups = new Accordion { SingleExpansion = false };
        // Accordion zeroes its padding in its constructor, so the inset is set after it. It keeps every
        // panel's first pixel off the column's resize grip, which is docked flush against the content.
        groups.Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Panels`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs src/Darkraise.Imaging.Editor/PanelRegionView.cs tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/PanelRegionInsetTests.cs
git add src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs src/Darkraise.Imaging.Editor/PanelRegionView.cs tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/PanelRegionInsetTests.cs
git commit -m "fix(editor): wrap adjustments and inset panels"
```

### Task 12: Layers gap and empty states

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs:1-11`, `:579-580`
- Modify: `src/Darkraise.Imaging.Editor/Panels/PropertiesPanelView.cs:357`
- Modify: `src/Darkraise.Imaging.Editor/Panels/DevelopPanelView.cs:64`, `:447`, `:523`, `:565-566`, `:778-789`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/PropertiesPanelViewTests.cs:27-32`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelViewPresetsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs`, add `using Darkraise.Win32UI.Theming;` and add to the class:

```csharp
    [Fact]
    public void TheOpacityLabelKeepsTheStandardGapFromTheBlendList()
    {
        using var h = Build(Row(1u));

        Assert.Equal(ThemeManager.Current.SpacingSm, LayersPanelView.OpacityRowForTest(h.Host).Padding.Left);
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/Panels/PropertiesPanelViewTests.cs`, replace `WithNothingSelectedItSaysSo`:

```csharp
    [Fact]
    public void WithNothingSelectedItSaysSo()
    {
        var (host, _) = Build();

        Assert.Contains(PropertiesPanelView.LabelsForTest(host), l => l.Text.Contains("Select an adjustment layer"));
    }
```

with:

```csharp
    [Fact]
    public void WithNothingSelectedItSaysSoInMutedText()
    {
        var (host, _) = Build();

        var message = Assert.Single(PropertiesPanelView.LabelsForTest(host), l => l.Text.Contains("Select an adjustment layer"));
        Assert.Equal(ThemeColor.Muted, message.TextColor);
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelViewPresetsTests.cs`, add `using Darkraise.Win32UI.Theming;` and add to the class:

```csharp
    [Fact]
    public void AnEmptyPresetListSaysSoAndTheListReturnsWithItsFirstRow()
    {
        var (host, _, _, presets, attachment) = Attach();
        using var attached = attachment;
        var list = DevelopPanelView.PresetListForTest(host);
        var empty = DevelopPanelView.PresetEmptyForTest(host);

        Assert.False(list.Visible);
        Assert.True(empty.Visible);
        Assert.Equal(DevelopPanelView.PresetEmptyText, empty.Text);
        Assert.Equal(ThemeColor.Muted, empty.TextColor);

        presets.SaveCurrentAs("Mine", DevelopPresetGroups.Tone);

        Assert.True(list.Visible);
        Assert.False(empty.Visible);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor Panels`
Expected: build FAILS (no `PresetEmptyForTest`, `PresetEmptyText`). That is this step's failing state; the Layers and Properties assertions are seen failing in Step 2b.

- [ ] **Step 2b: Implement the Develop empty state first, then see the other two fail**

Make the `DevelopPanelView.cs` changes listed in Step 3 below, then run `tools/test.sh --project editor Panels`.
Expected: `TheOpacityLabelKeepsTheStandardGapFromTheBlendList` FAILS (padding 0) and `WithNothingSelectedItSaysSoInMutedText` FAILS (default text colour); the presets test PASSES.

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs`, add `using Darkraise.Win32UI.Theming;` after `using Darkraise.Win32UI.Layout;`, and below `opacityRow.Value!.Width = OpacityFieldWidth;` add:

```csharp
            // DockLayout puts no gap between docked children, so the row carries the strip's standard one
            // between the blend list and its label.
            opacityRow.Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0);
```

In `src/Darkraise.Imaging.Editor/Panels/PropertiesPanelView.cs`, replace:

```csharp
                _formHost.Add(new Label { Text = "Select an adjustment layer to edit it." });
```

with:

```csharp
                _formHost.Add(new Label { Text = "Select an adjustment layer to edit it.", TextColor = ThemeColor.Muted });
```

In `src/Darkraise.Imaging.Editor/Panels/DevelopPanelView.cs`:

After `private const string PresetNoticeName = "PresetNotice";` add:

```csharp
    private const string PresetEmptyName = "PresetEmpty";
    internal const string PresetEmptyText = "No presets yet.";
```

After `internal static Label PresetNoticeForTest(Panel host) => …;` add:

```csharp
    internal static Label PresetEmptyForTest(Panel host) => Descendants<Label>(host).Single(l => l.Name == PresetEmptyName);
```

After `private readonly ListBox _presetList;` add `private readonly Label _presetEmpty;`.

Replace:

```csharp
            _presetList = BuildPresetList();
            _root.Add(_presetList);
```

with:

```csharp
            _presetList = BuildPresetList();
            _root.Add(_presetList);
            // In place of the list while it has no rows: an empty list box reads as a blank panel rather
            // than as nothing saved yet.
            _presetEmpty = new Label
            {
                Name = PresetEmptyName,
                Text = PresetEmptyText,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            };
            _root.Add(_presetEmpty);
```

In `RefreshPresets`, after `_presetList.RefreshItems();` add:

```csharp
            bool anyPreset = _presetList.Items.Count > 0;
            _presetList.Visible = anyPreset;
            _presetEmpty.Visible = !anyPreset;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Panels`
Expected: PASS. If `AnEmptyPresetListSaysSo…` fails on its first assertion because the store ships built-in presets, report it rather than changing the test.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs src/Darkraise.Imaging.Editor/Panels/PropertiesPanelView.cs src/Darkraise.Imaging.Editor/Panels/DevelopPanelView.cs tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/PropertiesPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelViewPresetsTests.cs
git add src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs src/Darkraise.Imaging.Editor/Panels/PropertiesPanelView.cs src/Darkraise.Imaging.Editor/Panels/DevelopPanelView.cs tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/PropertiesPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/DevelopPanelViewPresetsTests.cs
git commit -m "fix(editor): gap the layers row, mute empty states"
```

### Task 13: Dialog number fields and widths

**Files:**
- Create: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs:3-5`, `:76-84`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs:60-102`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs:77-97`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs:61-72`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs:1-10`, `:98`, `:110`, `:132-139`, `:313-319`, `:406-411`, `:505-510`

**Interfaces:**
- Consumes: `ValueField(ValueFormat, bool fill)` and `FormLayout.PairName` (Task 2), `DialogFixtures` (Task 3)
- Produces: `EditorSurfaceConsistencyTests` (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// The consistency rules every editor dialog follows: a number field is a stepped <see cref="ValueField"/>, and an
/// input fills the field column unless it shares a row through <see cref="FormLayout.Pair"/>.
/// </summary>
[Collection("ThemeManager")]
public sealed partial class EditorSurfaceConsistencyTests
{
    public static TheoryData<string> Dialogs => DialogFixtures.All;

    private static readonly Type[] InputKinds =
    [
        typeof(NumberInput),
        typeof(TextBox),
        typeof(ComboBox),
        typeof(ColorPicker),
        typeof(AngleSlider),
    ];

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void EveryNumberIsASteppedValueFieldAndNoInputSetsItsOwnWidth(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);
        AssertInputs(name, dialog);

        // Export As builds a different options pane per format: every one is checked.
        if (name == "Export As")
        {
            var format = (ComboBox)DialogFixtures.Descendants(dialog.Content!).OfType<Field>().Single(f => f.Label == "Format").Input!;
            for (int i = 0; i < format.Items.Count; i++)
            {
                format.SelectedIndex = i;
                AssertInputs($"{name} ({format.Items[i]})", dialog);
            }
        }
    }

    private static void AssertInputs(string where, ModalDialog dialog)
    {
        foreach (var field in DialogFixtures.Descendants(dialog.Content!).OfType<Field>())
        {
            if (field.Input is null)
                continue;
            foreach (var (input, inPair) in Inputs(field.Input, inPair: false))
            {
                if (input is NumberInput number)
                    Assert.True(
                        number is ValueField { ShowStepper: true },
                        $"{where}: '{field.Label}' is a {number.GetType().Name} with ShowStepper {number.ShowStepper}"
                    );
                if (!inPair)
                    Assert.False(
                        input.HasExplicitWidth,
                        $"{where}: '{field.Label}' sets its {input.GetType().Name} {input.Width} px wide outside a pair"
                    );
            }
        }
    }

    // Inputs are leaves: a NumberInput's own stepper and a ColorPicker's parts carry fixed widths of their own.
    private static IEnumerable<(Control Input, bool InPair)> Inputs(Control control, bool inPair)
    {
        if (InputKinds.Any(kind => kind.IsInstanceOfType(control)))
        {
            yield return (control, inPair);
            yield break;
        }
        if (control is not ContainerControl container)
            yield break;
        bool pair = inPair || control.Name == FormLayout.PairName;
        foreach (var child in container.Children)
        foreach (var found in Inputs(child, pair))
            yield return found;
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `tools/test.sh --project editor EditorSurfaceConsistencyTests`
Expected: FAIL for Image Size (`ppi` 96 px; pair fields without steppers), Canvas Size (pair fields without steppers), Export As (preset name 160 px; resize value and quality are plain `NumberInput`s), New Document (`ppi` 96 px; pair fields without steppers), and Fill (opacity is a plain `NumberInput`). Rotate Canvas, Gradient Editor and Text Prompt PASS.

- [ ] **Step 3: Implement Fill**

In `src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs`, add `using Darkraise.Imaging.Editor.Controls;` to the usings inside the namespace, and replace:

```csharp
        var opacityInput = new NumberInput
        {
            Name = "opacity",
            Value = 100,
            Min = 0,
            Max = 100,
        };
```

with:

```csharp
        var opacityInput = new ValueField(ValueFormat.Percent, fill: true)
        {
            Name = "opacity",
            ShowStepper = true,
            Min = 0,
            Max = 100,
            Value = 100,
        };
```

and replace `body.Add(new Field { Label = "Opacity (%)", Input = opacityInput });` with:

```csharp
        body.Add(new Field { Label = "Opacity", Input = opacityInput });
```

- [ ] **Step 4: Implement Image Size, New Document and Canvas Size**

In `ImageSizeDialog.View.cs`: add `ShowStepper = true,` to the initializers of `pixelWidthInput` and `pixelHeightInput`; in `widthPhysicalInput` and `heightPhysicalInput` replace `Width = 80,` with `Width = 96,` and add `ShowStepper = true,`; and replace the `ppiInput` declaration with:

```csharp
        var ppiInput = new ValueField(new ValueFormat("PPI", 0), fill: true)
        {
            Name = "ppi",
            ShowStepper = true,
            Min = 1,
        };
```

In `NewDocumentDialog.View.cs`: add `ShowStepper = true,` to `widthInput` and `heightInput`, and replace the `ppiInput` declaration with:

```csharp
        var ppiInput = new ValueField(new ValueFormat("PPI"), fill: true)
        {
            Name = "ppi",
            ShowStepper = true,
            Min = 1,
        };
```

In `CanvasSizeDialog.View.cs`: add `ShowStepper = true,` to `widthInput` and `heightInput`.

(The pair fields keep their 96 px: `FormLayout.Pair` is where a fixed width belongs.)

- [ ] **Step 5: Implement Export As**

In `ExportAsDialog.View.cs`, add `using Darkraise.Imaging.Editor.Controls;` after `using Darkraise.Imaging.Editor;`.

Replace `var presetNameInput = new TextBox { Width = 160 };` with `var presetNameInput = new TextBox();`.

Replace `var resizeValueInput = new NumberInput { Min = 1, Max = 1_000_000 };` with:

```csharp
        var resizeValueInput = new ValueField(ValueFormat.Pixels, fill: true)
        {
            ShowStepper = true,
            Min = 1,
            Max = 1_000_000,
        };
```

In `SyncResize`, replace `resizeValueInput.Value = vm.ResizeValue;` with:

```csharp
            resizeValueInput.ValueFormat = vm.ResizeMode == ExportResizeMode.Percent ? ValueFormat.Percent : ValueFormat.Pixels;
            resizeValueInput.Value = vm.ResizeValue;
```

Replace the preset row:

```csharp
        var presetActions = new Inline { Gap = StackGap.Sm };
        presetActions.Add(presetNameInput);
        presetActions.Add(savePresetButton);
        presetActions.Add(deletePresetButton);
```

with:

```csharp
        // The name box takes what the two buttons leave, so it needs no width of its own.
        var presetButtons = new Inline { Gap = StackGap.Sm, Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0) };
        presetButtons.Add(savePresetButton);
        presetButtons.Add(deletePresetButton);
        var presetActions = new DockPanel { LastChildFill = true };
        presetActions.Add(presetButtons);
        presetActions.SetDock(presetButtons, DockPosition.Right);
        presetActions.Add(presetNameInput);
```

In `BuildJpegPane`, replace:

```csharp
        var quality = new NumberInput
        {
            Min = 1,
            Max = 100,
            Value = jpeg.Quality,
        };
```

with:

```csharp
        var quality = new ValueField(ValueFormat.Plain, fill: true)
        {
            ShowStepper = true,
            Min = 1,
            Max = 100,
            Value = jpeg.Quality,
        };
```

In `BuildWebPPane`, make the same replacement with `Value = webp.Quality,`.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project editor Dialogs`
Expected: PASS: `EditorSurfaceConsistencyTests` for all eight dialogs and every existing dialog test unchanged (spec §10 risk 3).

- [ ] **Step 7: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs
git add tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs src/Darkraise.Imaging.Editor/Dialogs/ImageSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/NewDocumentDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/CanvasSizeDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs
git commit -m "fix(editor): unify dialog number fields and widths"
```

### Task 14: Spelling and units sweep

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs:326`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs:21-22`
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs` (`BuildTextStrip`, the `AddLabelled(root, "Colour", color)` line)
- Modify: `src/Darkraise.Imaging.Editor/Panels/ColorPanelView.cs:199-200`
- Modify: `src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj:13`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs`

**Interfaces:**
- Consumes: `DialogFixtures` (Task 3), `EditorSurfaceConsistencyTests` (Task 13)
- Produces: none

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs`, make the usings:

```csharp
using System.Text.RegularExpressions;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;
```

and add to the class:

```csharp
    [GeneratedRegex(@"\((?:%|px|pt|ppi|°|degrees?|rrggbb|in|cm)\)", RegexOptions.IgnoreCase)]
    private static partial Regex BracketedUnit();

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void NoDialogStringSaysColourOrBracketsAUnit(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);

        AssertStrings(name, dialog);
    }

    [Fact]
    public void NoStripStringSaysColourOrBracketsAUnit()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial"), editGradient: _ => { });

        foreach (var id in Enum.GetValues<ToolId>())
        {
            manager.Select(id);
            AssertStrings($"the {id} strip", bar.Root);
        }
    }

    [Fact]
    public async Task NoPanelStringSaysColourOrBracketsAUnit()
    {
        await using var host = new EditorTestHost();
        var workspace = host.AddWorkspace();

        AssertStrings("the panels", workspace.Panels.Groups);
    }

    private static void AssertStrings(string where, Control root)
    {
        foreach (var text in VisibleStrings(root))
        {
            Assert.DoesNotContain("colour", text, StringComparison.OrdinalIgnoreCase);
            Assert.False(BracketedUnit().IsMatch(text), $"{where}: '{text}' carries its unit in brackets");
        }
    }

    private static IEnumerable<string> VisibleStrings(Control root)
    {
        foreach (var control in DialogFixtures.Descendants(root).Prepend(root))
        {
            switch (control)
            {
                case Field field:
                    yield return field.Label;
                    break;
                case Label label:
                    yield return label.Text;
                    break;
                case CheckBox box:
                    yield return box.Text;
                    break;
                case Button button:
                    yield return button.Text;
                    break;
                case ComboBox combo:
                    foreach (var item in combo.Items)
                        yield return item;
                    break;
                case SegmentedControl segmented:
                    foreach (var item in segmented.Items)
                        yield return item;
                    break;
            }
        }
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `tools/test.sh --project editor EditorSurfaceConsistencyTests`
Expected: `NoDialogStringSaysColourOrBracketsAUnit` FAILS for Export As ("Colour") and Fill ("Foreground colour"); `NoStripStringSaysColourOrBracketsAUnit` FAILS on the Type strip ("Colour"); the panels test PASSES.

- [ ] **Step 3: Implement**

- `ExportAsDialog.View.cs`: `body.Add(new Field { Label = "Colour", Input = colorModeCombo });` → `body.Add(new Field { Label = "Color", Input = colorModeCombo });`
- `FillDialog.cs`: `(FillSource.Foreground, "Foreground colour"),` → `(FillSource.Foreground, "Foreground color"),` and `(FillSource.Background, "Background colour"),` → `(FillSource.Background, "Background color"),`
- `ToolOptionsBarView.cs`: `AddLabelled(root, "Colour", color);` → `AddLabelled(root, "Color", color);`
- `ColorPanelView.cs`: `Text = "Swap colours (X)"` → `Text = "Swap colors (X)"` and `Text = "Default colours (D)"` → `Text = "Default colors (D)"`
- `Darkraise.Imaging.Editor.csproj` `<Description>`: `properties, colour, adjustments` → `properties, color, adjustments`

Then run `grep -rniE '"[^"]*colour[^"]*"' src/Darkraise.Imaging.Editor --include=*.cs` and expect no output (comments are allowed to keep the word; quoted strings are not).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project editor EditorSurfaceConsistencyTests` and `tools/test.sh --project editor Panels`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Panels/ColorPanelView.cs
git add tests/Darkraise.Imaging.Editor.Tests/Dialogs/EditorSurfaceConsistencyTests.cs src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs src/Darkraise.Imaging.Editor/Dialogs/FillDialog.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Panels/ColorPanelView.cs src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj
git commit -m "fix(editor): spell Color and drop bracketed units"
```

### Task 15: darkfoto checks follow the polish

**Files:** (all in `C:/Repositories/Personal/darkfoto`, branch `feat/editor-features`)
- Modify: `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs:129-139`, `:491-499`
- Modify: `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs:1749-1751`
- Modify: `tests/Darkfoto.GuiVerify/Checks/CanvasSizeDialogCheck.cs:399-403`, `:452`, `:481-533`

**Interfaces:**
- Consumes: the `extensionColor` picker (Task 4); the `angle` field and the Rotate dialog's `DockPanel` input (Task 6); the chip-always strip and the Develop rebuild (Task 7)
- Produces: none

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: See the failures first**

```bash
cd C:/Repositories/Personal/darkfoto
git branch --show-current   # expect feat/editor-features; stop and report if not
timeout 1200 dotnet test --project tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj
dotnet build-server shutdown
```

Expected: `AcceptingCanvasSizeAppliesTheChosenAnchorAndExtensionColor` (no `extensionColorHex`) and `RotateCanvasArbitrary_OkIssuesTheCommandWithTheTypedAngle` (the Rotate field's input is no longer a `NumberInput`) FAIL. Record every other failure: `ToolOptionsBarViewTests` and `DevelopCommandTests` were read and should not fail; if one does, edit it only where the chip-always strip or the Develop rebuild changed what it asserts (spec §8 acceptance 3), never suppress it, and report the edit.

- [ ] **Step 2: Edit DocumentCommandTests**

In `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs`, delete `RaiseSubmitted` and its doc comment (lines 129-139). In `AcceptingCanvasSizeAppliesTheChosenAnchorAndExtensionColor`, replace:

```csharp
        var hex = Find<TextBox>(content, t => t.Name == "extensionColorHex");
        hex.Text = "102030";
        RaiseSubmitted(hex);
```

with:

```csharp
        // Fully qualified: this file imports Darkraise.Imaging.Color, a namespace.
        Find<ColorPicker>(content, p => p.Name == "extensionColor").Value = new Darkraise.Win32UI.Graphics.Color(0x10, 0x20, 0x30);
```

- [ ] **Step 3: Edit ShellWindowBuilderTests**

In `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs`, in `RotateCanvasArbitrary_OkIssuesTheCommandWithTheTypedAngle`, replace:

```csharp
        var content = Assert.IsType<Field>(dialog.Content);
        var angleInput = Assert.IsType<NumberInput>(content.Input);
```

with:

```csharp
        var content = Assert.IsType<Field>(dialog.Content);
        // The angle field sits beside a dial, so it is found by name inside the row.
        var angleInput = Descendants((ContainerControl)content.Input!).OfType<NumberInput>().Single(n => n.Name == "angle");
```

- [ ] **Step 4: Edit the GuiVerify Canvas Size check**

In `tests/Darkfoto.GuiVerify/Checks/CanvasSizeDialogCheck.cs`, replace:

```csharp
        var hex = DialogProbe.Require<TextBox>(
            dialog,
            "extensionColorHex",
            "the Canvas Size dialog"
        );
```

with:

```csharp
        var picker = DialogProbe.Require<ColorPicker>(
            dialog,
            "extensionColor",
            "the Canvas Size dialog"
        );
```

Replace `SetFillExtension(ctx, fillBox, hex, fill);` with `SetFillExtension(ctx, fillBox, picker, fill);`.

Replace the `SetFillExtension` summary, signature and the part after the checkbox click with:

```csharp
    /// <summary>
    /// Clicks the fill checkbox when its state has to change, and types the extension colour into the
    /// picker's hex field once the picker is enabled. The click is real synthetic input at the box's own
    /// rectangle, so this covers the affordance rather than the property behind it.
    /// </summary>
    private static void SetFillExtension(
        GuiCheckContext ctx,
        CheckBox fillBox,
        ColorPicker picker,
        bool fill
    )
    {
        if (fillBox.IsChecked != fill)
        {
            var (x, y) = DialogProbe.OnScreenCentre(
                ctx,
                fillBox,
                TimeoutMs,
                "the 'Fill extension with color' checkbox"
            );
            SyntheticInput.LeftClick(ctx, x, y);
            ctx.PumpFor(50);
            Verify.That(
                fillBox.IsChecked == fill,
                $"clicking the fill checkbox at ({x},{y}) left it {(fillBox.IsChecked ? "checked" : "clear")} "
                    + $"rather than {(fill ? "checked" : "clear")} — the click never reached it"
            );
        }

        // The visible half of "no colour is being sent": the dialog disables the picker outright
        // while the box is clear, mirroring CanvasSizeViewModel.EffectiveExtensionColor being null.
        Verify.That(
            picker.Disabled == !fill,
            $"the extension colour picker is {(picker.Disabled ? "disabled" : "enabled")} while the fill box "
                + $"is {(fill ? "checked" : "clear")} — the two must agree, or a colour is reachable that "
                + "the command will never be given (or the reverse)"
        );
        if (!fill)
            return;

        // The picker names none of its parts; its hex field is the one TextBox inside it.
        var hex = FirstTextBox(picker);
        Verify.That(hex is not null, "the extension colour picker shows no hex field to type into");
        DialogProbe.TypeInto(
            ctx,
            hex!,
            ExtensionHex,
            TimeoutMs,
            "the Canvas Size extension colour field"
        );
        Verify.That(
            hex!.Text == NormalizedExtensionHex,
            $"the extension colour field reads '{hex.Text}' rather than '{NormalizedExtensionHex}' "
                + $"after typing '{ExtensionHex}' and pressing Enter. The field is re-synced from the "
                + "view-model on every notification, so the canonical form coming back is what proves "
                + "the typed value reached the model at all"
        );
    }

    private static TextBox? FirstTextBox(Control control)
    {
        if (control is TextBox box)
            return box;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                if (FirstTextBox(child) is { } found)
                    return found;
        return null;
    }
```

If `Verify.That` does not take a nullable flow-analysis hint (the `hex!` above), keep the `!`; do not add a pragma.

- [ ] **Step 5: Run the App suite to verify it passes**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1200 dotnet test --project tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj
dotnet build-server shutdown
```

Expected: PASS.

- [ ] **Step 6: Run GuiVerify once in Release**

GuiVerify drives real windows on the desktop, so it runs from its Release apphost, as a tracked background task with a timeout, and nothing else touches the desktop while it runs:

```bash
cd C:/Repositories/Personal/darkfoto
dotnet build -c Release tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe
dotnet build-server shutdown
```

Report its pass and fail counts and every failing check's message, whatever they are (spec §8 acceptance 3). Afterwards confirm no `Darkfoto.GuiVerify` or `Darkfoto` process you started is still running (`pwsh -NoProfile -Command "Get-Process Darkfoto* -ErrorAction SilentlyContinue"`); stop only PIDs you started.

- [ ] **Step 7: Format and commit in darkfoto**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs tests/Darkfoto.GuiVerify/Checks/CanvasSizeDialogCheck.cs
git add tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs tests/Darkfoto.GuiVerify/Checks/CanvasSizeDialogCheck.cs
git commit -m "test(shell): follow the editor polish pass"
```

### Task 16: Capture pass, acceptance and changelog

**Files:**
- Modify: `CHANGELOG.md` (`## [Unreleased]`: `### Added` line 8, `### Changed` line 115)


**Interfaces:**
- Consumes: every earlier task
- Produces: none

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Build and count warnings**

Run: `tools/build.sh` (the solution). Expected: success.
Run: `tools/warnings.sh core` and `tools/warnings.sh win32ui`. Expected: no rule's count above the baseline Task 1 saved in `.superpowers/sdd/2026-10-14-editor-visual-polish/warnings-baseline-core.txt` and `warnings-baseline-win32ui.txt`. If a baseline file is missing, stop and report it. Report any rise.

- [ ] **Step 2: Run every suite**

Run `tools/test.sh --project all --timeout 1800` as a tracked background task and wait for it with the Monitor tool. Expected: core, Win32UI and editor all pass. Report the per-suite counts; on any failure report its output and stop.

- [ ] **Step 3: Capture and look**

```bash
tools/capture.sh --size 1800x1300 --mode dark,light --settle 800 "Image Editor: Surfaces"
tools/capture.sh --mode dark,light Slider
```

Open every PNG the first command prints (68 of them, 34 states in two themes) and both Slider pages. In your report, for each of D1 to D8, I1 to I6, J1, J3 and J4, name the PNG that shows it resolved; list any surface with a new clip, overlap or empty state. Do not fix anything in this task: report it.

- [ ] **Step 4: Check the spelling acceptance**

Run: `grep -rniE '"[^"]*colour[^"]*"' src/Darkraise.Imaging.Editor --include=*.cs` and `grep -ni colour src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`
Expected: no output.

- [ ] **Step 5: Write the changelog entry**

In `CHANGELOG.md` under `## [Unreleased]`, append to `### Added`:

```markdown
- `Darkraise.Imaging.Editor`: `ValueField` takes a `fill` option that leaves its width to the layout, and
  `FormLayout.PairName` names a paired row. The Shapes tool has an options strip (kind, fill, stroke, stroke width,
  corner radius), and the Gradient strip shows the gradient itself as the button that opens the stop editor.
```

and append to `### Changed`:

```markdown
- `Slider` paints its track one visible step above a raised, recessed or overlay host instead of in
  `SurfaceSunken`, which matched a sidebar's own colour; on the page it is unchanged.
- `Darkraise.Imaging.Editor` visual pass: every option strip names its tool and is empty in Develop, the strips
  fit beside the Layers|Develop switcher at 1,800 px, the four scrolling dialogs are as tall as their rows, colour
  fields are pickers that never open blank, Rotate Canvas pairs a dial with its number, dialog numbers carry their
  unit and spin buttons and fill their column, the Adjustments buttons wrap, the panel column is inset from its
  grip, empty states are muted, and every label spells "Color".
```

- [ ] **Step 6: Commit**

```bash
git add CHANGELOG.md
git commit -m "docs(changelog): record the editor visual polish"
```

Register row 6 is set to done or verify by the finishing step, not here.

Confirm no process you started is still running (`pwsh -NoProfile -File tools/orphans.ps1`), and report it.
