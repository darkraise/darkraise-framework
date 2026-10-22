# NodeGraph Spec 3b — Interaction, Annotations and Editing Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** Make `NodeGraph` interact like a diagramming canvas — marquee by default with four ways to pan, a right-click menu that no longer steals the drag, alignment guides, auto-pan at the viewport edge, z-order, movable/resizable/drawable annotations and inline label editing — milestones M4–M5 of Spec 3.

**Architecture:** Every gesture stays inside the one `InteractionMode` state machine in `NodeGraph.Interaction.cs`; new gestures are new modes with their own partial file (drag mode, guides, auto-pan, z-order, annotation edit, label edit), each following the press-time-origin / measurement-baseline split the node drag and resize already use so Escape, wheel-mid-gesture and auto-pan all re-baseline the same way. Z-order physically reorders the host children through one new `ContainerControl.ReorderChildren`, so paint order and hit order agree by construction. The label editor is a `TextBox` hosted in the existing overlay layer. JSON v3 gains six optional keys with no version bump.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), Darkraise.Win32UI retained-mode control tree, Direct2D through `IDrawingContext`, xUnit headless tests with `RecordingDrawingContext` + `VisualTreeRenderer`.

**Spec:** `docs/superpowers/specs/2026-08-25-win32ui-nodegraph-spec3-diagramming-design.md` (§6, §7 for the 3b keys, §10, §11). Plan 3a (`docs/superpowers/plans/2026-08-25-win32ui-nodegraph-spec3a-shapes-edges.md`) delivered M1–M3 and is merged into local `master`.

## Global Constraints

- **Namespace:** every new file under `src/Darkraise.Win32UI/Controls/NodeGraph/` declares `namespace Darkraise.Win32UI.Controls;` — no `.NodeGraph` segment (Spec 2 §10: a `Controls.NodeGraph` namespace collides with the `NodeGraph` type and produces CS0118 in consumers).
- **Theming:** no literal colours in controls. Inside a `Control` subclass use the protected `Tokens` accessor (`Tokens.Primary.Base`, `Tokens.Border`, `Tokens.SurfaceRaised`, `Tokens.SelectionFill`, `Tokens.FontFamily`, `Tokens.FontSizeCaption`). Every numeric geometry constant in `Controls/` or `Builder/` carries `[ThemeExempt("...")]` — the DRUI020 analyzer flags any numeric literal there, exactly as `NodeGraph.Waypoints.cs` does for `WaypointGripRadius`.
- **Test baseline (measured 2026-08-25 on `master` at `e1349371`):** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` → **10,707 passed, 3 failed, 1 skipped**. The three failures are all in `CalendarRangeFocusTests` and predate this plan; they are not to be fixed here and must not be joined by any new failure. Passed count must only rise.
- **Build:** `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug --no-incremental` reports **397 warnings, 0 errors** on that master and must not rise. Run `dotnet build-server shutdown` after every build or test session.
- **Commits:** `<type>(<scope>): <subject>` with scope `nodegraph` (or `win32ui` for the one `ContainerControl` change), imperative, ≤50 chars. One commit per task, only the task's files. `docs/superpowers` is git-ignored in this repo; the plan file is force-added (`git add -f`).
- **Branch:** `feat/nodegraph-spec3b` off local `master`. The user pushes; never push.
- **Test conventions:** class in `tests/Darkraise.Tests/Win32UI/`, namespace `Darkraise.Tests.Win32UI`, `[Collection("ThemeManager")]` with `ThemeManager.Initialize()` in the constructor for any test that paints or reads tokens. A graph is made paintable with `Width = 800, Height = 600, IsVisualNode = true` and `graph.ArrangeOverride(new Rectangle(0, 0, 800, 600))`; painting goes through `VisualTreeRenderer.Render(graph, ctx, 800, 600)` into a `RecordingDrawingContext`, whose `Rects` list records `RecordedRect(Op, X, Y, W, H, Color, Thickness)` for `FillRectangle`, `DrawRectangle`, `DrawLine` (normalised to min-corner + extents), `FillEllipse` and `DrawEllipse`. Every headless test pins the drag threshold with `graph.SetDragThresholdForTests(4, 4)` before driving a gesture, so the host machine's mouse settings never decide a result.
- **Mouse seams:** `OnMouseDownForTests(button, x, y, shift, control, space)` (the `space` parameter is added in Task 1), `OnMouseMoveForTests`, `OnMouseUpForTests`, `OnMouseDoubleClickForTests`, `OnHostPressedForTests(host, button, hostX, hostY, control)`, `HandleKeyForTests(keyCode, shift, control)`, `OnMouseWheelForTests(delta, x, y)`. `HostFor(node)` is internal and reachable from tests (`InternalsVisibleTo`).
- **Win32 double-click delivery:** the window fires `HandleMouseDown` for the same message BEFORE `HandleMouseDoubleClick`, so a double-click handler always runs inside whatever gesture the press armed; tear that gesture down first (the pattern `RemoveWaypointAt` follows).
- **Drawing-context transforms post-multiply in world space.** `OnPaintContent` establishes the viewport with the pivot dance already in place; `OnPaintForeground` paints in screen space with no transform. Guides, the pending annotation rectangle and grips paint in the foreground pass; annotation handles paint inside `PaintAnnotations` (graph space).
- **Spec corrections carried here:**
  - §6.2 says "`SnapToGrid` extends to resize (the moving edge snaps)". It already does — `UpdateResize` (`NodeGraph.Resize.cs:385-395`) snaps every moving edge. No task re-implements it; Task 4 adds the guide snap beside it.
  - §6.5 says draw mode arms "the next left press-drag-release on empty canvas". This plan also honours a press that lands on a node host: arming is an explicit intent, and a note is most often drawn over the nodes it groups. Stated in Task 12.
  - §6.6 says "Double-click on the label" for an edge. An edge's label chip has no cached rectangle (it is measured at paint time), so an edge enters editing on a double-click anywhere on the edge's stroke; the editor is centred on `EdgePath.LabelAnchor`. Stated in Task 14.
  - §6.1 right button: the menu still goes through `CanvasContextMenu` / `ContextRequested` unchanged; only the moment moves from press to release-without-movement. `GetCursorPos` at release is where the menu opens.

---

## Verified framework facts (read from the code on 2026-08-25)

| Claim the plan relies on | Where | Value |
|---|---|---|
| Left press on blank canvas pans; Shift+left marquees | `NodeGraph.Interaction.cs:191-204` | `BeginMarquee` only under `shift`; else `Panning` + click-to-clear |
| Right press raises the menu immediately | `NodeGraph.Interaction.cs:131-135`, `:215-219` | `RaiseContextRequested` on press, both on canvas and on a host |
| Middle press pans from canvas and from a host | `Interaction.cs:137-143`, `:227-239` | `_gestureButton` records the button; only that button may end the gesture |
| Modifier reads | `Interaction.cs:646`, `Keyboard.cs:460` | `GetKeyState(0x10)` / `(0x11)`; `VirtualKeys.Space = 0x20` exists in `Core/VirtualKeys.cs:16` |
| Drag threshold | `NodeDrag.cs:28-43` | `ExceedsDragThreshold(x, y)` against `_pressX/_pressY`; `SetDragThresholdForTests` |
| Node drag snaps the primary node to the grid | `NodeDrag.cs:148-152` | after computing `targetX/targetY` from `_dragBaseline` |
| Resize snaps every moving edge | `Resize.cs:385-395` | before the min-size clamp at `:399-406` |
| Resize grips: hit radius 6 graph units, visual 4 | `Resize.cs:231-235` | `ResizeHandleHitRadius`, `ResizeHandleVisualRadius` |
| Marquee state | `Selection.cs:241-354` | `_marqueeActive`, screen-space start/current, `CommitMarquee()` replaces the selection by intersection |
| Wheel mid-gesture re-baselines every mode | `Interaction.cs:563-639` | pan, node drag, connection, marquee anchor, resize |
| Hit-testing walks `Children` in reverse; paint is child order | `Hover.cs:555-571`, `ContainerControl.cs` | `NodeAt` reads hosts from `Children` |
| `ContainerControl` child mutation | `ContainerControl.cs:46-110, 197-207, 213-220` | `Insert`, `Remove` (disposes), `BringToFront`, `Detach`; `_children` is a private `List<Control>` |
| Overlay is added in the constructor and must stay last | `NodeGraph.cs:29`, `GraphOverlayLayer.cs` | `PaintOnTop = true`, `IsHitTestVisible = false` |
| Attachment index | `Attachment.cs:141-160` | `ParentOf(node)` resolves dangling ids to null; `HasAncestorIn`; `_hasAttachments` sticky flag |
| Annotations paint before edges, inside the viewport transform | `EdgeRendering.cs:476`, `Annotations.cs:419-460` | `PaintAnnotations(ctx)` in graph units |
| Annotation hit is border band or caption band only | `Annotations.cs:481-516` | interior deliberately does not hit |
| Annotation selection is single | `Annotations.cs:518-561` | `SelectAnnotation(GraphAnnotation?)`, `_selectedAnnotation` |
| `GraphAnnotation.Width/Height` throw on ≤ 0 | `GraphAnnotation.cs:383-408` | every gesture must clamp before writing |
| `OnAnnotationRemoved` does not prune gestures | `Annotations.cs:390-401` | Task 10 adds it |
| Foreground pass | `EdgeRendering.cs:548-598` | early-returns unless connecting, marquee or grips; clips to `contentArea` |
| Edge label anchor | `IEdgeRouter.cs:43`, `EdgeDecoration.cs:216-240` | `EdgePath.LabelAnchor`; chip measured at paint time |
| Node label notification | `GraphNode.cs:158-168`, `NodeGraph.cs:139-157` | `Label` setter → `OnNodeLabelChanged` → `NodeLabelChanged` event |
| Shape label rect | `Shapes/IShapeGeometry.cs`, `ShapeGeometryRegistry.For(shape)` | `LabelRect(w, h, placement)` returns `ShapeRect(X, Y, Width, Height)` in node-local units |
| `TextBox` | `TextBox.cs:391-556` | single-line by default (`IsMultiline => false`), `Submitted`, `Cancelled`, `FocusLost`, `Focus()`, `Select(start, length)`, `RaiseSubmittedForTest()`, `HandleEscapeKey()` |
| Continuous frame ticks | `Control.cs:142-160`, `Graphics/FrameScheduler.cs:150-154` | `StartFrameTicks()` / `StopFrameTicks()` (protected), `IFrameTickable.OnFrameTick(float deltaMs)`; registration defers until a window exists, so headless tests call the tick directly |
| Toolbar chrome anchoring | `Overlay.cs:206-230` | `AnchorToNode`, `AnchorToPoint` set `chrome.X/Y`; `ReanchorToolbars()` runs on every viewport change and node move |
| `GraphObjectToolbar` items | `GraphObjectToolbar.cs` | `MenuItem` + `Darkraise.Mvvm.RelayCommand`; `IconKind.ChevronsUp/ChevronUp/ChevronDown/ChevronsDown` exist |
| JSON helpers | `NodeGraph.Json.cs` | `OptionalString`, `OptionalSingle`, `OptionalBoolean`, `ParseEnum`; there is no `OptionalInt32` (Task 15 adds it) |
| Existing tests that press Left on blank canvas expecting a pan | `NodeGraphPanZoomTests.cs` (`Canvas()` fixture, several tests incl. `:140-172`), `NodeGraphSelectionTests.cs:497-506` | Task 1 migrates them |
| Modder consumer | `D:/Repositories/Personal/darkraise-modder/src/DarkraiseModder/Views/Studio/ScriptGraphView.cs:72-105` | uses `CanvasContextMenu` on blank canvas; sets no drag mode; env-gated suites `MODDER_SCRIPTVISUALSTEST`, `MODDER_SCRIPTEDITTEST`, `MODDER_SCRIPTVIEWTEST` |

---

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `Controls/NodeGraph/NodeGraph.DragMode.cs` | `CanvasDragMode` enum, `CanvasDragMode` property, pan-alternative resolution, right-release menu | 1, 2 |
| `Controls/NodeGraph/NodeGraph.Interaction.cs` | Press / move / release dispatch for every new mode | 1, 2, 5, 10, 11, 12, 14 |
| `Controls/NodeGraph/NodeGraph.Selection.cs` | Marquee additive / toggle commit | 2 |
| `Controls/NodeGraph/NodeGraph.Guides.cs` | `AlignmentGuides`, `GuideTolerance`, candidate scan, drag and resize snapping, guide paint | 3, 4 |
| `Controls/NodeGraph/NodeGraph.NodeDrag.cs`, `NodeGraph.Resize.cs` | Guide snap call sites; baseline shifts for auto-pan | 3, 4, 5 |
| `Controls/NodeGraph/NodeGraph.AutoPan.cs` | `IFrameTickable` implementation, margin, velocity, baseline shifting | 5 |
| `Controls/ContainerControl.cs` | `ReorderChildren` | 6 |
| `Controls/NodeGraph/GraphNode.cs` | `ZIndex`, `LabelEditable` | 7, 13 |
| `Controls/NodeGraph/NodeGraph.ZOrder.cs` | Host re-sorting, the four commands, `ZOrderChanged`, toolbar items | 7, 8 |
| `Controls/NodeGraph/NodeGraph.cs`, `NodeGraph.Attachment.cs` | Re-sort hooks on add / replace / attach | 7 |
| `Controls/NodeGraph/GraphBounds.cs` | `GraphBounds` record struct | 9 |
| `Controls/NodeGraph/GraphAnnotation.cs` | `Movable`, `Resizable`, `Bounds` | 9 |
| `Controls/NodeGraph/NodeGraphEvents.cs` | Annotation bounds / drawn args, z-order args, label-edited args | 8, 9, 13 |
| `Controls/NodeGraph/NodeGraph.AnnotationEdit.cs` | Annotation move and resize gestures, corner handles | 10, 11 |
| `Controls/NodeGraph/NodeGraph.Annotations.cs` | Handle painting, gesture prune on removal | 10, 11 |
| `Controls/NodeGraph/NodeGraph.AnnotationDraw.cs` | `BeginDrawAnnotation` one-shot mode | 12 |
| `Controls/NodeGraph/NodeGraph.EdgeRendering.cs` | Foreground pass: guides, pending annotation rectangle | 4, 12 |
| `Controls/NodeGraph/GraphEdge.cs` | `LabelEditable` | 13 |
| `Controls/NodeGraph/NodeGraph.LabelEdit.cs` | Inline editor lifecycle and placement | 14 |
| `Controls/TextBox.cs` | `RaiseFocusLostForTest` seam | 14 |
| `Controls/NodeGraph/NodeGraph.Overlay.cs` | Editor re-anchoring | 14 |
| `Controls/NodeGraph/NodeGraph.Json.cs` | `zIndex`, `labelEditable`, `movable`, `resizable` | 15 |
| `Builder/NodeGraphBuilder.cs`, `Builder/GraphInteractionExtensions.cs`, `samples/.../NodeGraphEditor.cs` | Fluent helpers, demo coverage | 16 |

Tests, one class per task unless stated: `NodeGraphDragModeTests`, `NodeGraphMarqueeTests` (extended), `NodeGraphGuideTests`, `NodeGraphAutoPanTests`, `ContainerControlOrderTests`, `NodeGraphZOrderTests`, `NodeGraphAnnotationModelTests`, `NodeGraphAnnotationGestureTests`, `NodeGraphAnnotationDrawTests`, `NodeGraphLabelEditTests`, `NodeGraphJsonV3Tests` (extended), `NodeGraphBuilderTests` (extended).

---
### Task 1: Canvas drag mode and the pan alternatives

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`OnMouseDown`, `OnMouseDownForTests`, `PressCanvas`, `PressHost`, `OnMouseUp`)
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphPanZoomTests.cs`, `tests/Darkraise.Tests/Win32UI/NodeGraphSelectionTests.cs` (migrate the left-drag-pans assumptions)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphDragModeTests.cs`

**Interfaces:**
- Consumes: `InteractionMode`, `_gestureButton`, `_pressX/_pressY`, `_panOrigin`, `BeginMarquee`, `RaiseContextRequested`, `ExceedsDragThreshold`, `Core.VirtualKeys.Space`.
- Produces: `public enum CanvasDragMode { Marquee, Pan }` (top-level, in `NodeGraph.DragMode.cs`, the way `GraphResizeHandle` lives in `NodeGraph.Resize.cs`); `public CanvasDragMode CanvasDragMode { get; set; }` default `Marquee`; `private static bool IsSpaceDown()`; `private bool WantsPan(MouseButton button, bool control, bool space)`; `internal void OnMouseDownForTests(MouseButton button, int x, int y, bool shift = false, bool control = false, bool space = false)`; right-button pan with menu on release-without-movement (`_rightMenuPending`); `internal bool ContextMenuRaisedForTests` counter seam `ContextRequestCountForTests`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphDragModeTests
{
    public NodeGraphDragModeTests() => ThemeManager.Initialize();

    internal static NodeGraph Canvas()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        return graph;
    }

    [Fact]
    public void DefaultModeIsMarquee()
    {
        Assert.Equal(CanvasDragMode.Marquee, Canvas().CanvasDragMode);
    }

    [Fact]
    public void LeftDragOnBlankCanvasMarqueesByDefault()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(50, 50);
        graph.OnMouseUpForTests(MouseButton.Left, 50, 50);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal(new GraphViewport(0f, 0f, 1f), graph.Viewport);
    }

    [Fact]
    public void LeftDragPansWhenTheModeIsPan()
    {
        var graph = Canvas();
        graph.CanvasDragMode = CanvasDragMode.Pan;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(520, 430);
        graph.OnMouseUpForTests(MouseButton.Left, 520, 430);
        Assert.Equal(20f, graph.Viewport.X, 3);
        Assert.Equal(30f, graph.Viewport.Y, 3);
    }

    [Theory]
    [InlineData(false, true, false)] // Ctrl + left
    [InlineData(false, false, true)] // Space + left
    public void ModifiedLeftDragPansInMarqueeMode(bool shift, bool control, bool space)
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400, shift, control, space);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(510, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 510, 400);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void MiddleDragPansInMarqueeMode()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Middle, 500, 400);
        graph.OnMouseMoveForTests(515, 400);
        graph.OnMouseUpForTests(MouseButton.Middle, 515, 400);
        Assert.Equal(15f, graph.Viewport.X, 3);
    }

    [Fact]
    public void RightDragPansAndOpensNoMenu()
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(530, 400);
        graph.OnMouseUpForTests(MouseButton.Right, 530, 400);

        Assert.Equal(30f, graph.Viewport.X, 3);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void RightClickWithoutMovementOpensTheMenuOnRelease()
    {
        var graph = Canvas();
        GraphContextEventArgs? args = null;
        graph.ContextRequested += (_, e) => args = e;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Null(args);
        graph.OnMouseUpForTests(MouseButton.Right, 501, 400);

        Assert.NotNull(args);
        Assert.Equal(500f, args.Position.X, 3);
        Assert.Equal(new GraphViewport(0f, 0f, 1f), graph.Viewport);
    }

    [Fact]
    public void RightClickOnANodeReportsTheNodeOnRelease()
    {
        var graph = Canvas();
        var node = graph.Nodes["a"]!;
        var host = graph.HostFor(node)!;
        GraphContextEventArgs? args = null;
        graph.ContextRequested += (_, e) => args = e;

        graph.OnHostPressedForTests(host, MouseButton.Right, 10, 10);
        Assert.Null(args);
        graph.OnMouseUpForTests(MouseButton.Right, 110, 110);

        Assert.NotNull(args);
        Assert.Same(node, args.Node);
    }

    [Fact]
    public void RightDragFromANodePansWithoutAMenu()
    {
        var graph = Canvas();
        var host = graph.HostFor(graph.Nodes["a"]!)!;
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnHostPressedForTests(host, MouseButton.Right, 10, 10);
        graph.OnMouseMoveForTests(140, 110);
        graph.OnMouseUpForTests(MouseButton.Right, 140, 110);

        Assert.Equal(0, raised);
        Assert.Equal(30f, graph.Viewport.X, 3);
    }

    [Fact]
    public void ARightPressDuringALeftGestureIsIgnored()
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);

        graph.OnMouseDownForTests(MouseButton.Right, 520, 420);
        graph.OnMouseUpForTests(MouseButton.Right, 520, 420);

        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ALockedGraphStillOpensTheMenuOnRightRelease()
    {
        var graph = Canvas();
        graph.Interactive = false;
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Right, 500, 400);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ALockedGraphStillPansWithTheLeftButtonInMarqueeMode()
    {
        // A locked graph cannot marquee-select, so the plain left drag falls back to a pan.
        var graph = Canvas();
        graph.Interactive = false;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(510, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 510, 400);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphDragModeTests"`
