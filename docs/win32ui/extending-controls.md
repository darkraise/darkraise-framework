# Extending Win32UI controls

This is the contributor guide for adding or enriching controls in `Darkraise.Win32UI`. It is written for both human
developers and coding agents. The [design system](design-system.md) is the contract; this guide turns it into the
concrete steps, files, and pitfalls. If anything here disagrees with the design system, the design system wins (§12
Governance) — design-system changes are made there first, then consumed by controls, never the other way around.

Read before writing code:

- [design-system.md](design-system.md) — especially §6 (state contract), §7 (motion), §11 (Direct2D feasibility),
  §12 (governance).
- The category spec in [`design/`](design/) your control belongs to (e.g. `design/selection.md` for pickers). Each
  spec defines per-control anatomy, states, motion, and copy rules on top of the design system.
- [implementation-notes.md](implementation-notes.md) — the decision log; check whether your idea was already tried,
  deferred, or rejected.

## 1. Where a control lives

A complete control touches five places. Nothing ships with fewer.

| Artifact | Path | Naming convention |
|---|---|---|
| Control class | `src/Darkraise.Win32UI/Controls/Foo.cs` | PascalCase noun, one class per file. Feature-heavy controls get a subfolder (`Controls/Tabs/`, `Controls/Completion/`). |
| Fluent builder | `src/Darkraise.Win32UI/Builder/FooBuilder.cs` | `FooBuilder : ViewBuilder<Foo, FooBuilder>` (CRTP). Every chainable method returns the builder. |
| `View` factory method | `src/Darkraise.Win32UI/Builder/View.cs` | `public static FooBuilder Foo(...) => new(...);` with a one-line XML doc summary. |
| Demo page entry | `samples/Darkraise.Win32UIDemo/Demos/<Category>Demos.cs` | One `Entry` in the category's `Entries()` iterator plus a `BuildFoo()` method. |
| Tests | `tests/Darkraise.Win32UI.Tests/FooTests.cs` | `FooTests` in namespace `Darkraise.Win32UI.Tests`, xUnit. |

Plus the paper trail: the control's section in the matching `docs/win32ui/design/*.md` spec (new controls add a
section; behavior changes update the existing one).

Code style is the repo default: file-scoped namespaces, primary constructors where they fit, collection expressions,
`Nullable enable`, no comments unless the *why* is non-obvious. Namespaces follow folders (`Darkraise.Win32UI.Controls`,
`Darkraise.Win32UI.Builder`).

### The control class shape

`Control` is the base for everything. The members you interact with most:

- `Tokens` — the live `ThemeTokens`; the only legal source of colors, sizes, radii, and font metrics.
- `ThemeRenderer` — static helpers, called by type name (`DrawText`, `MeasureText`, icon painting).
- `UsesBoxModel = true` + `ComputeBoxStyle()` — declare the control's fill/border/radius/shadow/focus ring as a
  `BoxStyle`; the framework paints it and animates changes between states through the `TransitionEngine`. A control
  declared in an application sets `UsesBoxModel` in its constructor the same way.