Expected: build errors on `CanvasDragMode` and the six-argument `OnMouseDownForTests`.

- [ ] **Step 3: Write `NodeGraph.DragMode.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

/// <summary>
/// What a plain left drag on blank canvas does. <see cref="Marquee"/> is the diagramming default
/// (drag to select, modifier to pan); <see cref="Pan"/> is the flow-editor behaviour every
/// consumer had before Spec 3, still selectable per graph.
/// </summary>
public enum CanvasDragMode
{
    Marquee,
    Pan,
}

public partial class NodeGraph
{
    /// <summary>
    /// The plain-left-drag behaviour on blank canvas. Pan is always available regardless of the
    /// mode: Space + left drag, Ctrl + left drag, middle drag and right drag all pan.
    /// </summary>
    public CanvasDragMode CanvasDragMode { get; set; } = CanvasDragMode.Marquee;

    /// <summary>
    /// A right press arms a pan and remembers that a release inside the click tolerance should
    /// open the menu instead. The menu used to open on press, which made a right drag impossible;
    /// consumers keep their menus, they appear on release.
    /// </summary>
    private bool _rightMenuPending;

    internal int ContextRequestCountForTests { get; private set; }

    /// <summary>
    /// Whether this press is a pan. The right button always pans (menu decided at release), the
    /// middle button always pans, and the left button pans under Ctrl or Space, when the graph is
    /// locked (nothing to select), or when the mode says so.
    /// </summary>
    private bool WantsPan(MouseButton button, bool control, bool space) =>
        button switch
        {
            MouseButton.Right => true,
            MouseButton.Middle => true,
            MouseButton.Left => control || space || !Interactive || CanvasDragMode == CanvasDragMode.Pan,
            _ => false,
        };

    private void BeginPan(MouseButton button, int screenX, int screenY)
    {
        _pressX = screenX;
        _pressY = screenY;
        _panOrigin = Viewport;
        _gestureButton = button;
        _rightMenuPending = button == MouseButton.Right;
        _mode = InteractionMode.Panning;
        CaptureMouse();
    }

    /// <summary>
    /// The end of a pan. A right release that never left the click tolerance is the context-menu
    /// gesture; the menu is raised AFTER the mode is cleared and the capture released, so a
    /// handler that re-enters the graph (or shows a modal popup) sees an idle canvas.
    /// </summary>
    private void EndPan(MouseButton button, int screenX, int screenY)
    {
        bool moved = ExceedsDragThreshold(screenX, screenY);
        bool menu = _rightMenuPending && button == MouseButton.Right && !moved;
        bool clear = button == MouseButton.Left && !moved && _pressClearedSelection;
        int pressX = _pressX;
        int pressY = _pressY;
        _rightMenuPending = false;
        _pressClearedSelection = false;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();

        // Reported at the PRESS point: that is where the user aimed, and the release may sit a
        // pixel or two away inside the click tolerance.
        if (menu)
        {
            ContextRequestCountForTests++;
            RaiseContextRequested(pressX, pressY);
            return;
        }

        if (clear)
            ClearSelection();
    }

    private static bool IsSpaceDown() => (NativeMethods.GetKeyState(VirtualKeys.Space) & 0x8000) != 0;
}
```

- [ ] **Step 4: Rewire `NodeGraph.Interaction.cs`**

Replace `OnMouseDown` / `OnMouseDownForTests`:

```csharp
    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        PressCanvas(button, x, y, IsShiftDown(), IsControlDown(), IsSpaceDown());

    /// <summary>Test seam: headless callers have no real keyboard state to synthesise modifiers from.</summary>
    internal void OnMouseDownForTests(MouseButton button, int x, int y, bool shift = false, bool control = false, bool space = false) =>
        PressCanvas(button, x, y, shift, control, space);
```

In `PressCanvas(MouseButton button, int x, int y, bool shift, bool control, bool space)`:
- Delete the `if (button == MouseButton.Right) { RaiseContextRequested(x, y); return; }` block and the `if (button is not (Left or Middle)) return;` guard; replace both with:

```csharp
        if (button is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))
            return;

        // A pan press touches nothing under the pointer: no reconnect, grip, handle, edge or
        // annotation check. Right and middle always pan; left pans under Ctrl/Space, on a locked
        // graph, or in Pan mode.
        if (button != MouseButton.Left || (WantsPan(button, control, space) && !shift))
        {
            BeginPan(button, x, y);
            return;
        }

        _pressX = x;
        _pressY = y;
        _panOrigin = Viewport;
        _gestureButton = button;
```

- Every remaining `Interactive && button == MouseButton.Left &&` guard in the reconnect / grip / handle / resize / edge / annotation branches stays as is.
- Replace the tail (from `if (Interactive && button == MouseButton.Left && shift)` to the end of the method) with:

```csharp
        // Blank canvas with the left button in Marquee mode (a modified or locked press already
        // panned above). Shift still marquees in Pan mode, as it always did.
        if (CanvasDragMode == CanvasDragMode.Marquee || shift)
        {
            BeginMarquee(x, y);
            return;
        }

        _pressClearedSelection = true;
        BeginPan(button, x, y);
```

In `PressHost`: change the signature to `PressHost(GraphNodeHost host, MouseButton button, int hostX, int hostY, bool control, bool space)`, `OnHostPressed` to call `PressHost(host, button, hostX, hostY, IsControlDown(), IsSpaceDown())`, and `OnHostPressedForTests` to take `bool control = false, bool space = false`. Ctrl + left on a host stays the additive-select toggle (`:288-292`); only Space, middle and right pan from a host. Replace the `if (button == MouseButton.Right) { RaiseContextRequested(...); return; }` block, the following `if (button is not (Left or Middle)) return;`, and the whole `if (button == MouseButton.Middle) { ... }` block with:

```csharp
        if (button is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))
            return;

        int screenX = host.X + hostX;
        int screenY = host.Y + hostY;

        // Claimed as a pan here, before the focus claim below: InputRouter's own rule is that a
        // middle press must not steal keyboard focus, and a middle-drag pan starting over blank
        // canvas takes none. A right press is a pan too now, with the menu decided at release.
        if (button != MouseButton.Left || space)
        {
            BeginPan(button, screenX, screenY);
            return;
        }
```

(the existing `int screenX/screenY` declarations that followed the old middle block are removed, since they are declared above now.)

In `OnMouseUp`: replace everything from `if (_mode == InteractionMode.Panning && button != _gestureButton) return;` to the end of the method with:

```csharp
        if (_mode == InteractionMode.Panning)
        {
            if (button != _gestureButton)
                return;

            EndPan(button, x, y);
            return;
        }

        _pressClearedSelection = false;
```

- [ ] **Step 5: Migrate the existing tests that assumed left-drag pans**

In `NodeGraphPanZoomTests.cs`, every test that calls `graph.OnMouseDown(MouseButton.Left, ...)` on blank canvas and asserts a viewport change (`PanningPreservesZoom`, the mid-pan wheel test at `:140-155`, `ReleasingADifferentButton_DoesNotEndThePan` at `:158-172`, and any sibling using the `Canvas()` fixture the same way) sets `graph.CanvasDragMode = CanvasDragMode.Pan;` right after constructing the graph. Do not change their assertions. `MiddleDragFromNodeChrome_PansTheViewport` needs no change.

In `NodeGraphSelectionTests.cs:497-506` (`LockingBetweenPressAndRelease_DoesNotClearTheSelection`): add `graph.CanvasDragMode = CanvasDragMode.Pan;` after `ThreeNodes()` so the test still exercises the click-to-clear arm it was written for. Add a sibling right below it:

```csharp
    [Fact]
    public void LockingBetweenPressAndRelease_CancelsTheMarquee()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDown(MouseButton.Left, 700, 500); // blank canvas: marquee by default
        graph.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }
```

- [ ] **Step 6: Run the NodeGraph suites**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass. If a test outside the two migrated files fails because it pressed Left on blank canvas expecting a pan, migrate it the same way (set `CanvasDragMode.Pan`) and list it in the commit body.

- [ ] **Step 7: Build for warnings and commit**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug 2>&1 | Select-String "Warning\(s\)"` then `dotnet build-server shutdown`.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphDragModeTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphPanZoomTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphSelectionTests.cs
git commit -m "feat(nodegraph): marquee-default drag mode and pan alternatives"
```

---

### Task 2: Marquee modifiers and click-to-clear

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs` (`BeginMarquee`, `CommitMarquee`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`PressCanvas` marquee call, `OnMouseUp` marquee branch)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarqueeTests.cs` (append)

**Interfaces:**
- Consumes: Task 1's `CanvasDragMode`, `BeginMarquee`, `CommitMarquee`.
- Produces: `private void BeginMarquee(int x, int y, bool additive, bool toggle)`; `CommitMarquee()` reading `_marqueePending` to tell a click from a sweep; `internal void BeginMarqueeForTests(int x, int y, bool additive = false, bool toggle = false)`; the interaction matrix theory.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Append the failing tests to `NodeGraphMarqueeTests.cs`**

Add this fixture to the class (beside whatever fixture it already has): node `a` at (100,100) 80×40 and node `b` at (300,300) 80×40, threshold pinned.

```csharp
    private static NodeGraph Fixture()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 300f, Width = 80f, Height = 40f });
        return graph;
    }

    [Fact]
    public void ShiftMarqueeAddsToTheSelection()
    {
        var graph = Fixture();
        var a = graph.Nodes["a"]!;
        graph.SelectNode(a);

        // Sweep a rectangle that contains only node b.
        var b = graph.Nodes["b"]!;
        var tl = graph.GraphToScreen(b.X - 10f, b.Y - 10f);
        var br = graph.GraphToScreen(b.X + 10f, b.Y + 10f);
        graph.OnMouseDownForTests(MouseButton.Left, (int)tl.X, (int)tl.Y, shift: true);
        graph.OnMouseMoveForTests((int)br.X, (int)br.Y);
        graph.OnMouseUpForTests(MouseButton.Left, (int)br.X, (int)br.Y);

        Assert.Contains(a, graph.SelectedNodes);
        Assert.Contains(b, graph.SelectedNodes);
    }

    [Fact]
    public void CtrlMarqueeTogglesMembership()
    {
        var graph = Fixture();
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        graph.SelectNode(a);
        graph.SelectNode(b, additive: true);

        var tl = graph.GraphToScreen(b.X - 10f, b.Y - 10f);
        var br = graph.GraphToScreen(b.X + 10f, b.Y + 10f);
        graph.OnMouseDownForTests(MouseButton.Left, (int)tl.X, (int)tl.Y, control: true);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests((int)br.X, (int)br.Y);
        graph.OnMouseUpForTests(MouseButton.Left, (int)br.X, (int)br.Y);

        Assert.Contains(a, graph.SelectedNodes);
        Assert.DoesNotContain(b, graph.SelectedNodes);
    }

    [Fact]
    public void AClickOnBlankCanvasClearsTheSelection()
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590);
        graph.OnMouseUpForTests(MouseButton.Left, 791, 590);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void AShiftClickOnBlankCanvasKeepsTheSelection()
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590, shift: true);
        graph.OnMouseUpForTests(MouseButton.Left, 790, 590);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void TheMarqueePaintsOnlyOnceItHasMoved()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590);
        Assert.False(graph.IsMarqueeActiveForTests);
        graph.OnMouseMoveForTests(700, 500);
        Assert.True(graph.IsMarqueeActiveForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 700, 500);
        Assert.False(graph.IsMarqueeActiveForTests);
    }

    /// <summary>Spec 3 §10: every (button, modifier, moved) cell against both drag modes.</summary>
    [Theory]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Left, "", true, "Marquee", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Left, "", false, "Marquee", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Left, "shift", true, "Marquee", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Left, "control", true, "Marquee", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Left, "space", true, "Panning", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Middle, "", true, "Panning", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Middle, "shift", true, "Panning", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Right, "", true, "Panning", false)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Right, "", false, "Panning", true)]
    [InlineData(CanvasDragMode.Marquee, MouseButton.Right, "control", false, "Panning", true)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Left, "", true, "Panning", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Left, "shift", true, "Marquee", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Left, "control", true, "Panning", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Left, "space", true, "Panning", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Middle, "", true, "Panning", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Right, "", true, "Panning", false)]
    [InlineData(CanvasDragMode.Pan, MouseButton.Right, "", false, "Panning", true)]
    public void InteractionMatrix(CanvasDragMode mode, MouseButton button, string modifier, bool moved, string expectedMode, bool menu)
    {
        var graph = Fixture();
        graph.CanvasDragMode = mode;
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(button, 790, 590, shift: modifier == "shift", control: modifier == "control", space: modifier == "space");
        Assert.Equal(expectedMode, graph.CurrentModeForTests.ToString());

        int end = moved ? 700 : 790;
        graph.OnMouseMoveForTests(end, 590);
        graph.OnMouseUpForTests(button, end, 590);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(menu ? 1 : 0, raised);
        if (expectedMode == "Panning" && moved)
            Assert.Equal(-90f, graph.Viewport.X, 3);
        else
            Assert.Equal(0f, graph.Viewport.X, 3);
    }
```

Spec §6.1 lists "Ctrl + drag" among the pans AND "Ctrl + marquee toggles membership"; the two cannot both hold for one press. Resolution carried by this task, matching the table above: **Ctrl + left on blank canvas is a toggle marquee in Marquee mode and a pan in Pan mode**; Space, middle and right are the mode-independent pans. `WantsPan` in `NodeGraph.DragMode.cs` therefore drops `control` from its Left arm:

```csharp
            MouseButton.Left => space || !Interactive || CanvasDragMode == CanvasDragMode.Pan,
```

Ctrl-in-Marquee then reaches the tail of `PressCanvas` (`BeginMarquee` with `toggle: control`); Ctrl-in-Pan reaches `BeginPan` because `WantsPan` is true and `shift` is false. In Task 1's `NodeGraphDragModeTests`, drop the `(false, true, false)` row from `ModifiedLeftDragPansInMarqueeMode` (Ctrl now toggles) and keep the Space row.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphMarqueeTests"`
Expected: `ShiftMarqueeAddsToTheSelection`, `CtrlMarqueeTogglesMembership`, `TheMarqueePaintsOnlyOnceItHasMoved` and several matrix rows fail.

- [ ] **Step 3: Extend the marquee state in `NodeGraph.Selection.cs`**

Replace the fields and `BeginMarquee`/`BeginMarqueeForTests`/`CommitMarquee`:

```csharp
    private bool _marqueeActive;

    /// <summary>The press that will become a marquee once the pointer leaves the click tolerance.
    /// A plain click on blank canvas is not a zero-area selection; it clears (or, modified, does nothing).</summary>
    private bool _marqueePending;

    private bool _marqueeAdditive;

    private bool _marqueeToggle;

    private int _marqueeStartX;

    private int _marqueeStartY;

    private int _marqueeCurrentX;

    private int _marqueeCurrentY;

    internal bool IsMarqueeActiveForTests => _marqueeActive;

    internal (float X, float Y, float W, float H) MarqueeRectForTests => MarqueeScreenRect();

    internal void BeginMarqueeForTests(int x, int y, bool additive = false, bool toggle = false)
    {
        _gestureButton = MouseButton.Left;
        BeginMarquee(x, y, additive, toggle);
        _marqueePending = false;
        _marqueeActive = true;
    }

    private void BeginMarquee(int x, int y, bool additive, bool toggle)
    {
        _marqueeActive = false;
        _marqueePending = true;
        _marqueeAdditive = additive;
        _marqueeToggle = toggle;
        _marqueeStartX = _marqueeCurrentX = x;
        _marqueeStartY = _marqueeCurrentY = y;
        _mode = InteractionMode.Marquee;
        CaptureMouse();
    }

    private void UpdateMarquee(int x, int y)
    {
        if (_marqueePending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;
            _marqueePending = false;
            _marqueeActive = true;
        }

        _marqueeCurrentX = x;
        _marqueeCurrentY = y;
        Invalidate();
    }

    private void CancelMarquee()
    {
        _marqueeActive = false;
        _marqueePending = false;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
    }
```

And `CommitMarquee`:

```csharp
    /// <summary>
    /// Commit the marquee. A press that never became a rectangle is a click on blank canvas: plain,
    /// it clears the selection; with Shift or Ctrl it leaves the selection alone. A real rectangle
    /// selects nodes by INTERSECTION (a node partly inside counts, matching Figma/Blender rather
    /// than xyflow's full containment); Shift adds them, Ctrl toggles each, plain replaces. Edge
    /// membership is decided once at the end: an edge is selected when both its endpoints are.
    /// </summary>
    private void CommitMarquee()
    {
        bool wasClick = _marqueePending;
        _marqueeActive = false;
        _marqueePending = false;

        if (wasClick)
        {
            if (!_marqueeAdditive && !_marqueeToggle)
                ClearSelection();
            return;
        }

        var (rx, ry, rw, rh) = MarqueeScreenRect();
        var topLeft = ScreenToGraph(rx, ry);
        var bottomRight = ScreenToGraph(rx + rw, ry + rh);

        var previousNodes = new HashSet<GraphNode>(_selectedNodes);
        var previousEdges = new HashSet<GraphEdge>(_selectedEdges);
        bool hadAnnotation = _selectedAnnotation is not null;

        List<GraphNode> hit = [];
        foreach (var node in Nodes)
        {
            if (!node.Selectable || !node.Visible)
                continue;

            bool intersects =
                node.X < bottomRight.X
                && node.X + node.EffectiveWidth > topLeft.X
                && node.Y < bottomRight.Y
                && node.Y + node.EffectiveHeight > topLeft.Y;
            if (intersects)
                hit.Add(node);
        }

        if (_marqueeAdditive || _marqueeToggle)
        {
            // Backdrop never mixes with content: any modified marquee still drops the annotation.
            DeselectAnnotationCore();
            foreach (var edge in _selectedEdges)
                edge.Selected = false;
            _selectedEdges.Clear();

            foreach (var node in hit)
            {
                if (_marqueeToggle && _selectedNodes.Remove(node))
                    node.Selected = false;
                else if (!_selectedNodes.Contains(node))
                {
                    _selectedNodes.Add(node);
                    node.Selected = true;
                }
            }
        }
        else
        {
            DeselectAllCore();
            foreach (var node in hit)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }
        }

        foreach (var edge in Edges)
        {
            var source = Nodes[edge.SourceId];
            var target = Nodes[edge.TargetId];
            if (source is not null && target is not null && source.Selected && target.Selected)
            {
                edge.Selected = true;
                _selectedEdges.Add(edge);
            }
        }

        bool changed = hadAnnotation || !previousNodes.SetEquals(_selectedNodes) || !previousEdges.SetEquals(_selectedEdges);
        if (changed)
            RaiseSelectionChanged();
        else
            Invalidate();
    }
```

- [ ] **Step 4: Pass the modifiers from `PressCanvas`**

In `NodeGraph.Interaction.cs`, the tail written in Task 1 becomes:

```csharp
        if (CanvasDragMode == CanvasDragMode.Marquee || shift)
        {
            BeginMarquee(x, y, additive: shift, toggle: control && !shift);
            return;
        }
```

and `WantsPan` in `NodeGraph.DragMode.cs` becomes the final form from Step 1. In `OnMouseUp`, the Marquee branch is unchanged (it already calls `CommitMarquee()` after clearing the mode and capture). The `_marqueeActive` check in `OnPaintForeground` already hides the rectangle until it has moved.