- `OnPaintContent(IDrawingContext ctx, Rectangle contentArea)` — paint what the box model does not cover (glyphs,
  text, tracks, thumbs). `OnPaintForeground` paints over children (scrollbars, drag previews). Override
  `PaintsOverlayDecoration => true` when that foreground is ink that deliberately straddles the control's own box
  (a Badge's overhanging pill): the renderer then hoists it into an overlay layer that runs after every sibling's
  body, still inside the nearest clipping ancestor's clip and never out of a scope that contains a visible
  `Control.IsTopmostOverlay` control anywhere below it (`ModalDialog`, `Drawer`, `Sheet`, `Toast`).
- `MeasureOverride(Size available)` / `ArrangeOverride(Rectangle bounds)` — layout. Always honor
  `HasExplicitWidth` / `HasExplicitHeight` so a consumer-set size beats your natural size.
- `Focusable`, `IsFocusVisible`, `OnGotFocus`/`OnLostFocus` — keyboard focus; `Cursor` for the pointer shape.
- `OnMouseEnter`/`OnMouseLeave`/`OnMouseDown`/`OnMouseMove`/`OnClick` — input. Call `base.*` when overriding;
  the base raises the public `MouseEntered`/`MouseExited` events.
- `IFrameTickable` + `OwnerWindow?.FrameScheduler` — per-frame animation beyond box-style transitions (see §3).

## 2. Design-system compliance checklist

Every row is mandatory (design system §12). Check each before requesting review.

| Rule | What to verify | Where defined |
|---|---|---|
| Tokens only | No literal colors, pixel sizes, durations, or font metrics in control code. Surfaces: `Tokens.SurfaceSunken/SurfaceBase/SurfaceSidebar/SurfaceHeader/SurfaceRaised/SurfaceOverlay` and state steps `Surface1/Surface2/Surface3`. Text: `Foreground/ForegroundMuted/ForegroundSubtle`. Borders: `BorderSubtle/Border/BorderHover/BorderFocus`; an input's own outline: `ControlBorder/ControlBorderHover`. Semantics: `Primary/Destructive/Warning/Success/Info` (each a `ColorSet` with `Base/Hover/Pressed/Foreground/...`). Metrics: `SpacingXs..SpacingXl`, `Cell`/`CellSm`/`CellLg`, `RadiusSm/Md/Lg/Xl`, `RadiusButton`. | §3, §5 |
| Full state matrix | Rest, hover, pressed, focus-visible, selected/checked, disabled, invalid, busy — a skipped state is a bug. State changes touch fill/border/foreground only; they never move content. | §6 |
| Motion from the catalog | Durations 90/150/180/240/320ms with the §7 easings; pick a named pattern (Pop, Slide, Unfold, Cross-fade, Progress). Box-style state fades come free via `InvalidateBoxStyle()` (150ms through the internal `TransitionEngine`); custom geometry animation goes through `IFrameTickable` + `FrameScheduler`. No ambient or looping motion outside progress indicators. | §7 |
| Current-item marker | "You are here" uses the §2 current-item marker for the control type: a rectangular nav item (Sidebar item, nav row, left-docked tab row, menu/list row) gets a **1px `Primary` border + `Primary` 14% `SelectionFill`**, a `Foreground`-600 label, and a `Primary` icon; a top tab strip active tab gets a **static 2px `Primary` underline** inset `SpacingXs` from each side that cross-fades between tabs and never slides; a Steps current step gets a **solid `Primary` step marker** with `Primary` completed connectors. Selection change is a 90ms cross-fade — the old marker clears and the new one paints in; nothing slides between siblings. Never invent an alternative marker (dots, custom rails). | §2 |
| Overlay-hover rule | Hover fill must be at least one *visible* step above the host surface. On `SurfaceOverlay` hosts (menus, dropdown lists, popovers) that means `Surface3` — `Surface2` is nearly identical to the overlay surface in dark and reads as no feedback. | §3.1 |
| Focus ring | Keyboard focus only: 1px `BorderFocus` outline + 3px accent halo at 25% alpha outside the bounds. Implement via `FocusRing.Default(Tokens)` in `ComputeBoxStyle()`, gated on `IsFocusVisible`; text wells use `FocusRing.Input(Tokens)` instead (plain outline, fires on any focus). Mouse focus shows no ring. Invalid controls turn the halo destructive. | §6 |
| Contrast rules | Anything meant to be seen uses a `Foreground*` token — never `Border*` or `Surface*`, which are invisible against nearby surfaces. Empty-state glyphs use `ForegroundSubtle` at minimum. Never encode meaning in color alone. | §3.2, §10 |
| Selection recipe | Selected/current/open items = `SelectionFill` — `Primary.Base` composited at 14% alpha (α=36) straight over the host, never a pre-blended lerp; `Foreground` text; hover/press deepen the host's neutral surface step beneath the constant fill, and the accent alpha never changes. Committed single values (checkbox/radio/switch/toggle, the SegmentedControl chip, the Calendar selected day) = solid `Primary` fill + on-color glyph (`Primary.Foreground`). For a rectangular nav item the §2 current-item marker adds a **1px `Primary` border** over the `SelectionFill`, a `Foreground`-600 label, and a `Primary` icon — the fill alone is never the marker. | §3.4 |
| Hairlines and shadows | Every container has a 1px border. Shadows only on things that float (Raise 1 cards, Raise 2 popovers/menus, Raise 3 dialogs/drawers/toasts); the border still defines the edge. | §5 |
| D2D feasibility | Stay in the "free" bucket of §11; anything from the "budgeted" bucket needs a justification in the spec; the "out of bounds" bucket is not negotiable. | §11 |
| Voice | Sentence case everywhere (buttons, tabs, labels); no ALL-CAPS outside `Kbd`. | §4, §9 |

## 3. Rendering rules that bite

Hard-won facts about the retained-mode pipeline. Each one has produced a real bug at least once.

**State properties must invalidate from their setter.** A bindable or state-carrying property setter must: reject
no-op writes (equality check), update the field, raise its changed event, and call `Invalidate()` (plus
`InvalidateBoxStyle()` when the box visual depends on it). A property that only stores the value paints stale until
something else repaints. Reject NaN/out-of-range on numeric properties.

**Size-affecting properties also need `RequestHostLayout()`.** `Invalidate()` only repaints at the current bounds.
If the property changes measured size (text, icon size, padding, item count), call `RequestHostLayout()` so the host
re-runs measure/arrange; otherwise the control clips or leaves gaps until the next unrelated layout pass.

**Clamp uniform corner radii before Direct2D.** D2D clamps `RadiusX`/`RadiusY` per axis independently, producing
lopsided corners. Clamp to `min(width, height) / 2` yourself before any rounded-rect call (design system §5). The
box-model path does this for you; direct `ctx.FillRoundedRect` calls do not.

**Hit-testing returns the deepest hit-visible control — there is no event bubbling.** A click on a Label inside your
control goes to the Label, not to you. Display-only children (labels, icons, decorations inside an interactive row)
must set `IsHitTestVisible = false` so input falls through to the interactive ancestor.

**Theme changes propagate to the main window tree only.** Separate render hosts (popup HWNDs, overlay windows) must
refresh their own tree and repaint when the theme changes. Controls that cache token-derived values must resubscribe
via `ThemeManager.TokensChanged` and resync; note that `ThemeManager.Initialize()` does *not* fire `TokensChanged`.
Suppress echo when your own handler writes back a value that re-raises the event.

**A size assigned from the tokens is a snapshot.** A padding, margin, gap, width or height assigned when a view is built
keeps the density of that moment. Assign it in `BindTokens`, which runs now and again after each theme change, inside the
window's one pass and after everything under the control: `row.BindTokens(t => row.Padding = new Padding(t.SpacingLg));`.
It only assigns sizes, it does not add or remove controls. A control in no window runs it when it is next attached or its
popover opens, not at the change. `StackPanel` and `Inline` follow with their `Gap` by themselves.

**`BoxStyle.ClipChildren` defaults to true, and panels clip child shadows.** A child's drop shadow painted outside
its bounds is silently cut off by a clipping parent. Overlays get shadows from the elevation ramp on their own
surface; do not rely on a shadow escaping a panel.

**Animation needs a frame source.** `IFrameTickable` controls only tick when registered with an
`OwnerWindow.FrameScheduler`. Content hosted outside the main tree (popover bodies, shims) has no `OwnerWindow` — you
must either propagate one or snap to the final state instead of latching an "animating" flag nothing will ever tick
(see `ToggleSwitch.StartAnimation` for the pattern).

**Explicit sizes beat stretching parents.** Check `HasExplicitWidth`/`HasExplicitHeight` in `MeasureOverride` and
return the explicit value; otherwise a consumer's `Width = 200` is ignored inside a filling container.

**Assigning a size lays out; placing a child arranges it.** An assignment to `Width` or `Height` is an authored size:
when it changes, the host it sits under is laid out once before the window next paints, so no `PerformLayout()` call
follows it, and re-asserting the same value does nothing. Code that places a child (a hosted cell, an inline editor,
chrome over a canvas) arranges it with `ArrangeOverride` and does not assign its size: an assignment marks the child
explicit and, when it changes, costs one host pass. On a thread with no message loop nothing lays the host out
automatically, as before: lay it out yourself.

**Use one text-measurement API per control.** `ThemeRenderer.MeasureText`/`DrawText` treat bold via a weight threshold
(>= 600); `IDrawingContext.MeasureText` uses a style flag. Mixing the two on the same string clips the tail of bold
text. Cache measurements keyed on the text to avoid per-frame COM allocations (see `Button.OnPaintContent`).

**Transforms pivot in world space.** D2D post-multiplies transforms; a scale or rotation about a local point must
compute the pivot via `TransformPoint`, not local coordinates. Clip before scaling in child-scaling containers.

## 4. Worked example: adding a Chip

A hypothetical selectable pill — small enough to show every file, real enough to exercise the rules.

### 4.1 Control — `src/Darkraise.Win32UI/Controls/Chip.cs`

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>A compact selectable pill for filters and tag pickers.</summary>
public class Chip : Control
{
    public Chip()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private bool _isSelected;
    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            RequestHostLayout(); // text changes the measured width
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            IsSelectedChanged?.Invoke(value);
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    public event Action<bool>? IsSelectedChanged;

    protected internal override void OnClick()
    {
        if (!Enabled)
            return;
        IsSelected = !IsSelected;
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Background = _isSelected ? Tokens.Primary.Base.WithAlpha(36) : null, // SelectionFill: Primary.Base α=36 source-over host (§3.4)
            BorderColor = IsHovered && !_isSelected ? Tokens.BorderHover : Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusButton),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var color = Enabled ? Tokens.Foreground : Tokens.ForegroundSubtle;
        ThemeRenderer.DrawText(ctx, Text, color, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height,
            Tokens.FontSizeSm, Tokens.FontWeightNormal, hAlign: 1, vAlign: 1);
    }

    public override Size MeasureOverride(Size available)
    {
        var textW = (int)ThemeRenderer.MeasureText(Text, Tokens.FontSizeSm).Width;
        var w = HasExplicitWidth ? Width : textW + Tokens.SpacingMd * 2;
        return new Size(w, HasExplicitHeight ? Height : Tokens.CellSm);
    }
}
```

Every visual value is a token; hover and selection fades come free from `InvalidateBoxStyle()`; the focus ring is
keyboard-only via `IsFocusVisible`. The setter follows the invalidation rule. If Chip later grows a removable "x"
icon child, that icon control gets `IsHitTestVisible = false` unless it is itself the click target.

### 4.2 Builder — `src/Darkraise.Win32UI/Builder/ChipBuilder.cs`

```csharp
namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="Chip"/>.</summary>
public class ChipBuilder : ViewBuilder<Chip, ChipBuilder>
{
    public ChipBuilder(string text)
        : base(new Chip()) => Control.Text = text;