- [ ] **Step 5: Run the NodeGraph suites**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass, including Task 1's file after its theory row is dropped. Any existing marquee test that called `BeginMarqueeForTests` then `OnMouseUp` without a move still passes because the seam marks the marquee active.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.DragMode.cs tests/Darkraise.Tests/Win32UI/NodeGraphMarqueeTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphDragModeTests.cs
git commit -m "feat(nodegraph): additive and toggle marquee, click-to-clear"
```

---

### Task 3: Alignment guides for node drag

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Guides.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs` (`UpdateNodeDrag`, `EndNodeDrag`, `CancelNodeDrag`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphGuideTests.cs`

**Interfaces:**
- Consumes: `_draggingNodes`, `_dragBaseline`, `_dragPrimary`, `SnapToGrid`/`SnapGrid`, `Viewport.Zoom`, `IntersectsViewport`, `HasAncestorIn`, `HostFor`.
- Produces: `public bool AlignmentGuides { get; set; } = true`; `internal const float GuideTolerance = 6f` (screen px); `public readonly record struct AlignmentGuide(bool Vertical, float Position)` (top-level, same file); `internal IReadOnlyList<AlignmentGuide> ActiveGuidesForTests`; `private (float Dx, float Dy) SnapRectToGuides(float left, float top, float width, float height, IReadOnlyList<GraphNode> exclude)`; `private float? SnapValueToGuides(float value, bool vertical, IReadOnlyList<GraphNode> exclude)`; `private void ClearGuides()`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphGuideTests
{
    public NodeGraphGuideTests() => ThemeManager.Initialize();

    /// <summary>Anchor node a at (100,100) 80x40; the dragged node b starts at (300,300) 80x40.</summary>
    internal static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 300f, Width = 80f, Height = 40f });
        return graph;
    }

    private static void Drag(NodeGraph graph, GraphNode node, int toX, int toY)
    {
        graph.BeginNodeDragForTests(node, (int)node.X + 10, (int)node.Y + 10);
        graph.OnMouseMoveForTests(toX + 10, toY + 10);
    }

    [Fact]
    public void GuidesAreOnByDefault()
    {
        Assert.True(TwoNodes().AlignmentGuides);
    }

    [Fact]
    public void DraggingSnapsTheLeftEdgeToAnotherNodesLeft()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300); // b left 104 vs a left 100
        Assert.Equal(100f, b.X, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 100f);
    }

    [Fact]
    public void TheNearestCandidateLineWins()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 146, 300); // left 146 is 6 from a's centre 140; centre 186 is 6 from a's right 180: exact tie, both give X = 140
        Assert.Equal(140f, b.X, 3);
    }

    [Fact]
    public void DraggingSnapsACentreToAnotherNodesEdge()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 143, 300); // left 143 vs a's centre 140 and centre 183 vs a's right 180 both measure 3; the candidate line found first (140) is recorded
        Assert.Equal(140f, b.X, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 140f);
    }

    [Fact]
    public void DraggingSnapsTopAndBottom()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;

        Drag(graph, b, 300, 103); // top 103 vs a top 100
        Assert.Equal(100f, b.Y, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => !g.Vertical && g.Position == 100f);
        graph.OnMouseUpForTests(MouseButton.Left, 310, 113);

        Drag(graph, b, 300, 150); // top 150, middle 170, bottom 190 vs a 100/120/140: nearest is 10 away -> no snap
        Assert.Equal(150f, b.Y, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 310, 160);

        Drag(graph, b, 300, 96); // bottom 136 vs a bottom 140 -> snaps, top = 100
        Assert.Equal(100f, b.Y, 3);
    }

    [Fact]
    public void OutsideTheToleranceNothingSnaps()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 107, 300); // 7 > 6
        Assert.Equal(107f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void ToleranceIsInScreenPixels()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 620, 620);
        graph.OnMouseMoveForTests(224, 620); // b left lands at 102 graph = 4 screen px from a's left: inside the 6 px tolerance
        Assert.Equal(100f, b.X, 3);

        graph.OnMouseMoveForTests(230, 620); // 105 graph = 10 screen px away: outside
        Assert.Equal(105f, b.X, 3);
    }

    [Fact]
    public void GuidesBeatTheGrid()
    {
        var graph = TwoNodes();
        graph.SnapToGrid = true;
        graph.SnapGrid = new Size(15, 15);
        graph.Nodes["a"]!.SetPosition(103f, 100f);
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 108, 300); // grid would give 105; a's left 103 is within tolerance -> 103
        Assert.Equal(103f, b.X, 3);
    }

    [Fact]
    public void DisabledGuidesNeverSnap()
    {
        var graph = TwoNodes();
        graph.AlignmentGuides = false;
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300);
        Assert.Equal(104f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void DraggedNodesAreNotTheirOwnCandidates()
    {
        var graph = TwoNodes();
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        graph.SelectNode(a);
        graph.SelectNode(b, additive: true);
        Drag(graph, b, 304, 300); // a moves too; must not snap b to a
        Assert.Equal(304f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void GuidesClearWhenTheDragEnds()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300);
        Assert.NotEmpty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 114, 310);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void OffscreenNodesAreNotCandidates()
    {
        var graph = TwoNodes();
        graph.Nodes["a"]!.SetPosition(-2000f, 100f);
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 300, 103);
        Assert.Equal(103f, b.Y, 3);
    }
}
```

Tie-breaking: `NearestGuideDelta` keeps the first strictly-nearer match while iterating candidate lines `[start, centre, end]` outermost and own lines innermost, so on an exact tie the candidate's earlier line wins. The two "tie" tests above assert only what both outcomes agree on (`X == 140`), plus the guide the deterministic order actually records.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphGuideTests"`
Expected: build errors on `AlignmentGuides`, `ActiveGuidesForTests`.

- [ ] **Step 3: Write `NodeGraph.Guides.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>One helper line shown while a drag or resize is snapped to another node's edge or centre. Graph units.</summary>
public readonly record struct AlignmentGuide(bool Vertical, float Position);

public partial class NodeGraph
{
    /// <summary>Show and snap to helper lines against other visible nodes during node drag and resize. Default true.</summary>
    public bool AlignmentGuides { get; set; } = true;

    [ThemeExempt("snap distance in screen pixels - interaction geometry, not themed chrome")]
    internal const float GuideTolerance = 6f;

    private readonly List<AlignmentGuide> _activeGuides = [];

    internal IReadOnlyList<AlignmentGuide> ActiveGuidesForTests => _activeGuides;

    /// <summary>
    /// The nodes a snap may align against: visible, on screen, and neither being moved nor
    /// attached below something being moved. Cost is O(visible) per move, which is what Spec 3
    /// §6.2 budgets; a dense viewport is the consumer's layout problem, not this loop's.
    /// </summary>
    private IEnumerable<GraphNode> GuideCandidates(IReadOnlyList<GraphNode> exclude)
    {
        foreach (var node in Nodes)
        {
            if (!node.Visible || exclude.Contains(node) || HasAncestorIn(node, exclude))
                continue;
            if (HostFor(node) is not { IsInViewport: true })
                continue;
            yield return node;
        }
    }

    /// <summary>
    /// The nearest candidate line within tolerance to any of the three lines of the moving span
    /// (start, centre, end), as the delta that aligns them. Records the guide it chose.
    /// </summary>
    private float? NearestGuideDelta(float start, float extent, bool vertical, IReadOnlyList<GraphNode> exclude)
    {
        float tolerance = GuideTolerance / Viewport.Zoom;
        float best = float.MaxValue;
        float bestDelta = 0f;
        float bestLine = 0f;
        ReadOnlySpan<float> mine = [start, start + extent / 2f, start + extent];

        foreach (var candidate in GuideCandidates(exclude))
        {
            float cStart = vertical ? candidate.X : candidate.Y;
            float cExtent = vertical ? candidate.EffectiveWidth : candidate.EffectiveHeight;
            ReadOnlySpan<float> theirs = [cStart, cStart + cExtent / 2f, cStart + cExtent];

            foreach (float line in theirs)
                foreach (float own in mine)
                {
                    float distance = MathF.Abs(line - own);
                    if (distance <= tolerance && distance < best)
                    {
                        best = distance;
                        bestDelta = line - own;
                        bestLine = line;
                    }
                }
        }

        if (best == float.MaxValue)
            return null;

        _activeGuides.Add(new AlignmentGuide(vertical, bestLine));
        return bestDelta;
    }

    /// <summary>Snap a whole rectangle (a dragged node) on both axes. Clears and re-records the guides.</summary>
    private (float Dx, float Dy) SnapRectToGuides(float left, float top, float width, float height, IReadOnlyList<GraphNode> exclude)
    {
        _activeGuides.Clear();
        if (!AlignmentGuides)
            return (0f, 0f);

        float dx = NearestGuideDelta(left, width, vertical: true, exclude) ?? 0f;
        float dy = NearestGuideDelta(top, height, vertical: false, exclude) ?? 0f;
        return (dx, dy);
    }

    /// <summary>Snap one moving edge (a resize) against candidate lines. Appends its guide; the caller clears.</summary>
    private float? SnapValueToGuides(float value, bool vertical, IReadOnlyList<GraphNode> exclude)
    {
        if (!AlignmentGuides)
            return null;

        float? delta = NearestGuideDelta(value, 0f, vertical, exclude);
        return delta is { } d ? value + d : null;
    }

    private void ClearGuides()
    {
        if (_activeGuides.Count == 0)
            return;
        _activeGuides.Clear();
        Invalidate();
    }
}
```

`NearestGuideDelta` with `extent = 0` compares one line three times; harmless and keeps one code path.

- [ ] **Step 4: Call it from `UpdateNodeDrag`**

In `NodeGraph.NodeDrag.cs`, after the grid snap block (`if (SnapToGrid && ...) { ... }`) and before `float offsetX = ...`, insert:

```csharp
        // Guides win over the grid: a node aligned with its neighbour reads as intended even when
        // that neighbour is off-grid.
        var (guideDx, guideDy) = SnapRectToGuides(targetX, targetY, _dragPrimary.EffectiveWidth, _dragPrimary.EffectiveHeight, _draggingNodes);
        targetX += guideDx;
        targetY += guideDy;
```

In `EndNodeDrag` (first line) and `CancelNodeDrag` (first line) add `ClearGuides();`.

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphGuideTests|FullyQualifiedName~NodeGraphDragTests"`
Expected: all pass. If an existing drag test asserts a position within 6 units of another node's edge and now snaps, add `graph.AlignmentGuides = false;` to that test's fixture and note it in the commit body.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Guides.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs tests/Darkraise.Tests/Win32UI/NodeGraphGuideTests.cs
git commit -m "feat(nodegraph): alignment guides snap a node drag"
```

---

### Task 4: Guides on resize, and painting the guide lines

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs` (`UpdateResize`, `EndResize`, `CancelResize`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`OnPaintForeground`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Guides.cs` (`PaintGuides`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphGuideTests.cs` (append)

**Interfaces:**
- Consumes: Task 3's `SnapValueToGuides`, `_activeGuides`, `ClearGuides`; `_resizeNode`.
- Produces: `private void PaintGuides(IDrawingContext ctx)`; foreground pass paints one `DrawLine` per active guide.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Append the failing tests**

```csharp
    private static NodeGraph ResizeFixture()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        b.Resizable = true;
        graph.SelectNode(b);
        return graph;
    }

    private static void PressGrip(NodeGraph graph, GraphNode node, GraphResizeHandle handle)
    {
        var grip = NodeGraph.ResizeHandlePosition(node, handle);
        var screen = graph.GraphToScreen(grip.X, grip.Y);
        graph.OnMouseDownForTests(MouseButton.Left, (int)MathF.Round(screen.X), (int)MathF.Round(screen.Y));
    }

    [Fact]
    public void ResizingSnapsTheMovingEdgeToACandidateEdge()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;
        graph.Nodes["a"]!.SetPosition(100f, 100f);

        // Drag b's top-left grip so its left edge lands at 104: snaps to a's left at 100.
        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(104, 300);

        Assert.Equal(100f, b.X, 3);
        Assert.Equal(280f, b.Width!.Value, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 100f);
    }

    [Fact]
    public void ResizingDoesNotSnapTheAnchoredEdge()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;
        graph.Nodes["a"]!.SetPosition(376f, 100f); // a's left 376 is within 6 of b's right 380

        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(250, 300);

        Assert.Equal(380f, b.X + b.Width!.Value, 3); // right edge untouched
    }

    [Fact]
    public void GuidesClearWhenTheResizeEnds()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;
        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(104, 300);
        Assert.NotEmpty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 104, 300);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void ActiveGuidesPaintAsFullHeightLines()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 103);
        Assert.Equal(2, graph.ActiveGuidesForTests.Count);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var lines = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Contains(lines, l => l.X == 100f && l.W == 0f && l.H == 600f);
        Assert.Contains(lines, l => l.Y == 100f && l.H == 0f && l.W == 800f);
    }

    [Fact]
    public void GuidesPaintInScreenSpaceAtAnyZoom()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(20f, 0f, 2f));
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 620, 620);
        graph.OnMouseMoveForTests(228, 620); // b left -> 104 graph -> snaps to 100 graph = 220 screen

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.X == 220f && r.H == 600f);
    }
```

`Drag` at (104, 103) produces both a vertical guide at 100 and a horizontal one at 100 (b's top 103 → 100).

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphGuideTests"`
Expected: the five new tests fail (no snap on resize, no `DrawLine`).

- [ ] **Step 3: Snap the moving edges in `UpdateResize`**

In `NodeGraph.Resize.cs`, after the grid snap block and before the min-size clamp, insert:

```csharp
        _activeGuides.Clear();
        GraphNode[] exclude = [_resizeNode];
        if (movesLeft && SnapValueToGuides(left, vertical: true, exclude) is { } snappedLeft)
            left = snappedLeft;
        if (movesRight && SnapValueToGuides(right, vertical: true, exclude) is { } snappedRight)
            right = snappedRight;
        if (movesTop && SnapValueToGuides(top, vertical: false, exclude) is { } snappedTop)
            top = snappedTop;
        if (movesBottom && SnapValueToGuides(bottom, vertical: false, exclude) is { } snappedBottom)
            bottom = snappedBottom;
```

Add `ClearGuides();` as the first line of `EndResize` and `CancelResize`.

- [ ] **Step 4: Paint the guides**

In `NodeGraph.Guides.cs` add:

```csharp
    [ThemeExempt("guide line weight in screen pixels")]
    private const float GuideLineWidth = 1f;

    /// <summary>Screen-space full-canvas lines, painted in the foreground pass after the viewport transform is restored.</summary>
    private void PaintGuides(IDrawingContext ctx)
    {
        foreach (var guide in _activeGuides)
        {
            if (guide.Vertical)
            {
                float x = GraphToScreen(guide.Position, 0f).X;
                ctx.DrawLine(x, 0f, x, Height, Tokens.Primary.Base, GuideLineWidth);
            }
            else
            {
                float y = GraphToScreen(0f, guide.Position).Y;
                ctx.DrawLine(0f, y, Width, y, Tokens.Primary.Base, GuideLineWidth);
            }
        }
    }
```

(add `using Darkraise.Win32UI.Graphics;` for `IDrawingContext`.)

In `OnPaintForeground` (`NodeGraph.EdgeRendering.cs`): extend the early-return condition with `bool hasGuides = _activeGuides.Count > 0;` → `if (!connecting && !_marqueeActive && !hasGrips && !hasGuides) return;` and, just before `if (hasGrips) PaintWaypointGrips(ctx);`, add `if (hasGuides) PaintGuides(ctx);`.

- [ ] **Step 5: Run the tests and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphGuideTests|FullyQualifiedName~NodeGraphResizeTests|FullyQualifiedName~NodeGraphEdgeRenderingTests"`
Expected: all pass.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Guides.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphGuideTests.cs
git commit -m "feat(nodegraph): guide snapping on resize and guide lines"
```

---
### Task 5: Auto-pan at the viewport edge

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`OnMouseMove`, `OnMouseUp` gesture ends), `NodeGraph.Keyboard.cs` (`CancelActiveGesture`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphAutoPanTests.cs`

**Interfaces:**
- Consumes: `IFrameTickable`, `StartFrameTicks`/`StopFrameTicks`, every gesture's screen-space anchor (`_pressX/_pressY`, `_dragStartX/Y`, `_resizeStartX/Y`, `_marqueeStartX/Y`), the per-mode update methods.
- Produces: `public bool AutoPan { get; set; } = true`; `internal const float AutoPanMargin = 24f`; `internal const float AutoPanMaxSpeed = 800f` (screen px/s); `NodeGraph : IFrameTickable` with `public void OnFrameTick(float deltaMs)`; `internal (float X, float Y) AutoPanVelocityForTests`; `private void TrackAutoPan(int x, int y)`; `private void StopAutoPan()`; `private void ShiftGestureAnchors(int dx, int dy)` — Tasks 10–12 add their own anchors to it.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAutoPanTests
{
    public NodeGraphAutoPanTests() => ThemeManager.Initialize();

    private static NodeGraph Fixture()
    {
        var graph = NodeGraphGuideTests.TwoNodes();
        graph.AlignmentGuides = false;
        return graph;
    }

    [Fact]
    public void AutoPanIsOnByDefault()
    {
        Assert.True(Fixture().AutoPan);
        Assert.Equal((0f, 0f), Fixture().AutoPanVelocityForTests);
    }

    [Fact]
    public void ANodeDragInsideTheMarginArmsAVelocityTowardThatEdge()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(790, 310); // 10 px from the right edge: overshoot 14 of 24

        var (vx, vy) = graph.AutoPanVelocityForTests;
        Assert.True(vx > 0f);
        Assert.Equal(0f, vy);
        Assert.Equal(NodeGraph.AutoPanMaxSpeed * 14f / 24f, vx, 1);
    }

    [Fact]
    public void ATickScrollsTheViewportAndKeepsTheNodeUnderThePointer()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(800, 310); // on the edge: full speed
        Assert.Equal(NodeGraph.AutoPanMaxSpeed, graph.AutoPanVelocityForTests.X, 1);

        graph.OnFrameTick(100f); // 0.1 s at 800 px/s = 80 px

        Assert.Equal(-80f, graph.Viewport.X, 1);
        // The pointer is still at screen x 800; the node's grab point must be under it: b.X + 10 == ScreenToGraph(800).X
        Assert.Equal(graph.ScreenToGraph(800f, 310f).X - 10f, b.X, 1);
    }

    [Fact]
    public void LeavingTheMarginStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseMoveForTests(400, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);

        var before = graph.Viewport;
        graph.OnFrameTick(100f);
        Assert.Equal(before, graph.Viewport);
    }

    [Fact]
    public void ReleaseStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.OnMouseUpForTests(MouseButton.Left, 795, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void EscapeStopsThePan()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 310, 310);
        graph.OnMouseMoveForTests(795, 310);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void APanGestureNeverAutoPans()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Middle, 400, 300);
        graph.OnMouseMoveForTests(798, 300);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void DisabledAutoPanNeverArms()
    {
        var graph = Fixture();
        graph.AutoPan = false;
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(798, 310);
        Assert.Equal((0f, 0f), graph.AutoPanVelocityForTests);
    }

    [Fact]
    public void AMarqueeKeepsItsGraphAnchorWhileAutoPanning()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 400, 300);
        graph.OnMouseMoveForTests(799, 300);
        var anchorBefore = graph.ScreenToGraph(graph.MarqueeRectForTests.X, graph.MarqueeRectForTests.Y);

        graph.OnFrameTick(50f);

        var anchorAfter = graph.ScreenToGraph(graph.MarqueeRectForTests.X, graph.MarqueeRectForTests.Y);
        Assert.Equal(anchorBefore.X, anchorAfter.X, 1);
        Assert.True(graph.Viewport.X < 0f);
    }

    [Fact]
    public void AResizeKeepsItsGrabbedEdgeUnderThePointer()
    {
        var graph = Fixture();
        var b = graph.Nodes["b"]!;
        b.Resizable = true;
        graph.SelectNode(b);
        var grip = graph.GraphToScreen(380f, 340f); // bottom-right
        graph.OnMouseDownForTests(MouseButton.Left, (int)grip.X, (int)grip.Y);
        graph.OnMouseMoveForTests(800, 340);

        graph.OnFrameTick(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 340f).X, b.X + b.Width!.Value, 1);
    }

    [Fact]
    public void AWaypointDragFollowsThePointerWhileAutoPanning()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(800, 60);

        graph.OnFrameTick(100f);

        Assert.Equal(graph.ScreenToGraph(800f, 60f).X, edge.Waypoints[0].X, 1);
    }

    [Fact]
    public void ACornerOvershootPansOnBothAxes()
    {
        var graph = Fixture();
        graph.BeginNodeDragForTests(graph.Nodes["b"]!, 310, 310);
        graph.OnMouseMoveForTests(2, 2);
        var (vx, vy) = graph.AutoPanVelocityForTests;
        Assert.True(vx < 0f);
        Assert.True(vy < 0f);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAutoPanTests"`
Expected: build errors on `AutoPan`, `AutoPanVelocityForTests`, `OnFrameTick`.

- [ ] **Step 3: Write `NodeGraph.AutoPan.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph : IFrameTickable
{
    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge. Default true.</summary>
    public bool AutoPan { get; set; } = true;

    [ThemeExempt("band along the canvas edge, in screen pixels, that triggers auto-pan")]
    internal const float AutoPanMargin = 24f;

    [ThemeExempt("auto-pan speed at the very edge, in screen pixels per second")]
    internal const float AutoPanMaxSpeed = 800f;

    private float _autoPanVx;

    private float _autoPanVy;

    /// <summary>Sub-pixel remainder carried between ticks so a slow pan still moves.</summary>
    private float _autoPanAccX;

    private float _autoPanAccY;

    private int _lastPointerX;

    private int _lastPointerY;

    internal (float X, float Y) AutoPanVelocityForTests => (_autoPanVx, _autoPanVy);

    /// <summary>Only gestures anchored to graph content pan; a pan gesture is already moving the viewport.</summary>
    private bool ModeAutoPans =>
        _mode
            is InteractionMode.DraggingNodes
                or InteractionMode.Marquee
                or InteractionMode.Connecting
                or InteractionMode.Reconnecting
                or InteractionMode.Resizing
                or InteractionMode.DraggingWaypoint;

    /// <summary>
    /// Speed rises linearly from zero at the inner edge of the margin to <see cref="AutoPanMaxSpeed"/>
    /// at the canvas edge, and stays at maximum beyond it (capture keeps moves flowing outside).
    /// Sign: pointer near the right edge means content must scroll left, so the viewport's X falls.
    /// </summary>
    private static float AxisVelocity(float position, float extent)
    {
        if (position < AutoPanMargin)
            return -MathF.Min(1f, (AutoPanMargin - position) / AutoPanMargin) * AutoPanMaxSpeed;
        if (position > extent - AutoPanMargin)
            return MathF.Min(1f, (position - (extent - AutoPanMargin)) / AutoPanMargin) * AutoPanMaxSpeed;
        return 0f;
    }

    private void TrackAutoPan(int x, int y)
    {
        _lastPointerX = x;
        _lastPointerY = y;

        if (!AutoPan || !ModeAutoPans || Width <= 0 || Height <= 0)
        {
            StopAutoPan();
            return;
        }

        float vx = AxisVelocity(x, Width);
        float vy = AxisVelocity(y, Height);
        bool wasMoving = _autoPanVx != 0f || _autoPanVy != 0f;
        _autoPanVx = vx;
        _autoPanVy = vy;

        if (vx == 0f && vy == 0f)
        {
            if (wasMoving)
                StopFrameTicks();
            return;
        }

        if (!wasMoving)
            StartFrameTicks();
    }

    private void StopAutoPan()
    {
        if (_autoPanVx == 0f && _autoPanVy == 0f)
            return;
        _autoPanVx = 0f;
        _autoPanVy = 0f;
        _autoPanAccX = 0f;
        _autoPanAccY = 0f;
        StopFrameTicks();
    }

    /// <summary>
    /// One scheduler tick: scroll by the velocity, then re-apply the live gesture at the pointer's
    /// last screen position. The gesture's screen-space anchors are shifted by the same amount the
    /// content moved, which is exactly the re-baselining the wheel handler does mid-gesture — the
    /// press point travels with the content, so the delta the update computes stays correct.
    /// </summary>
    public void OnFrameTick(float deltaMs)
    {
        if (!ModeAutoPans || (_autoPanVx == 0f && _autoPanVy == 0f))
        {
            StopAutoPan();
            return;
        }

        float seconds = deltaMs / 1000f;
        _autoPanAccX += _autoPanVx * seconds;
        _autoPanAccY += _autoPanVy * seconds;
        int stepX = (int)_autoPanAccX;
        int stepY = (int)_autoPanAccY;
        _autoPanAccX -= stepX;
        _autoPanAccY -= stepY;
        if (stepX == 0 && stepY == 0)
            return;

        SetViewport(Viewport with { X = Viewport.X - stepX, Y = Viewport.Y - stepY });
        ShiftGestureAnchors(-stepX, -stepY);
        ReapplyGesture(_lastPointerX, _lastPointerY);
    }

    /// <summary>Every screen-space anchor a gesture measures from. Later gestures add theirs here.</summary>
    private void ShiftGestureAnchors(int dx, int dy)
    {
        _pressX += dx;
        _pressY += dy;
        _dragStartX += dx;
        _dragStartY += dy;
        _resizeStartX += dx;
        _resizeStartY += dy;
        _marqueeStartX += dx;
        _marqueeStartY += dy;
    }

    private void ReapplyGesture(int x, int y)
    {
        switch (_mode)
        {
            case InteractionMode.DraggingNodes:
                UpdateNodeDrag(x, y);
                break;
            case InteractionMode.Resizing:
                UpdateResize(x, y);
                break;
            case InteractionMode.Marquee:
                UpdateMarquee(x, y);
                break;
            case InteractionMode.Connecting:
            case InteractionMode.Reconnecting:
                UpdateConnection(x, y);
                break;
            case InteractionMode.DraggingWaypoint:
                UpdateWaypointDrag(x, y);
                break;
        }
    }
}
```

`StartFrameTicks`/`StopFrameTicks` are `protected` on `Control`, reachable from the partial. Headless there is no window, so the registration stays pending and tests drive `OnFrameTick` directly; in a window `FrameScheduler.Tick` calls `OnFrameTick` every 8 ms and invalidates the window itself.

- [ ] **Step 4: Hook the state machine**

In `NodeGraph.Interaction.cs`:
- `OnMouseMove`: insert `TrackAutoPan(x, y);` as the first statement after the hover line (`if (_mode == InteractionMode.None) UpdateHover(x, y);`). It is a no-op for `None`, `PressPending` and `Panning`.
- `OnMouseUp`: insert `StopAutoPan();` as the very first statement of the method.
- `OnHostHovered`: moves over a host during a gesture must also feed the tracker (capture routes moves to the canvas, but a host is a hit target when capture is absent — e.g. a headless test). Change it to:

```csharp
    internal void OnHostHovered(GraphNodeHost host, int hostX, int hostY)
    {
        if (_mode == InteractionMode.None)
            UpdateHover(host.X + hostX, host.Y + hostY);
        else
            TrackAutoPan(host.X + hostX, host.Y + hostY);
    }
```

In `NodeGraph.Keyboard.cs`, `CancelActiveGesture`: add `StopAutoPan();` as its first statement. In the `Interactive` setter (`NodeGraph.Viewport.cs:86-94`) nothing changes — it calls `CancelActiveGesture`.

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass. `NodeGraphPerformanceTests` must not regress: `TrackAutoPan` is O(1).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs tests/Darkraise.Tests/Win32UI/NodeGraphAutoPanTests.cs
git commit -m "feat(nodegraph): auto-pan while a gesture sits at the edge"
```

---

### Task 6: `ContainerControl.ReorderChildren`

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs` (after `BringToFront`)
- Test: `tests/Darkraise.Tests/Win32UI/ContainerControlOrderTests.cs`

**Interfaces:**
- Consumes: `_children`.
- Produces: `internal void ReorderChildren(IReadOnlyList<Control> ordered)` — same set of children in a new order; throws `ArgumentException` on a count or membership mismatch; no layout pass, one `Invalidate()`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

public class ContainerControlOrderTests
{
    private static (Stack Parent, Label A, Label B, Label C) Three()
    {
        var parent = new Stack { IsVisualNode = true };
        var a = new Label { Text = "a" };
        var b = new Label { Text = "b" };
        var c = new Label { Text = "c" };
        parent.Add(a);
        parent.Add(b);
        parent.Add(c);
        return (parent, a, b, c);
    }

    [Fact]
    public void ReorderChildrenAppliesTheGivenOrder()
    {
        var (parent, a, b, c) = Three();
        parent.ReorderChildren(new Control[] { c, a, b });
        Assert.Equal(new Control[] { c, a, b }, parent.Children);
        Assert.All(parent.Children, child => Assert.Same(parent, child.Parent));
    }

    [Fact]
    public void ReorderChildrenRejectsAMissingChild()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b }));
    }

    [Fact]
    public void ReorderChildrenRejectsAStranger()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b, new Label() }));
    }

    [Fact]
    public void ReorderChildrenRejectsADuplicate()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b, b }));
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~ContainerControlOrderTests"`
Expected: build error on `ReorderChildren`.