    /// <summary>Sets the initial selected state.</summary>
    public ChipBuilder IsSelected(bool selected)
    {
        Control.IsSelected = selected;
        return this;
    }

    /// <summary>Invokes the handler when the selected state changes.</summary>
    public ChipBuilder OnIsSelectedChanged(Action<bool> handler)
    {
        Control.IsSelectedChanged += handler;
        return this;
    }

    /// <summary>Two-way bool binding for IsSelected.</summary>
    public ChipBuilder Bind<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, bool>(source, prop, v => Control.IsSelected = v, null, BindingMode.TwoWay);
        Control.IsSelectedChanged += v => binding.UpdateSource(v);
        return this;
    }
}
```

And the factory line in `src/Darkraise.Win32UI/Builder/View.cs`, next to its category peers:

```csharp
/// <summary>Creates a compact selectable pill for filters and tag pickers.</summary>
public static ChipBuilder Chip(string text = "") => new(text);
```

### 4.3 Demo entry — `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`

Add one `Entry` to the category's `Entries()` iterator and a build method. Use the `Section(heading, code, items)`
overload so the page gets the `</>` code popover, and show *every* variant and state — the demo is the visual
regression surface.

```csharp
yield return new Entry("Chip", IconKind.Tag, () => Page("Chip", "Compact selectable pill for filters.", BuildChip()));
```

```csharp
private static Control BuildChip()
{
    var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
    stack.Add(Section("States",
        """
        new Chip { Text = "Filter" }
        new Chip { Text = "Active", IsSelected = true }
        new Chip { Text = "Disabled", Enabled = false }
        """,
        WrapRow(
            new Chip { Text = "Filter" },
            new Chip { Text = "Active", IsSelected = true },
            new Chip { Text = "Disabled", Enabled = false })));
    return stack;
}
```

If the control starts a new category, create `Demos/<Category>Demos.cs` and splice `.. <Category>Demos.Entries()`
into `ComponentDemos.All` in `samples/Darkraise.Win32UIDemo/ComponentDemos.cs`.

### 4.4 Tests — `tests/Darkraise.Win32UI.Tests/ChipTests.cs`

Tests render through `VisualTreeRenderer` into a `RecordingDrawingContext` and assert on recorded draw ops — no HWND
needed. Anything touching tokens joins the `ThemeManager` collection (theme state is process-global) and calls
`ThemeManager.Initialize()` in the constructor.

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ChipTests
{
    public ChipTests() => ThemeManager.Initialize();

    [Fact]
    public void Click_TogglesSelection()
    {
        var chip = new Chip { Text = "Filter" };
        chip.OnClick();
        Assert.True(chip.IsSelected);
    }

    [Fact]
    public void Selected_PaintsPrimaryTintedBackground()
    {
        var chip = new Chip { Text = "Filter", IsSelected = true };
        var host = new Panel();
        host.Add(chip);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 40));

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 200, 40);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect");
    }
}
```