- [ ] **Step 3: Implement**

After `BringToFront` in `ContainerControl.cs`:

```csharp
    /// <summary>
    /// Replace the child order wholesale with the same set of children. Paint order and hit-test
    /// order both follow the list, so a caller that keeps a sort key of its own (NodeGraph's z-order)
    /// applies it here rather than through N calls to <see cref="BringToFront"/>. No layout runs —
    /// positions are untouched — and nothing is disposed or re-parented.
    /// </summary>
    internal void ReorderChildren(IReadOnlyList<Control> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        if (ordered.Count != _children.Count)
            throw new ArgumentException("The new order must contain every child exactly once.", nameof(ordered));

        var seen = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        foreach (var child in ordered)
            if (!seen.Add(child) || !ReferenceEquals(child.Parent, this))
                throw new ArgumentException("The new order must contain every child exactly once.", nameof(ordered));

        _children.Clear();
        _children.AddRange(ordered);
        Invalidate();
    }
```

- [ ] **Step 4: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~ContainerControlOrderTests"`
Expected: 4 pass.

```bash
git add src/Darkraise.Win32UI/Controls/ContainerControl.cs tests/Darkraise.Tests/Win32UI/ContainerControlOrderTests.cs
git commit -m "feat(win32ui): ContainerControl.ReorderChildren"
```

---

### Task 7: `GraphNode.ZIndex` and host re-sorting

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs` (after `Label`)
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ZOrder.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (`OnNodeAdded`, `OnNodeReplaced`), `NodeGraph.Attachment.cs` (`OnNodeAttachmentChanged`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphZOrderTests.cs`

**Interfaces:**
- Consumes: Task 6's `ReorderChildren`; `_hosts`, `ParentOf`, `_hasAttachments`.
- Produces: `public int ZIndex { get; set; }` on `GraphNode` (notifies `Owner?.OnNodeZIndexChanged(this)`); `internal void OnNodeZIndexChanged(GraphNode node)`; `private void ResortHosts()`; `internal int ResortCountForTests`; `internal IReadOnlyList<GraphNode> PaintOrderForTests` (hosts in child order → nodes); `private int DepthOf(GraphNode node)`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphZOrderTests
{
    public NodeGraphZOrderTests() => ThemeManager.Initialize();

    /// <summary>Three overlapping nodes at the same spot, added in order a, b, c.</summary>
    internal static NodeGraph Stacked()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        foreach (string id in new[] { "a", "b", "c" })
            graph.Nodes.Add(new GraphNode { Id = id, X = 100f, Y = 100f, Width = 80f, Height = 40f });
        return graph;
    }

    private static string Order(NodeGraph graph) => string.Concat(graph.PaintOrderForTests.Select(n => n.Id));

    [Fact]
    public void DefaultZIndexIsZeroAndOrderIsListOrder()
    {
        var graph = Stacked();
        Assert.All(graph.Nodes, n => Assert.Equal(0, n.ZIndex));
        Assert.Equal("abc", Order(graph));
        Assert.Equal(0, graph.ResortCountForTests);
    }

    [Fact]
    public void RaisingAZIndexMovesTheHostToTheTop()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        Assert.Equal("bca", Order(graph));
        Assert.Equal(1, graph.ResortCountForTests);
    }

    [Fact]
    public void PaintOrderAndHitOrderAgree()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 5;

        Assert.Same(graph.Nodes["a"], graph.NodeAtForTests(120f, 120f));
        Assert.Equal("bca", Order(graph));
        Assert.Same(graph.Nodes["a"], graph.Children.OfType<GraphNodeHost>().Last().Node);
    }

    [Fact]
    public void EqualZIndexKeepsListOrder()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 2;
        graph.Nodes["b"]!.ZIndex = 2;
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void ANodeAddedLaterSlotsUnderAHigherZIndex()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        graph.Nodes.Add(new GraphNode { Id = "d", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        Assert.Equal("bcda", Order(graph));
    }

    [Fact]
    public void AParentPaintsBeforeItsChildUnderEqualZIndex()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ParentId = "c"; // a is now c's child: c must paint first
        Assert.Equal("bca", Order(graph));
    }

    [Fact]
    public void ZIndexBeatsParentage()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ParentId = "c";
        graph.Nodes["c"]!.ZIndex = 1;
        Assert.Equal("bac", Order(graph)); // c raised above its own child; a (depth 1) still after b (depth 0)
    }

    [Fact]
    public void ReplacingANodeKeepsTheOrder()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        graph.Nodes[1] = new GraphNode { Id = "b", X = 100f, Y = 100f, Width = 80f, Height = 40f, ZIndex = 2 };
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void TheOverlayStaysLast()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        Assert.IsType<GraphOverlayLayer>(graph.Children[^1]);
    }

    [Fact]
    public void AGraphWithoutZIndexOrAttachmentNeverResortsOnAdd()
    {
        var graph = Stacked();
        for (int i = 0; i < 50; i++)
            graph.Nodes.Add(new GraphNode { Id = $"n{i}", X = i * 10f, Y = 0f, Width = 10f, Height = 10f });
        Assert.Equal(0, graph.ResortCountForTests);
    }

    [Fact]
    public void ZIndexRoundTripsThroughJson()
    {
        var graph = Stacked();
        graph.Nodes["b"]!.ZIndex = -3;
        var copy = new NodeGraph();
        copy.LoadJson(graph.ToJson());
        Assert.Equal(-3, copy.Nodes["b"]!.ZIndex);
    }
}
```

`NodeAtForTests` — add `internal GraphNode? NodeAtForTests(float x, float y) => NodeAt(x, y);` to `NodeGraph.Hover.cs` if it does not exist (grep first). The JSON test is written now and passes only after Task 15; mark it `[Fact(Skip = "Task 15")]` in this task and un-skip it there.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphZOrderTests"`
Expected: build errors on `ZIndex`, `PaintOrderForTests`, `ResortCountForTests`.

- [ ] **Step 3: Add `ZIndex` to `GraphNode`**

After the `Label` property:

```csharp
    private int _zIndex;

    /// <summary>
    /// Stacking order among nodes: higher paints later and hits first. Ties resolve parent before
    /// child, then list order. The graph re-sorts its hosts on every change, so paint order and hit
    /// order agree by construction — a sort key alone would change neither.
    /// </summary>
    public int ZIndex
    {
        get => _zIndex;
        set
        {
            if (_zIndex == value)
                return;
            _zIndex = value;
            Owner?.OnNodeZIndexChanged(this);
        }
    }
```

- [ ] **Step 4: Write `NodeGraph.ZOrder.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>
    /// Set once any node has ever carried a non-zero ZIndex. Together with <see cref="_hasAttachments"/>
    /// it gates the re-sort on add: a graph that uses neither keeps today's append-order hosts and pays
    /// nothing, which matters on a 1,000-node load where a sort per add would be quadratic.
    /// </summary>
    private bool _hasZOrder;

    internal int ResortCountForTests { get; private set; }

    internal IReadOnlyList<GraphNode> PaintOrderForTests =>
        Children.OfType<GraphNodeHost>().Select(host => host.Node).ToArray();

    internal void OnNodeZIndexChanged(GraphNode node)
    {
        if (node.ZIndex != 0)
            _hasZOrder = true;
        ResortHosts();
    }

    /// <summary>Whether a newly hosted node can land out of order if simply appended.</summary>
    private bool NeedsSortOnAdd => _hasZOrder || _hasAttachments;

    /// <summary>Number of resolvable ancestors. Cycle-safe like <see cref="HasAncestorIn"/>.</summary>
    private int DepthOf(GraphNode node)
    {
        int depth = 0;
        HashSet<string> visited = [];
        for (var current = ParentOf(node); current is not null && visited.Add(current.Id); current = ParentOf(current))
            depth++;
        return depth;
    }

    /// <summary>
    /// Effective order: ZIndex, then parent before child (depth), then model list order. Hosts are
    /// physically reordered because both the renderer and the hit-test read <see cref="Children"/>;
    /// the overlay and any other non-host child keep their place after every host.
    /// </summary>
    private void ResortHosts()
    {
        if (_hosts.Count == 0)
            return;

        ResortCountForTests++;
        var ordered = new List<GraphNodeHost>(_hosts.Count);
        foreach (var node in Nodes)
            if (_hosts.TryGetValue(node.Id, out var host))
                ordered.Add(host);

        // OrderBy is stable, so model order survives as the third key for (ZIndex, depth) ties.
        var children = ordered
            .OrderBy(h => h.Node.ZIndex)
            .ThenBy(h => DepthOf(h.Node))
            .Cast<Control>()
            .ToList();
        foreach (var child in Children)
            if (child is not GraphNodeHost)
                children.Add(child);

        ReorderChildren(children);
        Invalidate();
    }
}
```

- [ ] **Step 5: Hook add, replace and attach**

`NodeGraph.cs` `OnNodeAdded`: after `host.SyncBounds(this);` add:

```csharp
        if (node.ZIndex != 0)
            _hasZOrder = true;
        if (NeedsSortOnAdd)
            ResortHosts();
```

`OnNodeReplaced`: after the new host's `host.SyncBounds(this);` add the same four lines (using `newNode`).

`NodeGraph.Attachment.cs` `OnNodeAttachmentChanged`: after `IndexAttachment(node, previousParentId);` add `ResortHosts();`.

- [ ] **Step 6: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass except the skipped JSON test. `NodeGraphAttachmentTests` and `NodeGraphHostTests` must still pass — a resort on attach changes child order only when parents were added after children.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ZOrder.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Attachment.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs tests/Darkraise.Tests/Win32UI/NodeGraphZOrderTests.cs
git commit -m "feat(nodegraph): GraphNode.ZIndex re-sorts the hosts"
```

---

### Task 8: Z-order commands, event and toolbar items

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ZOrder.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphZOrderTests.cs` (append)

**Interfaces:**
- Consumes: Task 7's `ZIndex`, `PaintOrderForTests`; `_selectedNodes`; `Darkraise.Mvvm.RelayCommand`; `MenuItem`.
- Produces: `public void BringToFront()`, `SendToBack()`, `BringForward()`, `SendBackward()` (act on the selection; no-op on an empty selection; programmatic API unaffected by `Interactive`, like `DeleteSelection`); `public event EventHandler<GraphZOrderEventArgs>? ZOrderChanged` with `GraphZOrderEventArgs(IReadOnlyList<GraphNode> nodes, IReadOnlyList<int> from, IReadOnlyList<int> to)`; `public IReadOnlyList<MenuItem> ZOrderItems { get; }` (four items, lazily built, usable as a node `Toolbar` or in a `ContextMenu`).

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Append the failing tests**

```csharp
    [Fact]
    public void BringToFrontRaisesTheSelectionAboveEverything()
    {
        var graph = Stacked();
        graph.Nodes["c"]!.ZIndex = 4;
        graph.SelectNode(graph.Nodes["a"]!);
        GraphZOrderEventArgs? raised = null;
        graph.ZOrderChanged += (_, e) => raised = e;

        graph.BringToFront();

        Assert.Equal(5, graph.Nodes["a"]!.ZIndex);
        Assert.Equal("bca", Order(graph));
        Assert.NotNull(raised);
        Assert.Equal(new[] { 0 }, raised.From);
        Assert.Equal(new[] { 5 }, raised.To);
    }

    [Fact]
    public void SendToBackLowersTheSelectionBelowEverything()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = -2;
        graph.SelectNode(graph.Nodes["c"]!);
        graph.SendToBack();
        Assert.Equal(-3, graph.Nodes["c"]!.ZIndex);
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void BringForwardAndSendBackwardStepByOne()
    {
        var graph = Stacked();
        graph.SelectNode(graph.Nodes["b"]!);
        graph.BringForward();
        Assert.Equal(1, graph.Nodes["b"]!.ZIndex);
        graph.SendBackward();
        graph.SendBackward();
        Assert.Equal(-1, graph.Nodes["b"]!.ZIndex);
    }

    [Fact]
    public void AMultiSelectionKeepsItsRelativeOrderWhenBroughtToFront()
    {
        var graph = Stacked();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        graph.BringToFront();
        Assert.Equal(1, graph.Nodes["a"]!.ZIndex);
        Assert.Equal(2, graph.Nodes["b"]!.ZIndex);
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void CommandsOnAnEmptySelectionRaiseNothing()
    {
        var graph = Stacked();
        int raised = 0;
        graph.ZOrderChanged += (_, _) => raised++;
        graph.BringToFront();
        graph.SendToBack();
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ZOrderItemsDriveTheCommands()
    {
        var graph = Stacked();
        graph.SelectNode(graph.Nodes["a"]!);
        Assert.Equal(4, graph.ZOrderItems.Count);
        graph.ZOrderItems[0].Command!.Execute(null); // Bring to front
        Assert.Equal("bca", Order(graph));
        graph.ZOrderItems[3].Command!.Execute(null); // Send to back
        Assert.Equal("abc", Order(graph));
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphZOrderTests"`
Expected: build errors on the commands, `ZOrderChanged`, `ZOrderItems`.

- [ ] **Step 3: Add the event args**

In `NodeGraphEvents.cs`:

```csharp
/// <summary>A z-order command changed the ZIndex of the selection. Both lists align with <see cref="Nodes"/>.</summary>
public sealed class GraphZOrderEventArgs(IReadOnlyList<GraphNode> nodes, IReadOnlyList<int> from, IReadOnlyList<int> to) : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<int> From { get; } = from;

    public IReadOnlyList<int> To { get; } = to;
}
```

- [ ] **Step 4: Add the commands to `NodeGraph.ZOrder.cs`**

```csharp
    /// <summary>Raised once by each z-order command that changed something. Property writes do not raise it.</summary>
    public event EventHandler<GraphZOrderEventArgs>? ZOrderChanged;

    /// <summary>Selected nodes in their current effective (paint) order.</summary>
    private GraphNode[] SelectionInPaintOrder() =>
        Children.OfType<GraphNodeHost>().Select(h => h.Node).Where(n => n.Selected).ToArray();

    private void ApplyZIndices(GraphNode[] nodes, int[] to)
    {
        var from = nodes.Select(n => n.ZIndex).ToArray();
        if (from.AsSpan().SequenceEqual(to))
            return;

        for (int i = 0; i < nodes.Length; i++)
            nodes[i].ZIndex = to[i];
        ZOrderChanged?.Invoke(this, new GraphZOrderEventArgs(nodes, from, to));
    }

    /// <summary>Move the selection above every other node, keeping its own relative order.</summary>
    public void BringToFront()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length == 0)
            return;
        int top = Nodes.Where(n => !n.Selected).Select(n => n.ZIndex).DefaultIfEmpty(0).Max();
        ApplyZIndices(nodes, nodes.Select((_, i) => top + 1 + i).ToArray());
    }

    /// <summary>Move the selection below every other node, keeping its own relative order.</summary>
    public void SendToBack()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length == 0)
            return;
        int bottom = Nodes.Where(n => !n.Selected).Select(n => n.ZIndex).DefaultIfEmpty(0).Min();
        ApplyZIndices(nodes, nodes.Select((_, i) => bottom - nodes.Length + i).ToArray());
    }

    /// <summary>Raise every selected node's ZIndex by one.</summary>
    public void BringForward()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length > 0)
            ApplyZIndices(nodes, nodes.Select(n => n.ZIndex + 1).ToArray());
    }

    /// <summary>Lower every selected node's ZIndex by one.</summary>
    public void SendBackward()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length > 0)
            ApplyZIndices(nodes, nodes.Select(n => n.ZIndex - 1).ToArray());
    }

    private IReadOnlyList<MenuItem>? _zOrderItems;

    /// <summary>
    /// Ready-made items for the four commands, in the order front, forward, backward, back. Usable as
    /// a node's <see cref="GraphNode.Toolbar"/> or inside a <see cref="ContextMenu"/>; the commands act
    /// on the selection, so the parameter the toolbar supplies is ignored.
    /// </summary>
    public IReadOnlyList<MenuItem> ZOrderItems =>
        _zOrderItems ??=
        [
            new MenuItem { Text = "Bring to front", Icon = IconKind.ChevronsUp, Command = new Darkraise.Mvvm.RelayCommand(BringToFront) },
            new MenuItem { Text = "Bring forward", Icon = IconKind.ChevronUp, Command = new Darkraise.Mvvm.RelayCommand(BringForward) },
            new MenuItem { Text = "Send backward", Icon = IconKind.ChevronDown, Command = new Darkraise.Mvvm.RelayCommand(SendBackward) },
            new MenuItem { Text = "Send to back", Icon = IconKind.ChevronsDown, Command = new Darkraise.Mvvm.RelayCommand(SendToBack) },
        ];
```

`SendToBack` with the test's expectation: other min is −2 (a), one selected node → `−2 − 1 + 0 = −3`. ✓. `BringToFront` multi: top among unselected (c) is 0 → a=1, b=2 ✓.

- [ ] **Step 5: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphZOrderTests"`
Expected: all pass (JSON test still skipped).

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ZOrder.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs tests/Darkraise.Tests/Win32UI/NodeGraphZOrderTests.cs
git commit -m "feat(nodegraph): z-order commands, event and toolbar items"
```

---
### Task 9: Annotation model flags, `GraphBounds` and the event args

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphBounds.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphAnnotation.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationModelTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `public readonly record struct GraphBounds(float X, float Y, float Width, float Height)` with `Right`, `Bottom`; `GraphAnnotation.Movable` / `.Resizable` (plain `bool`, default true, no notification — they gate gestures, paint nothing); `internal GraphBounds Bounds { get; }` and `internal void SetBounds(GraphBounds bounds)` on `GraphAnnotation`; `GraphAnnotationBoundsEventArgs(GraphAnnotation annotation, GraphBounds from, GraphBounds to)`; `GraphAnnotationDrawnEventArgs(GraphBounds bounds)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphAnnotationModelTests
{
    [Fact]
    public void AnnotationsAreMovableAndResizableByDefault()
    {
        var annotation = new GraphAnnotation();
        Assert.True(annotation.Movable);
        Assert.True(annotation.Resizable);
    }

    [Fact]
    public void BoundsReadAndWriteAllFourComponents()
    {
        var annotation = new GraphAnnotation { X = 1f, Y = 2f, Width = 30f, Height = 40f };
        Assert.Equal(new GraphBounds(1f, 2f, 30f, 40f), annotation.Bounds);
        Assert.Equal(31f, annotation.Bounds.Right);
        Assert.Equal(42f, annotation.Bounds.Bottom);

        annotation.SetBounds(new GraphBounds(5f, 6f, 70f, 80f));
        Assert.Equal(5f, annotation.X);
        Assert.Equal(80f, annotation.Height);
    }

    [Fact]
    public void BoundsEventArgsCarryBothRectangles()
    {
        var annotation = new GraphAnnotation();
        var args = new GraphAnnotationBoundsEventArgs(annotation, new GraphBounds(0f, 0f, 10f, 10f), new GraphBounds(5f, 5f, 10f, 10f));
        Assert.Same(annotation, args.Annotation);
        Assert.Equal(5f, args.To.X);
        Assert.Equal(0f, args.From.X);
        Assert.Equal(new GraphBounds(1f, 2f, 3f, 4f), new GraphAnnotationDrawnEventArgs(new GraphBounds(1f, 2f, 3f, 4f)).Bounds);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAnnotationModelTests"`
Expected: build errors on `Movable`, `GraphBounds`, the event args.

- [ ] **Step 3: Write `GraphBounds.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>A float rectangle in graph units. <see cref="Darkraise.Win32UI.Layout.Rectangle"/> is integer and screen-space.</summary>
public readonly record struct GraphBounds(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;
}
```

- [ ] **Step 4: Extend `GraphAnnotation`**

After `Deletable`:

```csharp
    /// <summary>Whether a selected annotation may be dragged by its body. Gates the gesture only; the API always writes.</summary>
    public bool Movable { get; set; } = true;

    /// <summary>Whether a selected annotation shows corner handles and may be resized by them.</summary>
    public bool Resizable { get; set; } = true;

    internal GraphBounds Bounds => new(_x, _y, _width, _height);

    /// <summary>Write all four components. Each setter notifies; the graph coalesces the repaints.</summary>
    internal void SetBounds(GraphBounds bounds)
    {
        X = bounds.X;
        Y = bounds.Y;
        Width = bounds.Width;
        Height = bounds.Height;
    }
```

- [ ] **Step 5: Add the event args to `NodeGraphEvents.cs`**

```csharp
/// <summary>An annotation was moved or resized by a gesture. Both rectangles travel so a command stack can restore the first.</summary>
public sealed class GraphAnnotationBoundsEventArgs(GraphAnnotation annotation, GraphBounds from, GraphBounds to) : EventArgs
{
    public GraphAnnotation Annotation { get; } = annotation;

    public GraphBounds From { get; } = from;

    public GraphBounds To { get; } = to;
}

/// <summary>The rectangle a draw-annotation gesture swept out. The host creates the annotation; the canvas only reports the shape.</summary>
public sealed class GraphAnnotationDrawnEventArgs(GraphBounds bounds) : EventArgs
{
    public GraphBounds Bounds { get; } = bounds;
}
```

- [ ] **Step 6: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAnnotationModelTests"`
Expected: 3 pass.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphBounds.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphAnnotation.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationModelTests.cs
git commit -m "feat(nodegraph): annotation Movable/Resizable and GraphBounds"
```

---

### Task 10: Annotation move gesture

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`InteractionMode`, `PressCanvas` annotation branch, `OnMouseMove`, `OnMouseUp`, `HandleWheel`, `PruneGesture`), `NodeGraph.Keyboard.cs` (Escape, `CancelActiveGesture`), `NodeGraph.Annotations.cs` (`OnAnnotationRemoved`), `NodeGraph.AutoPan.cs` (`ModeAutoPans`, `ShiftGestureAnchors`, `ReapplyGesture`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationGestureTests.cs`

**Interfaces:**
- Consumes: Task 9's `Movable`, `Bounds`, `SetBounds`, `GraphAnnotationBoundsEventArgs`; `AnnotationAt`, `SelectAnnotation`, `_selectedAnnotation`, `ExceedsDragThreshold`, `SnapToGrid`.
- Produces: `InteractionMode.AnnotationPressPending`, `InteractionMode.DraggingAnnotation`; `public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationMoved`; `private GraphAnnotation? SelectedAnnotationBodyAt(float screenX, float screenY)`; `BeginAnnotationDrag`/`UpdateAnnotationDrag`/`EndAnnotationDrag`/`CancelAnnotationDrag`; fields `_annotation`, `_annotationOrigin`, `_annotationBase` (both `GraphBounds`), `_annotationStartX/Y`; `private bool IsStillInGraph(GraphAnnotation)`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationGestureTests
{
    public NodeGraphAnnotationGestureTests() => ThemeManager.Initialize();

    /// <summary>One annotation at (100,100) 300x200, selected.</summary>
    internal static (NodeGraph Graph, GraphAnnotation Annotation) Selected()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        var annotation = NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);
        return (graph, annotation);
    }

    [Fact]
    public void DraggingTheBodyOfASelectedAnnotationMovesIt()
    {
        var (graph, annotation) = Selected();
        GraphAnnotationBoundsEventArgs? raised = null;
        graph.AnnotationMoved += (_, e) => raised = e;

        graph.OnMouseDownForTests(MouseButton.Left, 250, 200); // interior
        Assert.Equal(NodeGraph.InteractionMode.AnnotationPressPending, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(270, 230);
        Assert.Equal(NodeGraph.InteractionMode.DraggingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 270, 230);

        Assert.Equal(120f, annotation.X, 3);
        Assert.Equal(130f, annotation.Y, 3);
        Assert.NotNull(raised);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), raised.From);
        Assert.Equal(new GraphBounds(120f, 130f, 300f, 200f), raised.To);
    }

    [Fact]
    public void PressingTheBorderOfAnUnselectedAnnotationSelectsAndArmsADrag()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        var annotation = NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f);
        graph.Annotations.Add(annotation);

        graph.OnMouseDownForTests(MouseButton.Left, 102, 200); // left border band
        Assert.Same(annotation, graph.SelectedAnnotation);
        graph.OnMouseMoveForTests(132, 200);
        graph.OnMouseUpForTests(MouseButton.Left, 132, 200);
        Assert.Equal(130f, annotation.X, 3);
    }

    [Fact]
    public void TheInteriorOfAnUnselectedAnnotationStillMarquees()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        graph.Annotations.Add(NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f));
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
    }

    [Fact]
    public void AClickWithoutMovementRaisesNothing()
    {
        var (graph, annotation) = Selected();
        int raised = 0;
        graph.AnnotationMoved += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseUpForTests(MouseButton.Left, 251, 200);
        Assert.Equal(0, raised);
        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void EscapeRestoresThePressTimeBounds()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(150f, annotation.X, 3);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void AnImmovableAnnotationSelectsButNeverDrags()
    {
        var (graph, annotation) = Selected();
        annotation.Movable = false;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(100f, annotation.X, 3);
    }

    [Fact]
    public void ALockedGraphDoesNotDragAnnotations()
    {
        var (graph, annotation) = Selected();
        graph.Interactive = false;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 260);
        Assert.Equal(100f, annotation.X, 3);
    }

    [Fact]
    public void RemovingTheAnnotationMidDragCancelsTheGesture()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.Annotations.Remove(annotation);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 260);
    }

    [Fact]
    public void AMidDragWheelReBaselinesTheMeasurement()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(270, 200);
        graph.OnMouseWheelForTests(120, 270, 200);
        graph.OnMouseMoveForTests(270, 200);
        // No teleport: the annotation stays where the last move put it, in graph units.
        Assert.Equal(120f, annotation.X, 1);
    }

    [Fact]
    public void DraggingSnapsToTheGridWhenEnabled()
    {
        var (graph, annotation) = Selected();
        graph.SnapToGrid = true;
        graph.SnapGrid = new Size(15, 15);
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(258, 200); // 108 -> 105
        Assert.Equal(105f, annotation.X, 3);
    }

    [Fact]
    public void AutoPanCarriesTheAnnotationWithThePointer()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(800, 200);
        graph.OnFrameTick(100f);
        Assert.Equal(graph.ScreenToGraph(800f, 200f).X - 150f, annotation.X, 1);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAnnotationGestureTests"`
Expected: build errors on the new modes and `AnnotationMoved`.

- [ ] **Step 3: Write `NodeGraph.AnnotationEdit.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class NodeGraph
{
    /// <summary>Raised once an annotation drag settles somewhere other than where it started.</summary>
    public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationMoved;

    private GraphAnnotation? _annotation;

    /// <summary>Bounds at press time: Escape restores them and the events report them as From.</summary>
    private GraphBounds _annotationOrigin;

    /// <summary>Bounds the current screen delta is measured against; a mid-gesture wheel or auto-pan tick moves it.</summary>
    private GraphBounds _annotationBase;

    private int _annotationStartX;

    private int _annotationStartY;

    /// <summary>
    /// The selected annotation when the point is anywhere inside it. Only a SELECTED annotation
    /// claims its interior: unselected, the interior stays free for the marquee and pan gestures
    /// that start on what is visually blank canvas — see <see cref="AnnotationAt"/>.
    /// </summary>
    private GraphAnnotation? SelectedAnnotationBodyAt(float screenX, float screenY)
    {
        if (_selectedAnnotation is not { Visible: true } annotation)
            return null;
        var p = ScreenToGraph(screenX, screenY);
        bool inside = p.X >= annotation.X && p.X <= annotation.X + annotation.Width && p.Y >= annotation.Y && p.Y <= annotation.Y + annotation.Height;
        return inside ? annotation : null;
    }

    /// <summary>Selection is immediate, the drag is armed and waits for the click tolerance, exactly like a node press.</summary>
    private void PressAnnotation(GraphAnnotation annotation, int screenX, int screenY)
    {
        SelectAnnotation(annotation);
        if (!annotation.Movable)
        {
            _mode = InteractionMode.None;
            return;
        }

        _annotation = annotation;
        _gestureButton = MouseButton.Left;
        _pressX = screenX;
        _pressY = screenY;
        _mode = InteractionMode.AnnotationPressPending;
        CaptureMouse();
    }

    private void BeginAnnotationDrag(int screenX, int screenY)
    {
        if (_annotation is null)
            return;
        _annotationOrigin = _annotation.Bounds;
        _annotationBase = _annotationOrigin;
        _annotationStartX = _pressX;
        _annotationStartY = _pressY;
        _mode = InteractionMode.DraggingAnnotation;
    }

    private void UpdateAnnotationDrag(int screenX, int screenY)
    {
        if (_annotation is null)
            return;

        float x = _annotationBase.X + (screenX - _annotationStartX) / Viewport.Zoom;
        float y = _annotationBase.Y + (screenY - _annotationStartY) / Viewport.Zoom;
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            x = MathF.Round(x / SnapGrid.Width) * SnapGrid.Width;
            y = MathF.Round(y / SnapGrid.Height) * SnapGrid.Height;
        }

        _annotation.X = x;
        _annotation.Y = y;
    }

    private void EndAnnotationDrag()
    {
        var annotation = _annotation;
        var from = _annotationOrigin;
        ResetAnnotationGesture();
        if (annotation is not null && annotation.Bounds != from)
            AnnotationMoved?.Invoke(this, new GraphAnnotationBoundsEventArgs(annotation, from, annotation.Bounds));
    }

    private void CancelAnnotationDrag()
    {
        if (_mode == InteractionMode.DraggingAnnotation)
            _annotation?.SetBounds(_annotationOrigin);
        ResetAnnotationGesture();
    }

    private void ResetAnnotationGesture()
    {
        _annotation = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();
    }

    /// <summary>Re-baseline after a wheel zoom or an auto-pan step, mirroring the node-drag handling.</summary>
    private void RebaselineAnnotationGesture(int screenX, int screenY)
    {
        if (_annotation is null)
            return;
        _annotationStartX = screenX;
        _annotationStartY = screenY;
        _annotationBase = _annotation.Bounds;
    }

    private bool IsStillInGraph(GraphAnnotation annotation) => ReferenceEquals(Annotations[annotation.Id], annotation);
}
```

- [ ] **Step 4: Wire the state machine**

`NodeGraph.Interaction.cs`:
- `InteractionMode`: append `AnnotationPressPending, DraggingAnnotation`.
- `PressCanvas`: replace the existing annotation branch

  ```csharp
        if (Interactive && button == MouseButton.Left && AnnotationAt(x, y) is { Selectable: true } annotation)
        {
            SelectAnnotation(annotation);
            _mode = InteractionMode.None;
            return;
        }
  ```

  with

  ```csharp
        if (Interactive && button == MouseButton.Left && !shift && !control)
        {
            var annotation = AnnotationAt(x, y) is { Selectable: true } bordered ? bordered : SelectedAnnotationBodyAt(x, y);
            if (annotation is not null)
            {
                PressAnnotation(annotation, x, y);
                return;
            }
        }
        else if (Interactive && button == MouseButton.Left && AnnotationAt(x, y) is { Selectable: true } modifiedAnnotation)
        {
            SelectAnnotation(modifiedAnnotation);
            _mode = InteractionMode.None;
            return;
        }
  ```

- `OnMouseMove`: after the `PressPending` block add

  ```csharp
        if (_mode == InteractionMode.AnnotationPressPending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;
            BeginAnnotationDrag(x, y);
            UpdateAnnotationDrag(x, y);
            return;
        }

        if (_mode == InteractionMode.DraggingAnnotation)
        {
            UpdateAnnotationDrag(x, y);
            return;
        }
  ```

- `OnMouseUp`: after the `PressPending` block add

  ```csharp
        if (_mode is InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation)
        {
            if (button != _gestureButton)
                return;

            if (_mode == InteractionMode.AnnotationPressPending)
                ResetAnnotationGesture();
            else
                EndAnnotationDrag();
            return;
        }
  ```

- `HandleWheel`: after the resize re-baseline block add `if (_mode == InteractionMode.DraggingAnnotation) RebaselineAnnotationGesture(x, y);`.
- `PruneGesture`: add the arms `InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation => _annotation is { } a && !IsStillInGraph(a),`.

`NodeGraph.Keyboard.cs`: in the Escape chain add `else if (_mode is InteractionMode.AnnotationPressPending or InteractionMode.DraggingAnnotation) CancelAnnotationDrag();` before the final `else`; in `CancelActiveGesture` add the two modes as a case calling `CancelAnnotationDrag()`.