Cover at minimum: the default state, each public property's effect on output, the state matrix transitions you
implemented, and any frame-source-less fallback (see the `ToggleSwitch` "no scheduler → snap" test for the pattern).

### 4.5 Spec — `docs/win32ui/design/<category>.md`

Add a section for the control following the existing template: Purpose & when to use, Anatomy, Variants & sizes,
States (as a table mirroring §6), Motion, Content & copy. The spec is written *before or with* the code — it is the
review artifact that proves the checklist in §2 of this guide was applied, and it is where any "budgeted" §11
renderer feature gets its justification.

## 5. Definition of done

A control change is complete when all of the following hold, in order:

1. **Builds clean.** `dotnet build "Darkraise Framework.slnx"` — zero new warnings.
2. **Tests pass.** `dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` — the full Win32UI suite, not just your
   new file; layout and theming changes have wide blast radius.
3. **Formatted.** Run standalone `csharpier format .` (verify with `csharpier check .`). Do **not** use
   `dotnet csharpier` — it silently does nothing in this environment.
4. **Demo page added or updated** showing every variant and state, with the `</>` code popover per section, and the
   entry visible in the demo sidebar under the right category.
5. **Spec updated** in `docs/win32ui/design/` (new section for new controls; edited States/Motion/Anatomy for
   changed ones). If the work surfaced an architectural decision or deviation, append a dated entry to
   [implementation-notes.md](implementation-notes.md).