`NodeGraph.Annotations.cs` `OnAnnotationRemoved`: add `PruneGesture();` after `Invalidate();`.

`NodeGraph.AutoPan.cs`: add `InteractionMode.DraggingAnnotation` to `ModeAutoPans`; in `ShiftGestureAnchors` add `_annotationStartX += dx; _annotationStartY += dy;`; in `ReapplyGesture` add `case InteractionMode.DraggingAnnotation: UpdateAnnotationDrag(x, y); break;`.

- [ ] **Step 5: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass, including `NodeGraphAnnotationTests` (its selection-by-border tests now also arm a drag that a release without movement discards).

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Annotations.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationGestureTests.cs
git commit -m "feat(nodegraph): drag a selected annotation by its body"
```

---

### Task 11: Annotation corner handles and resize gesture

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Annotations.cs` (`PaintAnnotations`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`, `NodeGraph.Keyboard.cs`, `NodeGraph.AutoPan.cs` (dispatch for the new mode)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationGestureTests.cs` (append)

**Interfaces:**
- Consumes: Task 10's fields and `RebaselineAnnotationGesture`; `ResizeHandleHitRadius`, `ResizeHandleVisualRadius`.
- Produces: `public enum GraphAnnotationHandle { TopLeft, TopRight, BottomRight, BottomLeft }` (top-level in `NodeGraph.AnnotationEdit.cs`); `InteractionMode.ResizingAnnotation`; `public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationResized`; `internal static GraphPoint AnnotationHandlePosition(GraphAnnotation, GraphAnnotationHandle)`; `internal (GraphAnnotation Annotation, GraphAnnotationHandle Handle)? AnnotationHandleAt(float screenX, float screenY)`; `internal const float AnnotationMinSize = 40f`; `internal int AnnotationHandlePaintCountForTests`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Append the failing tests**

```csharp
    private static void PressHandle(NodeGraph graph, GraphAnnotation annotation, GraphAnnotationHandle handle)
    {
        var p = NodeGraph.AnnotationHandlePosition(annotation, handle);
        var s = graph.GraphToScreen(p.X, p.Y);
        graph.OnMouseDownForTests(MouseButton.Left, (int)MathF.Round(s.X), (int)MathF.Round(s.Y));
    }

    [Fact]
    public void ASelectedResizableAnnotationPaintsFourHandles()
    {
        var (graph, _) = Selected();
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.Equal(4, graph.AnnotationHandlePaintCountForTests);
    }

    [Fact]
    public void AnUnselectedOrUnresizableAnnotationPaintsNoHandles()
    {
        var (graph, annotation) = Selected();
        annotation.Resizable = false;
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.Equal(0, graph.AnnotationHandlePaintCountForTests);

        annotation.Resizable = true;
        graph.SelectAnnotation(null);
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.Equal(0, graph.AnnotationHandlePaintCountForTests);
    }

    [Fact]
    public void DraggingTheBottomRightHandleGrowsTheAnnotation()
    {
        var (graph, annotation) = Selected();
        GraphAnnotationBoundsEventArgs? raised = null;
        graph.AnnotationResized += (_, e) => raised = e;

        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight); // (400,300)
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(450, 340);
        graph.OnMouseUpForTests(MouseButton.Left, 450, 340);

        Assert.Equal(new GraphBounds(100f, 100f, 350f, 240f), annotation.Bounds);
        Assert.NotNull(raised);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), raised.From);
    }

    [Fact]
    public void DraggingTheTopLeftHandleMovesTheOriginAndKeepsTheFarCorner()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.TopLeft);
        graph.OnMouseMoveForTests(130, 120);
        Assert.Equal(new GraphBounds(130f, 120f, 270f, 180f), annotation.Bounds);
    }

    [Fact]
    public void AHandleCannotCrossTheOppositeEdge()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(50, 50);
        Assert.Equal(NodeGraph.AnnotationMinSize, annotation.Width);
        Assert.Equal(NodeGraph.AnnotationMinSize, annotation.Height);
        Assert.Equal(100f, annotation.X);
    }

    [Fact]
    public void EscapeRestoresTheBoundsOfAResize()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 340);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
    }

    [Fact]
    public void HandlesWinOverTheBody()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.TopLeft);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
    }

    [Fact]
    public void ResizeSnapsMovingEdgesToTheGrid()
    {
        var (graph, annotation) = Selected();
        graph.SnapToGrid = true;
        graph.SnapGrid = new Size(15, 15);
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(452, 300); // right 452 -> 450
        Assert.Equal(350f, annotation.Width, 3);
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAnnotationGestureTests"`
Expected: build errors on `GraphAnnotationHandle`, `AnnotationResized`, `AnnotationMinSize`.

- [ ] **Step 3: Add the handle geometry and resize gesture**

At the top of `NodeGraph.AnnotationEdit.cs` (before the partial class):

```csharp
/// <summary>The four corner grips of a selected, resizable annotation. No mid-edge grips: the border band already selects, and corners resize both axes.</summary>
public enum GraphAnnotationHandle
{
    TopLeft,
    TopRight,
    BottomRight,
    BottomLeft,
}
```

Inside the partial:

```csharp
    /// <summary>Raised once an annotation resize settles with different bounds.</summary>
    public event EventHandler<GraphAnnotationBoundsEventArgs>? AnnotationResized;

    [ThemeExempt("smallest annotation a resize gesture can produce, in graph units")]
    internal const float AnnotationMinSize = 40f;

    private GraphAnnotationHandle _annotationHandle;

    internal static GraphPoint AnnotationHandlePosition(GraphAnnotation annotation, GraphAnnotationHandle handle) =>
        handle switch
        {
            GraphAnnotationHandle.TopLeft => new GraphPoint(annotation.X, annotation.Y),
            GraphAnnotationHandle.TopRight => new GraphPoint(annotation.X + annotation.Width, annotation.Y),
            GraphAnnotationHandle.BottomRight => new GraphPoint(annotation.X + annotation.Width, annotation.Y + annotation.Height),
            _ => new GraphPoint(annotation.X, annotation.Y + annotation.Height),
        };

    /// <summary>A corner grip of the selected annotation under a screen point. Same pick radius as a node's resize grips.</summary>
    internal (GraphAnnotation Annotation, GraphAnnotationHandle Handle)? AnnotationHandleAt(float screenX, float screenY)
    {
        if (!Interactive || _selectedAnnotation is not { Visible: true, Resizable: true } annotation)
            return null;

        var p = ScreenToGraph(screenX, screenY);
        foreach (var handle in Enum.GetValues<GraphAnnotationHandle>())
        {
            var centre = AnnotationHandlePosition(annotation, handle);
            float dx = p.X - centre.X;
            float dy = p.Y - centre.Y;
            if (dx * dx + dy * dy <= ResizeHandleHitRadius * ResizeHandleHitRadius)
                return (annotation, handle);
        }

        return null;
    }

    private void BeginAnnotationResize(GraphAnnotation annotation, GraphAnnotationHandle handle, int screenX, int screenY)
    {
        _annotation = annotation;
        _annotationHandle = handle;
        _annotationOrigin = annotation.Bounds;
        _annotationBase = _annotationOrigin;
        _annotationStartX = screenX;
        _annotationStartY = screenY;
        _pressX = screenX;
        _pressY = screenY;
        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.ResizingAnnotation;
        CaptureMouse();
    }

    /// <summary>Same edge arithmetic as <see cref="UpdateResize"/>: move only the grabbed corner's two edges, snap them, clamp them against the anchored ones.</summary>
    private void UpdateAnnotationResize(int screenX, int screenY)
    {
        if (_annotation is null)
            return;

        float dx = (screenX - _annotationStartX) / Viewport.Zoom;
        float dy = (screenY - _annotationStartY) / Viewport.Zoom;
        float left = _annotationBase.X;
        float top = _annotationBase.Y;
        float right = _annotationBase.Right;
        float bottom = _annotationBase.Bottom;

        bool movesLeft = _annotationHandle is GraphAnnotationHandle.TopLeft or GraphAnnotationHandle.BottomLeft;
        bool movesTop = _annotationHandle is GraphAnnotationHandle.TopLeft or GraphAnnotationHandle.TopRight;

        if (movesLeft)
            left += dx;
        else
            right += dx;
        if (movesTop)
            top += dy;
        else
            bottom += dy;

        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            if (movesLeft)
                left = MathF.Round(left / SnapGrid.Width) * SnapGrid.Width;
            else
                right = MathF.Round(right / SnapGrid.Width) * SnapGrid.Width;
            if (movesTop)
                top = MathF.Round(top / SnapGrid.Height) * SnapGrid.Height;
            else
                bottom = MathF.Round(bottom / SnapGrid.Height) * SnapGrid.Height;
        }

        if (movesLeft)
            left = MathF.Min(left, right - AnnotationMinSize);
        else
            right = MathF.Max(right, left + AnnotationMinSize);
        if (movesTop)
            top = MathF.Min(top, bottom - AnnotationMinSize);
        else
            bottom = MathF.Max(bottom, top + AnnotationMinSize);

        _annotation.SetBounds(new GraphBounds(left, top, right - left, bottom - top));
    }

    private void EndAnnotationResize()
    {
        var annotation = _annotation;
        var from = _annotationOrigin;
        ResetAnnotationGesture();
        if (annotation is not null && annotation.Bounds != from)
            AnnotationResized?.Invoke(this, new GraphAnnotationBoundsEventArgs(annotation, from, annotation.Bounds));
    }

    private void CancelAnnotationResize()
    {
        _annotation?.SetBounds(_annotationOrigin);
        ResetAnnotationGesture();
    }
```

(add `using Darkraise.Win32UI.Theming;` for `ThemeExempt`.)

- [ ] **Step 4: Paint the handles**

In `PaintAnnotations` (`NodeGraph.Annotations.cs`), reset `AnnotationHandlePaintCountForTests = 0;` at the top of the method (declare `internal int AnnotationHandlePaintCountForTests { get; private set; }` beside `AnnotationPaintCountForTests`). After the text block inside the loop, add:

```csharp
            if (annotation.Selected && annotation.Resizable && Interactive)
                foreach (var handle in Enum.GetValues<GraphAnnotationHandle>())
                {
                    var centre = AnnotationHandlePosition(annotation, handle);
                    float r = ResizeHandleVisualRadius;
                    ctx.FillRectangle(centre.X - r, centre.Y - r, r * 2f, r * 2f, Tokens.Primary.Base);
                    ctx.DrawRectangle(centre.X - r, centre.Y - r, r * 2f, r * 2f, Tokens.Border, AnnotationBorderWidth);
                    AnnotationHandlePaintCountForTests++;
                }
```

These paint in graph space under the viewport transform, so they scale with zoom like a node's resize grips do.

- [ ] **Step 5: Wire the state machine**

`NodeGraph.Interaction.cs`:
- `InteractionMode`: append `ResizingAnnotation`.
- `PressCanvas`: immediately before the annotation block from Task 10, add

  ```csharp
        if (Interactive && button == MouseButton.Left && !shift && !control && AnnotationHandleAt(x, y) is { } annotationGrip)
        {
            BeginAnnotationResize(annotationGrip.Annotation, annotationGrip.Handle, x, y);
            return;
        }
  ```

  It sits AFTER the `EdgeAt` branch, like the body press: an edge drawn across a corner still wins.
- `OnMouseMove`: `if (_mode == InteractionMode.ResizingAnnotation) { UpdateAnnotationResize(x, y); return; }`.
- `OnMouseUp`: `if (_mode == InteractionMode.ResizingAnnotation) { if (button != _gestureButton) return; EndAnnotationResize(); return; }`.
- `HandleWheel`: extend the Task 10 line to `if (_mode is InteractionMode.DraggingAnnotation or InteractionMode.ResizingAnnotation) RebaselineAnnotationGesture(x, y);`.
- `PruneGesture`: add `ResizingAnnotation` to the annotation arm.

`NodeGraph.Keyboard.cs`: Escape → `CancelAnnotationResize()`; `CancelActiveGesture` → same.

`NodeGraph.AutoPan.cs`: add `ResizingAnnotation` to `ModeAutoPans` and `case InteractionMode.ResizingAnnotation: UpdateAnnotationResize(x, y); break;` to `ReapplyGesture`.

- [ ] **Step 6: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass. `NodeGraphAnnotationTests` paint-count assertions count `AnnotationPaintCountForTests`, not handle squares, so they are unaffected; if one counts `FillRectangle` ops on a selected annotation, add the four handles to its expectation and say so in the commit body.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationEdit.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Annotations.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationGestureTests.cs
git commit -m "feat(nodegraph): resize a selected annotation by its corners"
```

---

### Task 12: One-shot annotation draw mode

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationDraw.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`InteractionMode`, `PressCanvas`, `PressHost`, `OnMouseMove`, `OnMouseUp`), `NodeGraph.Keyboard.cs` (Escape, `CancelActiveGesture`), `NodeGraph.EdgeRendering.cs` (`OnPaintForeground`), `NodeGraph.AutoPan.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationDrawTests.cs`

**Interfaces:**
- Consumes: Task 9's `GraphAnnotationDrawnEventArgs`, `GraphBounds`; `ExceedsDragThreshold`; `Tokens.SelectionFill`; `DashStyle.Dash`.
- Produces: `public void BeginDrawAnnotation()`, `public void CancelDrawAnnotation()`, `public bool IsDrawAnnotationArmed { get; }`; `public event EventHandler<GraphAnnotationDrawnEventArgs>? AnnotationDrawn`; `InteractionMode.DrawingAnnotation`; `internal const float DefaultAnnotationWidth = 200f`, `DefaultAnnotationHeight = 120f`; pending rectangle painted in the foreground pass.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationDrawTests
{
    public NodeGraphAnnotationDrawTests() => ThemeManager.Initialize();

    private static NodeGraph Fixture()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.AlignmentGuides = false;
        return graph;
    }

    [Fact]
    public void ArmingThenDraggingReportsTheSweptRectangle()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;

        graph.BeginDrawAnnotation();
        Assert.True(graph.IsDrawAnnotationArmed);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.DrawingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(300, 250); // sweep up-left: normalised
        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(300f, 250f, 200f, 150f), drawn.Bounds);
        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Empty(graph.Annotations);
    }

    [Fact]
    public void AClickReportsTheDefaultSizeAtThePressPoint()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        graph.SetViewport(new GraphViewport(100f, 0f, 2f));

        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 501, 400);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(200f, 200f, NodeGraph.DefaultAnnotationWidth, NodeGraph.DefaultAnnotationHeight), drawn.Bounds);
    }

    [Fact]
    public void TheModeIsOneShot()
    {
        var graph = Fixture();
        int drawn = 0;
        graph.AnnotationDrawn += (_, _) => drawn++;
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        Assert.Equal(1, drawn);
    }

    [Fact]
    public void EscapeCancelsAnArmedModeAndAMidDraw()
    {
        var graph = Fixture();
        int drawn = 0;
        graph.AnnotationDrawn += (_, _) => drawn++;

        graph.BeginDrawAnnotation();
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.False(graph.IsDrawAnnotationArmed);

        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(300, 250);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.False(graph.IsDrawAnnotationArmed);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);
        Assert.Equal(0, drawn);
    }

    [Fact]
    public void APressOnANodeAlsoDraws()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        var host = graph.HostFor(graph.Nodes["a"]!)!;

        graph.BeginDrawAnnotation();
        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMoveForTests(300, 300);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 300);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(110f, 110f, 190f, 190f), drawn.Bounds);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void ALockedGraphDisarmsInsteadOfDrawing()
    {
        var graph = Fixture();
        graph.Interactive = false;
        graph.BeginDrawAnnotation();
        Assert.False(graph.IsDrawAnnotationArmed);
    }

    [Fact]
    public void TheRightButtonDoesNotDraw()
    {
        var graph = Fixture();
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.True(graph.IsDrawAnnotationArmed);
        graph.OnMouseUpForTests(MouseButton.Right, 520, 400);
    }

    [Fact]
    public void ThePendingRectanglePaintsWhileDrawing()
    {
        var graph = Fixture();
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(300, 250);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.X == 300f && r.Y == 250f && r.W == 200f && r.H == 150f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.X == 300f && r.W == 200f);
    }

    [Fact]
    public void AutoPanExtendsTheSweep()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(800, 400);
        graph.OnFrameTick(100f);
        graph.OnMouseUpForTests(MouseButton.Left, 800, 400);

        Assert.NotNull(drawn);
        Assert.Equal(500f, drawn.Bounds.X, 1);
        Assert.Equal(graph.ScreenToGraph(800f, 400f).X - 500f, drawn.Bounds.Width, 1);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphAnnotationDrawTests"`
Expected: build errors on `BeginDrawAnnotation`, `AnnotationDrawn`, `DefaultAnnotationWidth`.

- [ ] **Step 3: Write `NodeGraph.AnnotationDraw.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("size an annotation gets from a click without a drag, in graph units")]
    internal const float DefaultAnnotationWidth = 200f;

    [ThemeExempt("size an annotation gets from a click without a drag, in graph units")]
    internal const float DefaultAnnotationHeight = 120f;

    [ThemeExempt("dash pattern of the pending annotation outline, in screen pixels")]
    private static readonly DashStyle PendingAnnotationDash = DashStyle.Dash(4f, 4f);

    [ThemeExempt("pending annotation outline weight in screen pixels")]
    private const float PendingAnnotationBorderWidth = 1f;

    private bool _drawAnnotationArmed;

    private int _drawCurrentX;

    private int _drawCurrentY;

    /// <summary>Raised with the rectangle the user swept out (or the default size on a click). The host creates the annotation.</summary>
    public event EventHandler<GraphAnnotationDrawnEventArgs>? AnnotationDrawn;

    /// <summary>Whether the next left press will draw an annotation rather than select or pan.</summary>
    public bool IsDrawAnnotationArmed => _drawAnnotationArmed;

    /// <summary>
    /// Arm a one-shot draw: the next left press-drag-release, on blank canvas or over a node,
    /// raises <see cref="AnnotationDrawn"/> and the mode clears. A press without a drag reports a
    /// 200 x 120 rectangle at the press point. Escape or <see cref="CancelDrawAnnotation"/> disarms.
    /// A locked graph never arms: it could not create what the gesture reports.
    /// </summary>
    public void BeginDrawAnnotation()
    {
        if (!Interactive)
            return;
        CancelActiveGesture();
        _drawAnnotationArmed = true;
    }

    public void CancelDrawAnnotation()
    {
        _drawAnnotationArmed = false;
        if (_mode == InteractionMode.DrawingAnnotation)
        {
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            Invalidate();
        }
    }

    private void BeginAnnotationDraw(int screenX, int screenY)
    {
        _drawAnnotationArmed = false;
        _pressX = _drawCurrentX = screenX;
        _pressY = _drawCurrentY = screenY;
        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.DrawingAnnotation;
        CaptureMouse();
    }

    private void UpdateAnnotationDraw(int screenX, int screenY)
    {
        _drawCurrentX = screenX;
        _drawCurrentY = screenY;
        Invalidate();
    }

    private void EndAnnotationDraw(int screenX, int screenY)
    {
        bool moved = ExceedsDragThreshold(screenX, screenY);
        var a = ScreenToGraph(_pressX, _pressY);
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();

        GraphBounds bounds;
        if (moved)
        {
            var b = ScreenToGraph(screenX, screenY);
            float x = MathF.Min(a.X, b.X);
            float y = MathF.Min(a.Y, b.Y);
            bounds = new GraphBounds(x, y, MathF.Max(1f, MathF.Abs(b.X - a.X)), MathF.Max(1f, MathF.Abs(b.Y - a.Y)));
        }
        else
        {
            bounds = new GraphBounds(a.X, a.Y, DefaultAnnotationWidth, DefaultAnnotationHeight);
        }

        AnnotationDrawn?.Invoke(this, new GraphAnnotationDrawnEventArgs(bounds));
    }

    /// <summary>Screen-space, foreground pass: the rectangle the pointer is sweeping out.</summary>
    private void PaintPendingAnnotation(IDrawingContext ctx)
    {
        float x = MathF.Min(_pressX, _drawCurrentX);
        float y = MathF.Min(_pressY, _drawCurrentY);
        float w = MathF.Abs(_drawCurrentX - _pressX);
        float h = MathF.Abs(_drawCurrentY - _pressY);
        ctx.FillRectangle(x, y, w, h, Tokens.SelectionFill);
        ctx.DrawRectangle(x, y, w, h, Tokens.Primary.Base, PendingAnnotationBorderWidth, PendingAnnotationDash);
    }
}
```

If `[ThemeExempt]` is not permitted on a static readonly field, build the `DashStyle` inline inside `PaintPendingAnnotation` with the attribute on two `const float` dash/gap values instead.

- [ ] **Step 4: Wire the state machine and the paint**

`NodeGraph.Interaction.cs`:
- `InteractionMode`: append `DrawingAnnotation`.
- `PressCanvas`: right after the `_mode != None` guard, add

  ```csharp
        if (_drawAnnotationArmed && button == MouseButton.Left)
        {
            BeginAnnotationDraw(x, y);
            return;
        }
  ```

- `PressHost`: right after the `if (!Interactive) return;` line, add the same block with `screenX, screenY`.
- `OnMouseMove`: `if (_mode == InteractionMode.DrawingAnnotation) { UpdateAnnotationDraw(x, y); return; }`.
- `OnMouseUp`: `if (_mode == InteractionMode.DrawingAnnotation) { if (button != _gestureButton) return; EndAnnotationDraw(x, y); return; }`.

`NodeGraph.Keyboard.cs` Escape chain: `else if (_mode == InteractionMode.DrawingAnnotation || _drawAnnotationArmed) CancelDrawAnnotation();` placed before the final `else`; `CancelActiveGesture`: `case InteractionMode.DrawingAnnotation: CancelDrawAnnotation(); break;`. The `Interactive` setter already calls `CancelActiveGesture`; also add `_drawAnnotationArmed = false;` beside `_pressClearedSelection = false;` there (`NodeGraph.Viewport.cs:93`).

`NodeGraph.EdgeRendering.cs` `OnPaintForeground`: add `bool drawing = _mode == InteractionMode.DrawingAnnotation;` to the early-return condition and `if (drawing) PaintPendingAnnotation(ctx);` after the marquee block.

`NodeGraph.AutoPan.cs`: add `DrawingAnnotation` to `ModeAutoPans`; `ShiftGestureAnchors` already shifts `_pressX/_pressY`, which is the draw's anchor; `ReapplyGesture`: `case InteractionMode.DrawingAnnotation: UpdateAnnotationDraw(x, y); break;`.

- [ ] **Step 5: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AnnotationDraw.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.AutoPan.cs tests/Darkraise.Tests/Win32UI/NodeGraphAnnotationDrawTests.cs
git commit -m "feat(nodegraph): one-shot BeginDrawAnnotation mode"
```

---
### Task 13: `LabelEditable` flags and the `LabelEdited` event args

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`, `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs`

**Interfaces:**
- Produces: `GraphNode.LabelEditable` and `GraphEdge.LabelEditable` (plain `bool`, default false — no notification, they gate a gesture); `GraphLabelEditedEventArgs(GraphNode? node, GraphEdge? edge, string? previous, string? current)` with `Node`, `Edge`, `Previous`, `Current`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphLabelEditTests
{
    public NodeGraphLabelEditTests() => ThemeManager.Initialize();

    [Fact]
    public void LabelsAreNotEditableByDefault()
    {
        Assert.False(new GraphNode().LabelEditable);
        Assert.False(new GraphEdge().LabelEditable);
    }

    [Fact]
    public void LabelEditedArgsCarryTheTargetAndBothStrings()
    {
        var node = new GraphNode { Id = "n" };
        var args = new GraphLabelEditedEventArgs(node, null, "old", "new");
        Assert.Same(node, args.Node);
        Assert.Null(args.Edge);
        Assert.Equal("old", args.Previous);
        Assert.Equal("new", args.Current);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphLabelEditTests"`
Expected: build errors.

- [ ] **Step 3: Add the flags and args**

`GraphNode.cs`, after `ZIndex`:

```csharp
    /// <summary>Whether a double-click opens an inline editor over the label. Default false: a host that renders its own name decides.</summary>
    public bool LabelEditable { get; set; }
```

`GraphEdge.cs`, after `LabelBackground`:

```csharp
    /// <summary>Whether a double-click on the edge opens an inline editor for its label. Default false.</summary>
    public bool LabelEditable { get; set; }
```

`NodeGraphEvents.cs`:

```csharp
/// <summary>An inline label edit committed a different string. Exactly one of Node / Edge is set.</summary>
public sealed class GraphLabelEditedEventArgs(GraphNode? node, GraphEdge? edge, string? previous, string? current) : EventArgs
{
    public GraphNode? Node { get; } = node;

    public GraphEdge? Edge { get; } = edge;

    public string? Previous { get; } = previous;

    public string? Current { get; } = current;
}
```

- [ ] **Step 4: Run and commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs
git commit -m "feat(nodegraph): LabelEditable flags and LabelEdited args"
```

---

### Task 14: Inline label editor

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`OnMouseDoubleClick`, `OnHostDoubleClicked`, `PruneGesture`), `NodeGraph.Overlay.cs` (`ReanchorToolbars`), `NodeGraph.Viewport.cs` (`Interactive` setter)
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs` (`RaiseFocusLostForTest`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs` (append)

**Interfaces:**
- Consumes: Task 13's flags and args; `Overlay`, `TextBox` (`Submitted`, `Cancelled`, `FocusLost`, `Focus`, `Select`), `ShapeGeometryRegistry.For(shape).LabelRect`, `PathFor(edge).LabelAnchor`, `EdgeAt`, `CancelActiveGesture`.
- Produces: `public void BeginLabelEdit(GraphNode node)`, `public void BeginLabelEdit(GraphEdge edge)`, `public void CommitLabelEdit()`, `public void CancelLabelEdit()`, `public bool IsEditingLabel { get; }`; `public event EventHandler<GraphLabelEditedEventArgs>? LabelEdited`; `internal TextBox? LabelEditorForTests`; `internal GraphBounds LabelRectFor(GraphNode node)`; `TextBox.RaiseFocusLostForTest()`.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Append the failing tests**

```csharp
    private static (NodeGraph Graph, GraphNode Node) EditableNode()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = graph.Nodes["a"]!;
        node.Label = "Alpha";
        node.LabelEditable = true;
        return (graph, node);
    }

    [Fact]
    public void DoubleClickingAnEditableNodeOpensTheEditorOverTheNode()
    {
        var (graph, node) = EditableNode();
        var host = graph.HostFor(node)!;
        int activated = 0;
        graph.NodeActivated += (_, _) => activated++;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10); // Win32 sends the press first
        graph.OnHostDoubleClickedForTests(host, MouseButton.Left, 10, 10);

        Assert.True(graph.IsEditingLabel);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(0, activated);
        var editor = graph.LabelEditorForTests!;
        Assert.Equal("Alpha", editor.Text);
        Assert.Equal(100, editor.X);
        Assert.Equal(100, editor.Y);
        Assert.Equal(80, editor.Width);
        Assert.Equal(40, editor.Height);
        Assert.Contains(editor, graph.OverlayForTests.Children);
    }

    [Fact]
    public void EnterCommitsAndRaisesLabelEdited()
    {
        var (graph, node) = EditableNode();
        GraphLabelEditedEventArgs? raised = null;
        graph.LabelEdited += (_, e) => raised = e;
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;

        editor.Text = "Beta";
        editor.RaiseSubmittedForTest();

        Assert.Equal("Beta", node.Label);
        Assert.False(graph.IsEditingLabel);
        Assert.DoesNotContain(editor, graph.OverlayForTests.Children);
        Assert.NotNull(raised);
        Assert.Same(node, raised.Node);
        Assert.Equal("Alpha", raised.Previous);
        Assert.Equal("Beta", raised.Current);
    }

    [Fact]
    public void EscapeCancelsWithoutTouchingTheLabel()
    {
        var (graph, node) = EditableNode();
        int raised = 0;
        graph.LabelEdited += (_, _) => raised++;
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        editor.Text = "Beta";

        editor.HandleEscapeKey();

        Assert.Equal("Alpha", node.Label);
        Assert.False(graph.IsEditingLabel);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void FocusLossCommits()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        editor.Text = "Gamma";
        editor.RaiseFocusLostForTest();
        Assert.Equal("Gamma", node.Label);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void AnUnchangedCommitRaisesNothing()
    {
        var (graph, node) = EditableNode();
        int raised = 0;
        graph.LabelEdited += (_, _) => raised++;
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.RaiseSubmittedForTest();
        Assert.Equal(0, raised);
        Assert.Equal("Alpha", node.Label);
    }

    [Fact]
    public void ANonEditableNodeStillActivatesOnDoubleClick()
    {
        var (graph, node) = EditableNode();
        node.LabelEditable = false;
        int activated = 0;
        graph.NodeActivated += (_, _) => activated++;
        graph.OnHostDoubleClickedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);
        Assert.Equal(1, activated);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void ALockedGraphNeverEdits()
    {
        var (graph, node) = EditableNode();
        graph.Interactive = false;
        graph.BeginLabelEdit(node);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void LockingMidEditCancels()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.Text = "Beta";
        graph.Interactive = false;
        Assert.False(graph.IsEditingLabel);
        Assert.Equal("Alpha", node.Label);
    }

    [Fact]
    public void AShapeNodeEditsInsideItsLabelRect()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Ellipse,
            Label = "Round",
            LabelEditable = true,
            X = 300f,
            Y = 300f,
            Width = 120f,
            Height = 60f,
        };
        node.Style.LabelPlacement = LabelPlacement.Below;
        graph.Nodes.Add(node);

        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        var expected = graph.LabelRectFor(node);
        Assert.True(expected.Y >= 360f); // below the shape
        Assert.Equal((int)MathF.Round(expected.Y), editor.Y);
    }

    [Fact]
    public void TheEditorFollowsThePan()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.SetViewport(new GraphViewport(50f, 20f, 1f));
        Assert.Equal(150, graph.LabelEditorForTests!.X);
        Assert.Equal(120, graph.LabelEditorForTests!.Y);
    }

    [Fact]
    public void RemovingTheNodeMidEditCancels()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.Nodes.Remove(node);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void DoubleClickingAnEditableEdgeOpensTheEditorAtTheLabelAnchor()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        edge.Label = "flow";
        edge.LabelEditable = true;
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);

        graph.OnMouseDownForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);

        Assert.True(graph.IsEditingLabel);
        var editor = graph.LabelEditorForTests!;
        Assert.Equal("flow", editor.Text);
        Assert.Equal((int)MathF.Round(anchor.X - NodeGraph.EdgeLabelEditorWidth / 2f), editor.X);

        editor.Text = "yes";
        editor.RaiseSubmittedForTest();
        Assert.Equal("yes", edge.Label);
    }

    [Fact]
    public void StartingASecondEditCommitsTheFirst()
    {
        var (graph, node) = EditableNode();
        var other = new GraphNode { Id = "b", Label = "B", LabelEditable = true, X = 300f, Y = 300f, Width = 80f, Height = 40f };
        graph.Nodes.Add(other);
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.Text = "Changed";
        graph.BeginLabelEdit(other);
        Assert.Equal("Changed", node.Label);
        Assert.Equal("B", graph.LabelEditorForTests!.Text);
    }