6. **Checklist re-read.** Walk §2 of this guide once more against the final diff — token-only colors, full state
   matrix, motion from the catalog, feasibility bucket.

If a rule in the design system blocks a control you believe is right, do not fork the rule locally: propose the
change in `design-system.md` first (§12) and land the control after the contract moves.

## 6. Cross-control drag and drop

`Darkraise.Win32UI.Input.DragSession` drags something from one control to another inside one window (a branch onto
a tree node, a row onto a grid). It is not an OLE drag and never leaves the window.

- **Source.** Track the press yourself; once the pointer has moved past the drag threshold with the button down,
  call `DragSession.Begin(this, new DragData(format, payload), allowed, caption)` from `OnMouseMove`. From then on
  the input router hands every pointer event to the session, so the source gets no mouse-up or click for that press.
  `format` is your own name for the payload's kind (for example `"sourced/branch"`).
- **Target.** Implement `IDropTarget` on the control (or on an ancestor, which then takes drops for its children).
  `OnDragOver` runs on every move and modifier change and returns the effects accepted at that point
  (`DragEffects.None` refuses, which shows the no-drop cursor); `OnDragLeave` clears your feedback; `OnDrop` receives
  one accepted effect. Positions are in the target's own coordinates. The session clears itself before `OnDrop`, so a
  drop handler may open a dialog or start another drag.