```

`OnHostDoubleClickedForTests(host, button, hostX, hostY)` — add as `internal void OnHostDoubleClickedForTests(GraphNodeHost host, MouseButton button, int x, int y) => OnHostDoubleClicked(host, button, x, y);` in `NodeGraph.Interaction.cs`. `NodeGraphEdgeStyleTests.TwoNodes()` is the 3a fixture with a Straight edge `e` between `a` and `b`; the edge's straight midpoint is on the stroke, so `EdgeAt` hits it.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphLabelEditTests"`
Expected: build errors on `BeginLabelEdit`, `LabelEditorForTests`, `RaiseFocusLostForTest`, `EdgeLabelEditorWidth`.

- [ ] **Step 3: Add the `TextBox` seam**

In `TextBox.cs`, beside `RaiseSubmittedForTest`:

```csharp
    /// <summary>Test seam: invoke <see cref="FocusLost"/> without a live window, for hosts that commit on blur.</summary>
    internal void RaiseFocusLostForTest() => FocusLost?.Invoke();
```

- [ ] **Step 4: Write `NodeGraph.LabelEdit.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("width of the inline editor over an edge label, in screen pixels")]
    internal const float EdgeLabelEditorWidth = 120f;

    [ThemeExempt("smallest inline editor, in screen pixels, so a tiny node still gets a usable field")]
    private const int LabelEditorMinWidth = 60;

    [ThemeExempt("smallest inline editor height, in screen pixels")]
    private const int LabelEditorMinHeight = 24;

    private TextBox? _labelEditor;

    private GraphNode? _labelEditNode;

    private GraphEdge? _labelEditEdge;

    private string? _labelEditPrevious;

    /// <summary>Raised when an inline edit commits a string different from the one it started with.</summary>
    public event EventHandler<GraphLabelEditedEventArgs>? LabelEdited;

    public bool IsEditingLabel => _labelEditor is not null;

    internal TextBox? LabelEditorForTests => _labelEditor;

    /// <summary>
    /// Where a node's label lives, in graph units. A shape asks its geometry (so a Below/Above
    /// placement edits under or over the outline); any other template gets the whole node, which
    /// is where the built-in card draws its name and the only honest answer for custom content.
    /// </summary>
    internal GraphBounds LabelRectFor(GraphNode node)
    {
        if (node.Shape is { } shape)
        {
            var rect = ShapeGeometryRegistry.For(shape).LabelRect(node.EffectiveWidth, node.EffectiveHeight, node.Style.LabelPlacement);
            return new GraphBounds(node.X + rect.X, node.Y + rect.Y, rect.Width, rect.Height);
        }

        return new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);
    }

    public void BeginLabelEdit(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!Interactive || !node.LabelEditable || !IsStillInGraph(node))
            return;

        OpenLabelEditor(node, null, node.Label);
    }

    public void BeginLabelEdit(GraphEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!Interactive || !edge.LabelEditable || !IsStillInGraph(edge))
            return;

        OpenLabelEditor(null, edge, edge.Label);
    }

    private void OpenLabelEditor(GraphNode? node, GraphEdge? edge, string? current)
    {
        // One editor at a time: a second double-click commits whatever the first one holds, the
        // way clicking elsewhere would through focus loss.
        CommitLabelEdit();

        // Win32 delivers the press before the double-click, so a drag or marquee is already armed
        // on this very object; the editor must not open inside it.
        CancelActiveGesture();

        _labelEditNode = node;
        _labelEditEdge = edge;
        _labelEditPrevious = current;

        var editor = new TextBox { Text = current ?? "" };
        _labelEditor = editor;
        editor.Submitted += CommitLabelEdit;
        editor.Cancelled += CancelLabelEdit;
        editor.FocusLost += CommitLabelEdit;
        Overlay.Add(editor);
        PlaceLabelEditor();
        editor.Focus();
        editor.Select(0, editor.Text.Length);
        Invalidate();
    }

    /// <summary>Screen placement from the graph-space label rectangle; re-run on every viewport change and node move.</summary>
    private void PlaceLabelEditor()
    {
        if (_labelEditor is not { } editor)
            return;

        if (_labelEditNode is { } node)
        {
            var rect = LabelRectFor(node);
            var topLeft = GraphToScreen(rect.X, rect.Y);
            editor.X = (int)MathF.Round(topLeft.X);
            editor.Y = (int)MathF.Round(topLeft.Y);
            editor.Width = Math.Max(LabelEditorMinWidth, (int)MathF.Round(rect.Width * Viewport.Zoom));
            editor.Height = Math.Max(LabelEditorMinHeight, (int)MathF.Round(rect.Height * Viewport.Zoom));
            return;
        }

        if (_labelEditEdge is { } edge && PathFor(edge) is { } path)
        {
            var anchor = GraphToScreen(path.LabelAnchor.X, path.LabelAnchor.Y);
            editor.Width = (int)EdgeLabelEditorWidth;
            editor.Height = LabelEditorMinHeight;
            editor.X = (int)MathF.Round(anchor.X - EdgeLabelEditorWidth / 2f);
            editor.Y = (int)MathF.Round(anchor.Y - LabelEditorMinHeight / 2f);
        }
    }

    /// <summary>Apply the editor's text to the target and close. Safe to call with no editor open.</summary>
    public void CommitLabelEdit()
    {
        if (_labelEditor is not { } editor)
            return;

        string text = editor.Text;
        var node = _labelEditNode;
        var edge = _labelEditEdge;
        string? previous = _labelEditPrevious;
        CloseLabelEditor();

        if (text == (previous ?? ""))
            return;

        if (node is not null)
            node.Label = text;
        else if (edge is not null)
            edge.Label = text;
        LabelEdited?.Invoke(this, new GraphLabelEditedEventArgs(node, edge, previous, text));
    }

    /// <summary>Close without writing. Safe to call with no editor open.</summary>
    public void CancelLabelEdit() => CloseLabelEditor();

    private void CloseLabelEditor()
    {
        if (_labelEditor is not { } editor)
            return;

        // Null the field before removing: Remove disposes the TextBox, which can raise FocusLost,
        // which would re-enter CommitLabelEdit — and find nothing to commit.
        _labelEditor = null;
        _labelEditNode = null;
        _labelEditEdge = null;
        _labelEditPrevious = null;
        editor.Submitted -= CommitLabelEdit;
        editor.Cancelled -= CancelLabelEdit;
        editor.FocusLost -= CommitLabelEdit;
        Overlay.Remove(editor);
        Invalidate();
    }

    /// <summary>The editor's target left the graph: nothing to write to, so the edit is dropped.</summary>
    private void PruneLabelEditor()
    {
        if (_labelEditNode is { } node && !IsStillInGraph(node))
            CancelLabelEdit();
        else if (_labelEditEdge is { } edge && !IsStillInGraph(edge))
            CancelLabelEdit();
    }
}
```

- [ ] **Step 5: Wire the hooks**

`NodeGraph.Interaction.cs`:
- `OnMouseDoubleClick`: between the waypoint check and `base.OnMouseDoubleClick`, add

  ```csharp
        if (Interactive && button == MouseButton.Left && EdgeAt(x, y) is { LabelEditable: true } editableEdge)
        {
            BeginLabelEdit(editableEdge);
            return;
        }
  ```

- `OnHostDoubleClicked`: after the waypoint check and before `NodeActivated`, add

  ```csharp
        if (Interactive && host.Node.LabelEditable)
        {
            BeginLabelEdit(host.Node);
            return;
        }
  ```

- Add the `OnHostDoubleClickedForTests` seam.
- `PruneGesture`: add `PruneLabelEditor();` as its last statement.

`NodeGraph.Overlay.cs` `ReanchorToolbars`: add `PlaceLabelEditor();` as its last statement.

`NodeGraph.Viewport.cs` `Interactive` setter, inside `if (!value)`: add `CancelLabelEdit();`.