- **Effects.** The session intersects the target's accepted effects with the source's allowed ones and lets the
  modifiers choose: Ctrl+Shift or Alt asks for Link, Ctrl for Copy, Shift for Move; otherwise the first of Move,
  Copy, Link that remains. Escape, a second button, a lost capture or a popup taking the capture (a context menu
  opened mid-drag) cancel the drag; only releasing the button that started it drops. A press whose capture was lost,
  handed to a popup or released by the control itself (`ReleaseMouseCapture`) stops reporting `IsPressed` and gets no
  `OnMouseUp` or `OnClick`, so a source that starts on `IsPressed` does not start on a later hover. A control holding
  an explicit capture (`CaptureMouse`) keeps it, and stays pressed, through a popup hand-off. A drop handler sees the
  layout the drag ended on: a zoom change waits until `OnDrop` returns.
- **Opting a framework control in.** `TreeView` and `DataGrid` keep their own internal drags (tree reorder, column
  reorder) unchanged and are not drop targets by themselves. `TreeView.AllowDragDrop` needs the tree to be the input
  router's direct press target: a parent that forwards mouse input to a tree without the router arming it will not
  start a drag. Subclass one and implement `IDropTarget` with its
  lookup and highlight: `TreeView.NodeAt(x, y)` and `DropHighlightNode`, or `DataGrid.RowIndexAt(x, y)` and
  `DropHighlightIndex` (an `ItemsSource` index, so sorting does not move the outline; both lookups report nothing
  over the scrollbar, and replacing `ItemsSource` clears the highlight). Set the highlight in
  `OnDragOver` and clear it in `OnDragLeave` and `OnDrop`. `CommitGraph` is sealed: implement `IDropTarget` on a
  container around it and use `RowIndexAt(x, y)`, `RefBadgeAt(x, y)` and `DropHighlightRow`; to drag from it, handle
  `DragStarted` (raised once a press on a row passes the drag threshold; `Badge` is the pressed ref chip or -1) and
  call `DragSession.Begin` there. The demo's "Drag and drop" page shows all three.
- **Known limitation.** The session hears Ctrl and Shift through the window's own key handling. While a native
  text box (`TextBox`) has keyboard focus it takes those keys, so the caption and cursor keep the old effect until the
  pointer next moves. The drop is unaffected: the release re-reads the modifiers before it drops. Escape still
  cancels, because the text box forwards it to the window, unless that text box handles `Cancelled` itself, which
  takes Escape first.
- **Name clash.** `Darkraise.Win32UI.Core` has an internal COM `IDropTarget` for Explorer file drops. Code that
  imports both namespaces aliases the public one: `using IDropTarget = Darkraise.Win32UI.Input.IDropTarget;`.