- [ ] **Step 6: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: all pass.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Tests/Win32UI/NodeGraphLabelEditTests.cs
git commit -m "feat(nodegraph): inline label editing on double-click"
```

---

### Task 15: JSON v3 keys for 3b

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs` (`WriteNode`, `ReadNodes`, `WriteEdge`, `ReadEdges`, `WriteAnnotation`, `ReadAnnotations`, helpers)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs` (append), `NodeGraphZOrderTests.cs` (un-skip)

**Interfaces:**
- Consumes: `ZIndex`, `LabelEditable` (node, edge), `Movable`, `Resizable`.
- Produces: node keys `zIndex` (written when ≠ 0), `labelEditable` (written when true); edge key `labelEditable` (written when true); annotation keys `movable`, `resizable` (always written, like `selectable`); `private static int? OptionalInt32(JsonElement, string)`. `JsonSchemaVersion` stays 3; the doc comment on it lists the new keys.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Append the failing tests**

```csharp
    [Fact]
    public void ZIndexAndLabelEditableRoundTrip()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a", ZIndex = 7, LabelEditable = true });
        graph.Nodes.Add(new GraphNode { Id = "b" });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", LabelEditable = true });

        string json = graph.ToJson();
        Assert.Contains("\"zIndex\":7", json);
        Assert.Contains("\"labelEditable\":true", json);

        var copy = new NodeGraph();
        copy.LoadJson(json);
        Assert.Equal(7, copy.Nodes["a"]!.ZIndex);
        Assert.True(copy.Nodes["a"]!.LabelEditable);
        Assert.Equal(0, copy.Nodes["b"]!.ZIndex);
        Assert.False(copy.Nodes["b"]!.LabelEditable);
        Assert.True(copy.Edges["e"]!.LabelEditable);
    }

    [Fact]
    public void DefaultZIndexAndLabelEditableAreOmitted()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        string json = graph.ToJson();
        Assert.DoesNotContain("zIndex", json);
        Assert.DoesNotContain("labelEditable", json);
    }

    [Fact]
    public void AnnotationMovableAndResizableRoundTrip()
    {
        var graph = new NodeGraph();
        graph.Annotations.Add(new GraphAnnotation { Id = "g", Movable = false, Resizable = false });
        var copy = new NodeGraph();
        copy.LoadJson(graph.ToJson());
        Assert.False(copy.Annotations["g"]!.Movable);
        Assert.False(copy.Annotations["g"]!.Resizable);
    }

    [Fact]
    public void A3aDocumentWithoutTheNewKeysLoadsWithDefaults()
    {
        const string json = """
            {"version":3,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[],
             "annotations":[{"id":"g","x":0,"y":0,"width":100,"height":50}]}
            """;
        var graph = new NodeGraph();
        graph.LoadJson(json);
        Assert.Equal(0, graph.Nodes["a"]!.ZIndex);
        Assert.False(graph.Nodes["a"]!.LabelEditable);
        Assert.True(graph.Annotations["g"]!.Movable);
        Assert.True(graph.Annotations["g"]!.Resizable);
    }

    [Fact]
    public void ANonIntegerZIndexIsRejected()
    {
        const string json = """{"version":3,"nodes":[{"id":"a","zIndex":"top"}],"edges":[]}""";
        Assert.Throws<ArgumentException>(() => new NodeGraph().LoadJson(json));
    }
```

Remove the `Skip` from `NodeGraphZOrderTests.ZIndexRoundTripsThroughJson`.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphJsonV3Tests|FullyQualifiedName~NodeGraphZOrderTests"`
Expected: the five new tests and the un-skipped one fail.

- [ ] **Step 3: Write and read the keys**

`WriteNode`, after the `edgeAttachment` line:

```csharp
        if (node.ZIndex != 0)
            writer.WriteNumber("zIndex", node.ZIndex);
        if (node.LabelEditable)
            writer.WriteBoolean("labelEditable", true);
```

`ReadNodes`, in the initializer after `MinHeight = ...`:

```csharp
                ZIndex = OptionalInt32(element, "zIndex") ?? 0,
                LabelEditable = OptionalBoolean(element, "labelEditable") ?? false,
```

`WriteEdge`, after `labelBackground`: `if (edge.LabelEditable) writer.WriteBoolean("labelEditable", true);`. `ReadEdges` initializer: `LabelEditable = OptionalBoolean(element, "labelEditable") ?? false,`.

`WriteAnnotation`, after `deletable`: `writer.WriteBoolean("movable", annotation.Movable); writer.WriteBoolean("resizable", annotation.Resizable);`. `ReadAnnotations` initializer: `Movable = OptionalBoolean(element, "movable") ?? true, Resizable = OptionalBoolean(element, "resizable") ?? true,`.

Helper, beside `OptionalSingle`:

```csharp
    private static int? OptionalInt32(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetInt32() : null;
```

A string value makes `GetInt32` throw `InvalidOperationException`, which `LoadJson` already maps to `ArgumentException`.

Extend the `JsonSchemaVersion` doc comment: "Plan 3b added node `zIndex` and `labelEditable`, edge `labelEditable`, annotation `movable` and `resizable`, all optional, without a bump."

- [ ] **Step 4: Run and commit**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphJson|FullyQualifiedName~NodeGraphZOrderTests|FullyQualifiedName~NodeGraphAnnotationJsonTests"`
Expected: all pass.

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphZOrderTests.cs
git commit -m "feat(nodegraph): zIndex, labelEditable, movable, resizable in JSON"
```

---

### Task 16: Builder helpers, demo interaction coverage and the close-out gate

**Files:**
- Modify: `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`
- Create: `src/Darkraise.Win32UI/Builder/GraphInteractionExtensions.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphEditor.cs` (`Build`, `BuildToolbar`, `AddNode`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs` (append)

**Interfaces:**
- Consumes: every public member from Tasks 1–15.
- Produces: `NodeGraphBuilder.DragMode(CanvasDragMode)`, `.Guides(bool = true)`, `.AutoPan(bool = true)`, `.OnLabelEdited(handler)`, `.OnAnnotationDrawn(handler)`, `.OnAnnotationMoved(handler)`, `.OnAnnotationResized(handler)`, `.OnZOrderChanged(handler)`; `GraphInteractionExtensions`: `node.ZIndex(int)`, `node.LabelEditable(bool = true)`, `edge.LabelEditable(bool = true)`, `annotation.Locked()` (sets `Movable = Resizable = false`); demo: drag-mode segmented control, guides checkbox, "Note" button arming draw mode, z-order buttons, editable labels.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Append the failing tests to `NodeGraphBuilderTests.cs`**

```csharp
    [Fact]
    public void InteractionHelpersConfigureTheGraph()
    {
        var graph = View.NodeGraph().DragMode(CanvasDragMode.Pan).Guides(false).AutoPan(false).Build();
        Assert.Equal(CanvasDragMode.Pan, graph.CanvasDragMode);
        Assert.False(graph.AlignmentGuides);
        Assert.False(graph.AutoPan);
    }

    [Fact]
    public void NodeAndEdgeExtensionsSetTheFlags()
    {
        var node = new GraphNode().ZIndex(3).LabelEditable();
        Assert.Equal(3, node.ZIndex);
        Assert.True(node.LabelEditable);
        Assert.True(new GraphEdge().LabelEditable().LabelEditable);
        var annotation = new GraphAnnotation().Locked();
        Assert.False(annotation.Movable);
        Assert.False(annotation.Resizable);
    }

    [Fact]
    public void EventHelpersSubscribe()
    {
        int hits = 0;
        var graph = View.NodeGraph()
            .OnLabelEdited((_, _) => hits++)
            .OnAnnotationDrawn((_, _) => hits++)
            .OnAnnotationMoved((_, _) => hits++)
            .OnAnnotationResized((_, _) => hits++)
            .OnZOrderChanged((_, _) => hits++)
            .Node(new GraphNode { Id = "a", Label = "A", LabelEditable = true, Width = 80f, Height = 40f })
            .Build();
        graph.Width = 800;
        graph.Height = 600;
        graph.IsVisualNode = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        graph.BeginLabelEdit(graph.Nodes["a"]!);
        graph.LabelEditorForTests!.Text = "B";
        graph.LabelEditorForTests!.RaiseSubmittedForTest();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BringToFront();

        Assert.Equal(2, hits);
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBuilderTests"`
Expected: build errors on the helpers.

- [ ] **Step 3: Builder helpers**

Append to `NodeGraphBuilder`:

```csharp
    /// <summary>What a plain left drag on blank canvas does. Marquee is the default.</summary>
    public NodeGraphBuilder DragMode(CanvasDragMode mode)
    {
        Control.CanvasDragMode = mode;
        return this;
    }

    /// <summary>Alignment helper lines during node drag and resize. On by default.</summary>
    public NodeGraphBuilder Guides(bool enabled = true)
    {
        Control.AlignmentGuides = enabled;
        return this;
    }

    /// <summary>Scroll while a gesture sits at the canvas edge. On by default.</summary>
    public NodeGraphBuilder AutoPan(bool enabled = true)
    {
        Control.AutoPan = enabled;
        return this;
    }

    public NodeGraphBuilder OnLabelEdited(EventHandler<GraphLabelEditedEventArgs> handler)
    {
        Control.LabelEdited += handler;
        return this;
    }

    public NodeGraphBuilder OnAnnotationDrawn(EventHandler<GraphAnnotationDrawnEventArgs> handler)
    {
        Control.AnnotationDrawn += handler;
        return this;
    }

    public NodeGraphBuilder OnAnnotationMoved(EventHandler<GraphAnnotationBoundsEventArgs> handler)
    {
        Control.AnnotationMoved += handler;
        return this;
    }

    public NodeGraphBuilder OnAnnotationResized(EventHandler<GraphAnnotationBoundsEventArgs> handler)
    {
        Control.AnnotationResized += handler;
        return this;
    }

    public NodeGraphBuilder OnZOrderChanged(EventHandler<GraphZOrderEventArgs> handler)
    {
        Control.ZOrderChanged += handler;
        return this;
    }
```

`Builder/GraphInteractionExtensions.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent setters for the Spec 3b interaction flags, beside <see cref="GraphNodeShapeExtensions"/>.</summary>
public static class GraphInteractionExtensions
{
    public static GraphNode ZIndex(this GraphNode node, int zIndex)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.ZIndex = zIndex;
        return node;
    }

    public static GraphNode LabelEditable(this GraphNode node, bool editable = true)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.LabelEditable = editable;
        return node;
    }

    public static GraphEdge LabelEditable(this GraphEdge edge, bool editable = true)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.LabelEditable = editable;
        return edge;
    }

    /// <summary>A backdrop the user may select and delete but neither move nor resize.</summary>
    public static GraphAnnotation Locked(this GraphAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        annotation.Movable = false;
        annotation.Resizable = false;
        return annotation;
    }
}
```

- [ ] **Step 4: Demo coverage in `NodeGraphEditor.cs`**

In `Build()`:
- In `AddNode`'s initializer add `LabelEditable = true,`.
- After `var graph = NodeGraphDemos.BuildGraph();` add `foreach (var node in graph.Nodes) node.LabelEditable = true;`.
- After the `graph.NodeActivated += ...` block add:

```csharp
        // Draw mode reports a rectangle; the editor turns it into a note and selects it so the
        // corner handles show straight away.
        int notes = 0;
        graph.AnnotationDrawn += (_, e) =>
        {
            var note = new GraphAnnotation
            {
                Id = $"note-{++notes}",
                Text = $"Note {notes}",
                X = e.Bounds.X,
                Y = e.Bounds.Y,
                Width = e.Bounds.Width,
                Height = e.Bounds.Height,
            };
            graph.Annotations.Add(note);
            graph.SelectAnnotation(note);
        };
```

In `BuildToolbar`, after the `snap` checkbox:

```csharp
        var guides = new CheckBox { Text = "Guides", IsChecked = true };
        guides.CheckedChanged += on => graph.AlignmentGuides = on;

        var dragMode = new SegmentedControl { SizeVariant = FontSize.Sm };
        dragMode.AddItem("Select", IconKind.BoxSelect, "Drag selects; Space, Ctrl, middle or right drag pans");
        dragMode.AddItem("Pan", IconKind.Hand, "Drag pans; Shift drag selects");
        dragMode.SelectedIndex = 0;
        dragMode.SelectionChanged += index => graph.CanvasDragMode = index == 1 ? CanvasDragMode.Pan : CanvasDragMode.Marquee;

        var note = IconButton(IconKind.StickyNote, "Draw a note (click or drag on the canvas)", graph.BeginDrawAnnotation);
        var toFront = IconButton(IconKind.ChevronsUp, "Bring to front", graph.BringToFront);
        var forward = IconButton(IconKind.ChevronUp, "Bring forward", graph.BringForward);
        var backward = IconButton(IconKind.ChevronDown, "Send backward", graph.SendBackward);
        var toBack = IconButton(IconKind.ChevronsDown, "Send to back", graph.SendToBack);
```

and in the row, after `row.Add(zoomStatus);`:

```csharp
        row.Add(new Divider { Orientation = Orientation.Vertical });
        row.Add(dragMode);
        row.Add(guides);
        row.Add(note);
        row.Add(toFront);
        row.Add(forward);
        row.Add(backward);
        row.Add(toBack);
```

If `IconKind.BoxSelect`, `IconKind.Hand` or `IconKind.StickyNote` does not exist (grep `IconKind.cs`), substitute `IconKind.MousePointer2`, `IconKind.Move` and `IconKind.NotebookPen` respectively — check each name the same way. The palette's hint label text becomes: "Right-click the canvas to add a node where you release. Double-click a node to rename it."

Also add the z-order items to the node toolbar so the hover chrome offers them: in `NodeGraphDemos.BuildNodeToolbar(graph)` (read it first) append `graph.ZOrderItems` to the returned array — `[.. existing, MenuItem.Separator(), .. graph.ZOrderItems]`.

- [ ] **Step 5: Run the builder tests, then build the demo and capture it**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphBuilderTests"`
Expected: all pass.

Build and capture the NodeGraph page: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj -c Debug`, then run the demo with `DRUI_CAPTURE_DIR=<scratchpad>/capture` and `DRUI_CAPTURE_PAGES` set to the index of "NodeGraph" in the label-sorted page list (compute it the way plan 3a's ledger did), with an explicit timeout, and open the PNG to confirm the toolbar shows the segmented control, the guides checkbox, the note button and the four z-order buttons. Kill the demo process tree when done.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs src/Darkraise.Win32UI/Builder/GraphInteractionExtensions.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphEditor.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs
git commit -m "feat(nodegraph): builder helpers and demo interaction coverage"
```

- [ ] **Step 7: Close-out gate (not a commit of its own)**

1. `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` — passed count ≥ 10,707 + every test added here, failed = 3 (the CalendarRangeFocusTests trio), skipped = 1.
2. `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug --no-incremental` — 397 warnings, 0 errors. `dotnet build-server shutdown`.
3. Modder consumer check (Spec §11 risk): in `D:/Repositories/Personal/darkraise-modder`, `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug` (0 errors), then run the three env-gated suites with a timeout each: `MODDER_SCRIPTVISUALSTEST=1`, `MODDER_SCRIPTEDITTEST=1`, `MODDER_SCRIPTVIEWTEST=1` → `dotnet run --project src/DarkraiseModder -c Debug --no-build`; every check must print PASS. The script editor sets no `CanvasDragMode`, so it inherits Marquee; its `CanvasContextMenu` now opens on right-release. Record both facts in the ledger. `dotnet build-server shutdown` afterwards.
4. Append the execution ledger to this plan (commits, review-seat findings, deviations, gate numbers) and `git add -f` it in a `docs(nodegraph): plan 3b execution ledger` commit.

---

## Plan self-review

**Spec coverage (Spec 3 §6–§7, §10 for 3b):** §6.1 drag mode, four pans, right-release menu, Shift-add / Ctrl-toggle marquee → Tasks 1–2 (Ctrl resolved as toggle in Marquee mode, pan in Pan mode; stated in Task 2). §6.2 resize snap (already present), alignment guides with 6 px tolerance, guides beat grid, O(visible) candidates, accent-coloured lines in the foreground pass → Tasks 3–4. §6.3 auto-pan for every content-anchored gesture with proportional speed on the `FrameScheduler`, anchor preserved → Task 5 (+ Tasks 10–12 register their modes). §6.4 `ZIndex`, host re-sort, parent-before-child, four commands, toolbar items, annotations and edges stay below → Tasks 6–8. §6.5 `Movable`/`Resizable`, body drag, four corner handles, `AnnotationMoved`/`AnnotationResized`, `BeginDrawAnnotation` with drag and 200×120 click default, Escape cancels → Tasks 9–12. §6.6 `LabelEditable` on node and edge, `TextBox` in the overlay, Enter commits, Escape cancels, focus loss commits, `LabelEdited(target, previous, current)`, compartments untouched → Tasks 13–14. §7 JSON keys without a bump → Task 15; builder `.ZIndex(int)` → Task 16. §10 interaction matrix → Task 2; guides, auto-pan, z-order, annotation, label-editing test lists → the matching tasks; JSON v1/v2 fixtures already covered by 3a's `NodeGraphJsonTests` and unchanged. §11 right-button timing checked against the modder → Task 16 step 7.

**Placeholder scan:** every code step carries its code; the two "grep first" instructions (icon names, `NodeAtForTests`) name the fallback to use.

**Type consistency:** `GraphBounds` (Task 9) is used by Tasks 10–12 and 14 with the same four fields; `_annotation` / `_annotationOrigin` / `_annotationBase` / `_annotationStartX/Y` / `ResetAnnotationGesture` / `RebaselineAnnotationGesture` are defined in Task 10 and reused unchanged in Task 11; `ShiftGestureAnchors` / `ReapplyGesture` / `ModeAutoPans` (Task 5) are extended, not redefined, in Tasks 10–12; `OnMouseDownForTests` takes `(button, x, y, shift, control, space)` from Task 1 onward and `OnHostPressedForTests` takes `(host, button, hostX, hostY, control, space)`; `ReorderChildren` (Task 6) is the only child-order API Task 7 uses; `GraphLabelEditedEventArgs` (Task 13) matches Task 14's invocation; `OptionalInt32` (Task 15) mirrors `OptionalSingle`'s shape.

**Rule S:** every task has `files + spec + coupling ≤ 3` and `spec ≤ 2`; totals range 2–5, none above 6.

## Execution ledger (2026-08-25)

Executed inline on `feat/nodegraph-spec3b`, 16 tasks in 24 commits (`b73b0dd9..6099c700`, plus the
plan commit `41530045`). Four independent Fable review seats (Tasks 1-2, Task 5, Tasks 10-12,
Task 14); every substantive finding was verified against the code and fixed with regression tests:

- `9a7de81d fix(nodegraph): harden drag mode after review` - a locked graph marqueed on Shift+left;
  Shift+Space marqueed; a wheel notch mid-pan re-baselined the press point, so a long right drag
  followed by a wheel and a release opened the menu (sticky `_panMoved`); Ctrl-click cleared the
  selection in Pan mode only; the interaction matrix now covers every (mode, button, modifier,
  moved) cell with a pre-selected node and asserts the resulting selection.
- Task 5 review (folded into `b166230e` and `e8c826da`) - a stray button release stalled the
  auto-pan; a pending marquee or midpoint grip auto-panned its own threshold across; the move that
  crosses the threshold now arms on that message; the sub-pixel accumulator resets; `IFrameTickable`
  is implemented explicitly with `OnFrameTickForTests`.
- `f82f26f6 fix(nodegraph): harden annotation gestures after review` - a wheel mid-draw drifted the
  press anchor; a draw press inside the click tolerance auto-panned into a sweep; annotation removal
  announced the selection before pruning the gesture; a pending annotation drag did not verify the
  instance survived `SelectionChanged`; an annotation smaller than 40 jumped to 40 on the first
  resize move. Adjacent regression from Task 1 fixed: in Pan mode a plain left press now reaches the
  edge, grip, handle and annotation checks before falling back to the pan.
- `98eb0672 fix(nodegraph): harden inline label editing after review` - the editor's native EDIT
  was never created (a TextBox creates it only from `ArrangeOverride`, which the overlay never
  runs), so nothing could be typed in a live window; keyboard focus stayed on the disposed editor
  after commit; an edge without a visible route opened an invisible editor; a double-click that
  began on a grip or handle, or with Ctrl, renamed.

Deviations from the plan text: Ctrl + left on blank canvas toggles a marquee in Marquee mode and
pans in Pan mode (Spec 3 §6.1 lists Ctrl under both, Task 2 records the resolution); Pan mode no
longer decides the pan before the hit-test branches (Task 1 as written regressed edge/annotation
presses for Pan-mode consumers); `RecordingDrawingContext` gained the dashed `DrawRectangle`
overload; `ReanchorToolbars` places the label editor before its no-toolbar early return; the demo
toolbar became two rows because one no longer fits the shell's page width; `GraphEdge` requires
`SourceId`/`TargetId`, so the default-flag test constructs one.

Gate at close: `dotnet test` **10,927 passed / 3 failed** (the pre-existing `CalendarRangeFocusTests`
trio) **/ 1 skipped**, up from 10,707 at branch time; `Darkraise.Win32UI` non-incremental build
**397 warnings**, the baseline (one unresolved cref was introduced and removed in `ffddebb9`).
Demo page "NodeGraph" (index 61 in the label-sorted page list) captured through `DRUI_CAPTURE_DIR`
and inspected: Select/Pan segmented control, Guides checkbox, note button and the four z-order
buttons visible. Modder consumer check: `DarkraiseModder` builds (0 errors); `MODDER_SCRIPTVISUALSTEST`
69 PASS / 0 FAIL, `MODDER_SCRIPTEDITTEST` 281 / 0, `MODDER_SCRIPTVIEWTEST` 107 / 0, all exit 0.
The script editor sets no `CanvasDragMode`, so it now marquees on a plain drag and pans via Space,
middle or right; its `CanvasContextMenu` opens on right-release.
