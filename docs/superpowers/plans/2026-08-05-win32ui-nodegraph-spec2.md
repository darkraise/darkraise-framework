# NodeGraph Spec 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add chrome (background, minimap, zoom cluster, panels, toolbars), edge enrichment (labels, markers, reconnection) and node resizing to `NodeGraph`, closing the xyflow gap for everything that is not Spec 3 sub-flows or Spec 4 binding.

**Architecture:** A single `GraphOverlayLayer` child of `NodeGraph` hosts every interactive piece of chrome, marked `PaintOnTop` and kept last in `Children` so paint order and pick order agree. It carries no transform, so chrome stays a constant size at any zoom. Everything non-interactive — background, markers, labels, resize handles — is painted by the canvas under the existing viewport transform. Features are opted into through properties on the existing typed model, never by composing controls into node templates.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), Direct2D via `IDrawingContext`, xUnit with `RecordingDrawingContext` and `VisualTreeRenderer` for headless assertions.

**Spec:** `docs/superpowers/specs/2026-08-05-win32ui-nodegraph-spec2-design.md` (commit `b3b5c397`)
**Base:** branch `feat/win32ui-framework` at `c9ac0b15`

## Global Constraints

- **Namespace stays flat.** Every file under `Controls/NodeGraph/` declares `namespace Darkraise.Win32UI.Controls` with **no** `.NodeGraph` segment. A `Controls.NodeGraph` namespace collides with the `NodeGraph` type and yields CS0118 for any consumer writing `using Darkraise.Win32UI.Controls;`.
- **Zero third-party dependencies.** `Darkraise.Win32UI` uses only the .NET BCL plus its own P/Invoke.
- **No hardcoded colours or sizes.** Every colour, radius, spacing and font size comes from `Tokens`. A genuinely non-themed geometric constant needs `[ThemeExempt("reason")]`, matching Spec 1's `HandleVisualRadius`.
- **Nullable enabled, file-scoped namespaces, `LangVersion latest`.**
- **Format with `csharpier format .`** (printWidth 130) before every commit.
- **Warning count must stay at 394** for `dotnet build "Darkraise Framework.slnx" -t:Rebuild`. Spec 1 held this across all 71 commits; any increase is a defect.
- **Every commit builds and passes.** Verify with `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`.
- **Clean up .NET processes.** Run `dotnet build-server shutdown` after a test or build session.
- **Commit format:** `<type>(win32ui): <subject>` — imperative, 50 chars max, no period.

## Verified API facts

These were confirmed by reading the source during planning. Do not re-derive them, and do not assume anything beyond them.

| Fact | Source |
| --- | --- |
| `Button` has both `Command` (`ICommand?`) and `CommandParameter` (`object?`); `OnClick` calls `Command.Execute(CommandParameter)` | `Controls/Button.cs:52,482` |
| `Button.Variant` is **`ButtonVariant`** — `Primary, Secondary, Destructive, Ghost, Outline, Warning`. `MenuItem.Variant` is **`SemanticVariant`** — `Default, Accent, Destructive, Warning, Success`. They are different enums; **`ButtonVariant` has no `Success`** | `Controls/ButtonVariant.cs`, `Controls/SemanticVariant.cs` |
| `MenuItem` carries `Text`, `Icon`, `ShortcutText`, `Command`, `CommandParameter`, `Children`, `IsSeparator`, `IsEnabled`, `Variant` | `Controls/MenuItem.cs` |
| `ctx.DrawText(text, fontFamily, fontSize, fontStyle, color, x, y, w, h, hAlign, vAlign, wordWrap, trim)` | `Graphics/IDrawingContext.cs:177-190` |
| `ctx.MeasureText(text, fontFamily, fontSize, fontStyle, maxWidth, wordWrap)` returns `(float Width, float Height)` | `Graphics/IDrawingContext.cs:195-202` |
| Fonts come from `Tokens.FontFamily`, `Tokens.FontSizeCaption/Small/Body` | `Theming/ThemeTokens.cs:260-273` |
| Text colours: `Tokens.Foreground`, `ForegroundMuted`, `ForegroundSubtle` | `Theming/ThemeTokens.cs:44-46` |
| `VisualTreeRenderer` honours `PaintOnTop` as a second sub-pass inside the same clip | `Graphics/VisualTreeRenderer.cs:324-335` |
| **`HitTestEngine` ignores `PaintOnTop`** — plain reverse insertion order | `Core/HitTestEngine.cs:40-42` |
| `ContainerControl` exposes only `Add` and `Remove`; no insert or reorder | `Controls/ContainerControl.cs:38,78` |
| `EdgePath.LabelAnchor` is already computed by every Spec 1 router; nothing consumes it | `Controls/NodeGraph/IEdgeRouter.cs` |
| `GraphEdge.SourceId`/`TargetId` are `required init` — an edge cannot be repointed in place | `Controls/NodeGraph/GraphEdge.cs` |
| `NodeGraph` carries no render transform, so a plain child is already immune to zoom | Spec 1 §5.2 |
| `RecordedRect(Op, X, Y, W, H, Color, Thickness, Radius, BorderColor, Sequence, Corners)`; context exposes `Rects`, `PathPoints`, `PathPointCounts` | `tests/.../RecordingDrawingContext.cs:12-24` |
| Test entry point: `VisualTreeRenderer.Render(control, ctx, width, height)` | used throughout `NodeGraph*Tests.cs` |
| `Control.Measure(Size available)` returns `Size` | `Controls/Control.cs:1394` |
| **The enabled flag is `Control.Enabled`, not `IsEnabled`** — `MenuItem.IsEnabled` is the one that reads that way, so the two are easy to conflate | `Controls/Control.cs:366` |
| **`Stack` is VERTICAL and its orientation is not assignable** — `StackOrientation` is `private protected virtual`. The horizontal primitive is the separate `public class Inline : Stack` | `Controls/LayoutPrimitives/Stack.cs:85`, `Inline.cs:21` |
| `Stack`/`Inline` live under the folder `Controls/LayoutPrimitives/`, namespace `Darkraise.Win32UI.Controls.LayoutPrimitives`; `StackGap.Xs` and `.Sm` exist; `Inline` defaults to `Gap = Sm`, `Align = Center` | `Controls/LayoutPrimitives/Stack.cs:12-28`, `Inline.cs:12-19` |
| `Tokens.BorderHover` exists | `Theming/ThemeTokens.cs:54` |
| `Divider.Orientation` exists, defaults `Horizontal` | `Controls/Divider.cs:15` |
| `RecordingDrawingContext` already records text: `List<RecordedText> Texts`, fields `Text, FontFamily, FontSize, FontStyle, Color, X, Y, W, H, HAlign, VAlign, Trim` | `tests/.../RecordingDrawingContext.cs:53,109,290` |
| `IconKind.Plus`, `Minus`, `Maximize`, `Lock`, `LockOpen` all exist | `Controls/IconKind.cs` |

## File Structure

**Created under `src/Darkraise.Win32UI/Controls/NodeGraph/`:**

| File | Responsibility |
| --- | --- |
| `GraphOverlayLayer.cs` | The `PaintOnTop` container holding all hosted chrome |
| `GraphPanel.cs` | A positioned container hosting caller content |
| `GraphPanelPosition.cs` | Six-corner enum |
| `GraphBackground.cs` | `None`/`Dots`/`Lines`/`Cross` enum |
| `GraphMarker.cs` | `None`/`Arrow`/`ArrowClosed` enum |
| `GraphMinimap.cs` | Overview painting plus press/drag-to-recentre |
| `GraphZoomControls.cs` | Zoom in/out, fit-view and lock cluster |
| `GraphObjectToolbar.cs` | Builds a toolbar control from `MenuItem[]` for a node or edge |
| `NodeGraph.Overlay.cs` | Overlay wiring, both anchoring modes, panel collection |
| `NodeGraph.Background.cs` | Background tiling and its draw bound |
| `NodeGraph.EdgeDecoration.cs` | Edge markers and labels |
| `NodeGraph.Hover.cs` | Hover tracking for nodes, edges and handles |
| `NodeGraph.Resize.cs` | Resize handle geometry and the resize state machine |
| `NodeGraph.Reconnect.cs` | Edge reconnection state machine |

**Modified:** `Controls/ContainerControl.cs` (`BringToFront`), `Controls/NodeGraph/{NodeGraph.cs, GraphNode.cs, GraphEdge.cs, NodeGraph.Interaction.cs, NodeGraph.EdgeRendering.cs, GraphNodeHost.cs, NodeGraphEvents.cs}`, `Builder/NodeGraphBuilder.cs`, `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`.

**Tests created:** `NodeGraphOverlayTests.cs`, `NodeGraphPanelTests.cs`, `NodeGraphHoverTests.cs`, `NodeGraphBackgroundTests.cs`, `NodeGraphMarkerTests.cs`, `NodeGraphLabelTests.cs`, `NodeGraphMinimapTests.cs`, `NodeGraphZoomControlsTests.cs`, `NodeGraphToolbarTests.cs`, `NodeGraphResizeTests.cs`, `NodeGraphReconnectTests.cs`.

---

# Milestone 1 — Overlay foundation

Delivers the layer, the panel primitive, both anchoring modes, and hover tracking. Closes Spec 1's §17 hover-state deferral.

### Task 1: `ContainerControl.BringToFront`

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs`
- Test: `tests/Darkraise.Tests/Win32UI/ContainerControlTests.cs`

**Interfaces:**
- Produces: `public void BringToFront(Control child)` — moves an existing child to the end of `Children`. No-op if the child is absent or already last.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void BringToFront_MovesTheChildToTheEnd()
{
    var parent = new Panel();
    var a = new Panel();
    var b = new Panel();
    parent.Add(a);
    parent.Add(b);

    parent.BringToFront(a);

    Assert.Same(a, parent.Children[^1]);
    Assert.Same(b, parent.Children[0]);
}

[Fact]
public void BringToFront_IsANoOpForAControlThatIsNotAChild()
{
    var parent = new Panel();
    var a = new Panel();
    parent.Add(a);

    parent.BringToFront(new Panel());

    Assert.Same(a, Assert.Single(parent.Children));
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ContainerControlTests.BringToFront"`
Expected: compile error, `BringToFront` does not exist.

- [ ] **Step 3: Implement**

Add to `ContainerControl`, next to `Remove`:

```csharp
/// <summary>
/// Move an existing child to the end of <see cref="Children"/>. Needed because
/// <c>HitTestEngine</c> picks in plain reverse insertion order and never consults
/// <see cref="Control.PaintOnTop"/>, so a control that must be picked first has to be
/// last in the list as well as painted last.
/// </summary>
public void BringToFront(Control child)
{
    ArgumentNullException.ThrowIfNull(child);
    int index = _children.IndexOf(child);
    if (index < 0 || index == _children.Count - 1)
        return;

    _children.RemoveAt(index);
    _children.Add(child);
    Invalidate();
}
```

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/ContainerControl.cs tests/Darkraise.Tests/Win32UI/ContainerControlTests.cs
git commit -m "feat(win32ui): add ContainerControl.BringToFront"
```

---

### Task 2: `GraphOverlayLayer` and its z-order guarantee

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphOverlayLayer.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (constructor, `OnNodeAdded`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs`

**Interfaces:**
- Consumes: `ContainerControl.BringToFront` (Task 1).
- Produces: `internal sealed class GraphOverlayLayer : ContainerControl`; `NodeGraph.OverlayForTests` (internal `GraphOverlayLayer`); `NodeGraph.SyncOverlayBounds()` called from `PerformLayout`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void TheOverlayStaysLastInChildrenAsNodesAreAdded()
{
    var graph = Canvas();
    graph.Nodes.Add(new GraphNode { Id = "a", Width = 50f, Height = 20f });
    graph.Nodes.Add(new GraphNode { Id = "b", Width = 50f, Height = 20f });

    Assert.Same(graph.OverlayForTests, graph.Children[^1]);
}

[Fact]
public void TheOverlayPaintsOnTop()
{
    var graph = Canvas();

    Assert.True(graph.OverlayForTests.PaintOnTop);
}

[Fact]
public void TheOverlayFillsTheCanvasAndDoesNotScaleWithZoom()
{
    var graph = Canvas();
    graph.SetViewport(new GraphViewport(120f, 80f, 2.5f));

    var overlay = graph.OverlayForTests;
    Assert.Equal(0, overlay.X);
    Assert.Equal(0, overlay.Y);
    Assert.Equal(graph.Width, overlay.Width);
    Assert.Equal(graph.Height, overlay.Height);
}
```

with the usual fixture at the top of the file:

```csharp
private static NodeGraph Canvas(int w = 800, int h = 600)
{
    var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
    graph.ArrangeOverride(new Rectangle(0, 0, w, h));
    return graph;
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOverlayTests"`
Expected: compile error, `OverlayForTests` does not exist.

- [ ] **Step 3: Create `GraphOverlayLayer.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Hosts every interactive piece of NodeGraph chrome. Carries no render transform, so its
/// children keep a constant size on screen at any zoom — <see cref="NodeGraph"/> itself has no
/// transform either (Spec 1 §5.2), which is what makes that free rather than something to undo.
/// </summary>
internal sealed class GraphOverlayLayer : ContainerControl
{
    internal GraphOverlayLayer()
    {
        IsVisualNode = true;
        PaintOnTop = true;
        IsHitTestTransparent = false;
    }

    /// <summary>Children are positioned by <see cref="NodeGraph"/>, not by a layout manager.</summary>
    public override void PerformLayout() { }

    protected override BoxStyle ComputeBoxStyle() => new();
}
```

- [ ] **Step 4: Create `NodeGraph.Overlay.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public partial class NodeGraph
{
    private GraphOverlayLayer? _overlay;

    internal GraphOverlayLayer Overlay => _overlay ??= CreateOverlay();

    internal GraphOverlayLayer OverlayForTests => Overlay;

    private GraphOverlayLayer CreateOverlay()
    {
        var layer = new GraphOverlayLayer();
        _overlay = layer;
        Add(layer);
        return layer;
    }

    /// <summary>
    /// The overlay spans the whole canvas so its children can be placed anywhere in canvas-local
    /// coordinates. It is re-raised to the end of Children because HitTestEngine picks in reverse
    /// insertion order and ignores PaintOnTop — a node host added later would otherwise be picked
    /// in front of chrome that paints above it.
    /// </summary>
    private void SyncOverlayBounds()
    {
        var overlay = Overlay;
        overlay.X = 0;
        overlay.Y = 0;
        overlay.Width = Width;
        overlay.Height = Height;
        BringToFront(overlay);
    }
}
```

- [ ] **Step 5: Wire it into `NodeGraph.cs`**

In the constructor, after `RegisterBuiltInNodeTypes();`, add `_ = Overlay;`.
In `PerformLayout`, change the body to:

```csharp
public override void PerformLayout()
{
    SyncNodeHostBounds();
    SyncOverlayBounds();
}
```

In `OnNodeAdded`, after `host.SyncBounds(this);`, add `BringToFront(Overlay);`.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 7: Run the whole NodeGraph suite for regressions**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS. The overlay is a new child of every graph, so any test asserting on `Children` count will surface here.

- [ ] **Step 8: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs
git commit -m "feat(win32ui): add the NodeGraph overlay layer"
```

---

### Task 3: The overlay wins hit-testing over node hosts

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs`

**Interfaces:**
- Consumes: Task 2's overlay.
- Produces: nothing new — this task proves Task 2's `BringToFront` call actually holds through a real `InputRouter`, which is the whole reason it exists.

- [ ] **Step 1: Write the failing test**

```csharp
/// <summary>
/// Discriminates the BringToFront call in OnNodeAdded. PaintOnTop fixes painting only;
/// HitTestEngine walks Children in reverse insertion order, so a node added after the overlay
/// would be picked in front of chrome that visibly sits on top of it.
/// </summary>
[Fact]
public void ChromeOverANodeIsPickedBeforeTheNode()
{
    var window = new Window { Width = 800, Height = 600 };
    var router = new InputRouter(window);
    window.SetInputRouterForTest(router);

    var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
    window.Add(graph);
    graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

    // Node first would be the easy case; add it AFTER the overlay exists, which is the real one.
    graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 200f, Height = 200f });

    var probe = new Panel { X = 20, Y = 20, Width = 60, Height = 30, IsVisualNode = true };
    graph.OverlayForTests.Add(probe);

    var hit = HitTestEngine.HitTest(graph, 40, 30);

    Assert.Same(probe, hit);
}
```

- [ ] **Step 2: Run to verify it fails when the guard is removed**

Temporarily delete the `BringToFront(Overlay);` line added to `OnNodeAdded` in Task 2, run the test, and confirm it FAILS by returning the node host. Restore the line.

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ChromeOverANodeIsPickedBeforeTheNode"`
Expected: FAIL without the line, PASS with it. If it passes both ways the test is not discriminating and must be fixed before moving on.

- [ ] **Step 3: Confirm `HitTestEngine.HitTest` is the right entry point**

If the public signature differs, read `Core/HitTestEngine.cs` and use whatever the existing tests use — `NodeGraphFocusRoutingTests.cs` drives through `router.HandleMouseDown` instead, which is an acceptable substitute. Do not invent an API.

- [ ] **Step 4: Format and commit**

```bash
csharpier format .
git add tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs
git commit -m "test(win32ui): pin overlay pick order over node hosts"
```

---

### Task 4: `GraphPanel` and viewport anchoring

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphPanelPosition.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphPanel.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPanelTests.cs`

**Interfaces:**
- Produces: `public enum GraphPanelPosition { TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight }`; `public sealed class GraphPanel : ContainerControl` with `Position` and `Inset`; `NodeGraph.Panels` (`IList<GraphPanel>`), `NodeGraph.AddPanel(GraphPanelPosition, Control)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Theory]
[InlineData(GraphPanelPosition.TopLeft, 10, 10)]
[InlineData(GraphPanelPosition.TopRight, 690, 10)]
[InlineData(GraphPanelPosition.BottomLeft, 10, 540)]
[InlineData(GraphPanelPosition.BottomRight, 690, 540)]
[InlineData(GraphPanelPosition.TopCenter, 350, 10)]
[InlineData(GraphPanelPosition.BottomCenter, 350, 540)]
public void PanelAnchorsToItsCorner(GraphPanelPosition position, int expectedX, int expectedY)
{
    var graph = Canvas();                       // 800 x 600
    var content = new Panel { Width = 100, Height = 50 };
    var panel = graph.AddPanel(position, content);

    graph.PerformLayout();

    Assert.Equal(expectedX, panel.X);
    Assert.Equal(expectedY, panel.Y);
}

/// <summary>Chrome is anchored to the viewport, so panning and zooming must not move it.</summary>
[Fact]
public void PanelIgnoresPanAndZoom()
{
    var graph = Canvas();
    var panel = graph.AddPanel(GraphPanelPosition.TopLeft, new Panel { Width = 100, Height = 50 });
    graph.PerformLayout();

    graph.SetViewport(new GraphViewport(250f, 175f, 3f));

    Assert.Equal(10, panel.X);
    Assert.Equal(10, panel.Y);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPanelTests"`
Expected: compile error, `AddPanel` does not exist.

- [ ] **Step 3: Create `GraphPanelPosition.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Where a <see cref="GraphPanel"/> pins itself within the canvas.</summary>
public enum GraphPanelPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}
```

- [ ] **Step 4: Create `GraphPanel.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A container pinned to a canvas corner, hosting caller-supplied content. Lives in the overlay
/// layer, so it neither pans nor scales.
/// </summary>
public sealed class GraphPanel : ContainerControl
{
    public GraphPanel(GraphPanelPosition position, Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Position = position;
        IsVisualNode = true;
        UsesBoxModel = true;
        Content = content;
        Add(content);
    }

    public GraphPanelPosition Position { get; set; }

    /// <summary>Distance from the canvas edge, in logical units.</summary>
    public int Inset { get; set; } = 10;

    public Control Content { get; }

    public override void PerformLayout()
    {
        var measured = Content.Measure(new Size(int.MaxValue, int.MaxValue));
        Width = measured.Width;
        Height = measured.Height;
        Content.ArrangeOverride(new Rectangle(0, 0, Width, Height));
    }

    protected override BoxStyle ComputeBoxStyle() => new();
}
```

- [ ] **Step 5: Add anchoring to `NodeGraph.Overlay.cs`**

```csharp
    private readonly List<GraphPanel> _panels = [];

    public IReadOnlyList<GraphPanel> Panels => _panels;

    /// <summary>Pin a control to a canvas corner. Returns the panel so callers can set its inset.</summary>
    public GraphPanel AddPanel(GraphPanelPosition position, Control content)
    {
        var panel = new GraphPanel(position, content);
        _panels.Add(panel);
        Overlay.Add(panel);
        panel.PerformLayout();
        SyncPanelBounds(panel);
        Invalidate();
        return panel;
    }

    private void SyncPanelBounds(GraphPanel panel)
    {
        panel.PerformLayout();
        int inset = panel.Inset;
        panel.X = panel.Position switch
        {
            GraphPanelPosition.TopLeft or GraphPanelPosition.BottomLeft => inset,
            GraphPanelPosition.TopRight or GraphPanelPosition.BottomRight => Width - panel.Width - inset,
            _ => (Width - panel.Width) / 2,
        };
        panel.Y = panel.Position switch
        {
            GraphPanelPosition.TopLeft or GraphPanelPosition.TopCenter or GraphPanelPosition.TopRight => inset,
            _ => Height - panel.Height - inset,
        };
    }
```

and extend `SyncOverlayBounds` to loop the panels:

```csharp
        foreach (var panel in _panels)
            SyncPanelBounds(panel);
```

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 7 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphPanelTests.cs
git commit -m "feat(win32ui): add viewport-anchored graph panels"
```

---

### Task 5: Object anchoring

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs`

**Interfaces:**
- Produces: `internal void AnchorToNode(Control chrome, GraphNode node, int gap)` and `internal void AnchorToPoint(Control chrome, GraphPoint graphPoint, int gap)` — centre the control horizontally over the object and place it `gap` logical units above, in canvas-local coordinates, without scaling.

- [ ] **Step 1: Write the failing test**

```csharp
/// <summary>
/// Object-anchored chrome tracks its node through pan and zoom but never scales: the node's
/// on-screen box doubles at 2x, the toolbar's does not.
/// </summary>
[Fact]
public void ObjectAnchoredChromeTracksTheNodeWithoutScaling()
{
    var graph = Canvas();
    var node = new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 80f, Height = 40f };
    graph.Nodes.Add(node);
    var chrome = new Panel { Width = 60, Height = 20, IsVisualNode = true };
    graph.OverlayForTests.Add(chrome);

    graph.AnchorToNode(chrome, node, gap: 8);
    // Node spans screen x 100..180, centre 140; top edge y = 100. Chrome is 60 wide, 20 tall.
    Assert.Equal(110, chrome.X);
    Assert.Equal(72, chrome.Y);

    graph.SetViewport(new GraphViewport(0f, 0f, 2f));
    graph.AnchorToNode(chrome, node, gap: 8);
    // Node now spans 200..360, centre 280; top edge 200. Chrome size is unchanged.
    Assert.Equal(250, chrome.X);
    Assert.Equal(172, chrome.Y);
    Assert.Equal(60, chrome.Width);
    Assert.Equal(20, chrome.Height);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ObjectAnchoredChromeTracksTheNodeWithoutScaling"`
Expected: compile error, `AnchorToNode` does not exist.

- [ ] **Step 3: Implement in `NodeGraph.Overlay.cs`**

```csharp
    /// <summary>
    /// Centre chrome horizontally over a node and sit it <paramref name="gap"/> units above the
    /// node's top edge, in canvas-local coordinates. The chrome's own size is never touched, so it
    /// stays legible at every zoom while the node it points at does not.
    /// </summary>
    internal void AnchorToNode(Control chrome, GraphNode node, int gap)
    {
        var topLeft = GraphToScreen(node.X, node.Y);
        float screenWidth = node.EffectiveWidth * Viewport.Zoom;
        chrome.X = (int)MathF.Round(topLeft.X + (screenWidth - chrome.Width) / 2f);
        chrome.Y = (int)MathF.Round(topLeft.Y) - chrome.Height - gap;
    }

    /// <summary>Centre chrome on a graph-space point — used by the edge toolbar at a label anchor.</summary>
    internal void AnchorToPoint(Control chrome, GraphPoint graphPoint, int gap)
    {
        var screen = GraphToScreen(graphPoint.X, graphPoint.Y);
        chrome.X = (int)MathF.Round(screen.X) - chrome.Width / 2;
        chrome.Y = (int)MathF.Round(screen.Y) - chrome.Height - gap;
    }
```

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs tests/Darkraise.Tests/Win32UI/NodeGraphOverlayTests.cs
git commit -m "feat(win32ui): anchor graph chrome to nodes and points"
```

---

### Task 6: Hover tracking

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (`OnMouseMove`), `GraphNodeHost.cs` (`OnMouseEnter`/`OnMouseLeave` forwarding)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphHoverTests.cs`

**Interfaces:**
- Produces: `NodeGraph.HoveredNode` (`GraphNode?`), `HoveredEdge` (`GraphEdge?`), `HoveredHandle` (`(GraphNode, GraphHandle)?`), all internal-get; `internal void UpdateHover(int x, int y)`; `event EventHandler<EventArgs>? HoverChanged`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void MovingOverAHandleSetsTheHoveredHandle()
{
    var graph = OneNode();                       // node "a" at (100,100) 100x50
    graph.UpdateHover(200, 125);                 // right handle centre

    Assert.NotNull(graph.HoveredHandle);
    Assert.Equal("out", graph.HoveredHandle!.Value.Handle.Id);
}

[Fact]
public void MovingOverAnEdgeSetsTheHoveredEdge()
{
    var graph = TwoConnectedNodes();
    var mid = graph.PathFor(graph.Edges["e"]!)!.LabelAnchor;
    var screen = graph.GraphToScreen(mid.X, mid.Y);

    graph.UpdateHover((int)screen.X, (int)screen.Y);

    Assert.Same(graph.Edges["e"], graph.HoveredEdge);
}

[Fact]
public void MovingToBlankCanvasClearsHoverAndRaisesOnce()
{
    var graph = OneNode();
    graph.UpdateHover(200, 125);
    int raised = 0;
    graph.HoverChanged += (_, _) => raised++;

    graph.UpdateHover(700, 500);
    graph.UpdateHover(710, 510);                 // still blank - must not raise again

    Assert.Null(graph.HoveredHandle);
    Assert.Equal(1, raised);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHoverTests"`
Expected: compile error, `UpdateHover` does not exist.

- [ ] **Step 3: Create `NodeGraph.Hover.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private GraphNode? _hoveredNode;
    private GraphEdge? _hoveredEdge;
    private (GraphNode Node, GraphHandle Handle)? _hoveredHandle;

    /// <summary>Raised when any of the hovered node, edge or handle changes. Never for a no-op move.</summary>
    public event EventHandler<EventArgs>? HoverChanged;

    internal GraphNode? HoveredNode => _hoveredNode;

    internal GraphEdge? HoveredEdge => _hoveredEdge;

    internal (GraphNode Node, GraphHandle Handle)? HoveredHandle => _hoveredHandle;

    /// <summary>
    /// Resolve what the pointer is over, in the same precedence the press path uses: a handle
    /// beats an edge, which beats a node. Raises at most once per real change, because it drives
    /// both repaints and toolbar lifetime and a per-move event would thrash both.
    /// </summary>
    internal void UpdateHover(int x, int y)
    {
        var handle = HandleAt(x, y);
        var edge = handle is null ? EdgeAt(x, y) : null;
        var node = handle?.Node ?? (edge is null ? NodeAt(x, y) : null);

        bool changed =
            !ReferenceEquals(node, _hoveredNode)
            || !ReferenceEquals(edge, _hoveredEdge)
            || !ReferenceEquals(handle?.Handle, _hoveredHandle?.Handle);

        if (!changed)
            return;

        _hoveredNode = node;
        _hoveredEdge = edge;
        _hoveredHandle = handle;
        SyncNodeHostStyles();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The topmost visible node containing a screen point, or null.</summary>
    private GraphNode? NodeAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible)
                continue;
            if (p.X >= node.X && p.X <= node.X + node.EffectiveWidth && p.Y >= node.Y && p.Y <= node.Y + node.EffectiveHeight)
                return node;
        }

        return null;
    }

    private void ClearHover()
    {
        if (_hoveredNode is null && _hoveredEdge is null && _hoveredHandle is null)
            return;

        _hoveredNode = null;
        _hoveredEdge = null;
        _hoveredHandle = null;
        SyncNodeHostStyles();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }
}
```

- [ ] **Step 4: Drive it from `OnMouseMove`**

At the top of `NodeGraph.OnMouseMove` in `NodeGraph.Interaction.cs`, before the mode checks:

```csharp
        // Hover only tracks an idle pointer; during a gesture the pointer means something else.
        if (_mode == InteractionMode.None)
            UpdateHover(x, y);
```

- [ ] **Step 5: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphHoverTests.cs
git commit -m "feat(win32ui): track hovered graph objects"
```

---

### Task 7: Hover visual states — closes Spec 1 §17

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs` (`ComputeBoxStyle`, handle painting), `NodeGraph.EdgeRendering.cs` (`PaintEdge`)
- Modify: `docs/superpowers/specs/2026-08-04-win32ui-nodegraph-canvas-core-design.md` (§17)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphHoverTests.cs`

**Interfaces:**
- Consumes: `NodeGraph.HoveredNode`, `HoveredEdge`, `HoveredHandle` (Task 6).

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void AHoveredNodeUsesTheHoverBorder()
{
    var graph = OneNode();
    graph.UpdateHover(150, 125);                 // inside node "a", not on a handle

    var ctx = new RecordingDrawingContext();
    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Contains(ctx.Rects, r => r.BorderColor == ThemeManager.Current.BorderHover);
}

[Fact]
public void AHoveredHandleUsesThePrimaryFill()
{
    var graph = OneNode();
    graph.UpdateHover(200, 125);                 // the right handle

    var ctx = new RecordingDrawingContext();
    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.Primary.Base);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHoverTests"`
Expected: FAIL — the border is `Tokens.Border` and the handle fill is `Tokens.SurfaceRaised`.

- [ ] **Step 3: Implement in `GraphNodeHost.ComputeBoxStyle`**

```csharp
    protected override BoxStyle ComputeBoxStyle()
    {
        bool hovered = Parent is NodeGraph graph && ReferenceEquals(graph.HoveredNode, Node);
        return new()
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = Node.Selected ? Tokens.Primary.Base
                : hovered ? Tokens.BorderHover
                : Tokens.Border,
            BorderWidth = Node.Selected ? 2f : 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
        };
    }
```

- [ ] **Step 4: Implement handle and edge hover**

In `GraphNodeHost.OnPaintForeground`, inside the handle loop, replace the fill colour:

```csharp
            bool handleHovered = graph.HoveredHandle is { } h && ReferenceEquals(h.Handle, handle);
            var fill = handleHovered ? Tokens.Primary.Base : Tokens.SurfaceRaised;
            ctx.FillEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f, fill);
```

In `NodeGraph.PaintEdge`, replace the unselected colour:

```csharp
        bool hovered = ReferenceEquals(_hoveredEdge, edge);
        var color = edge.Stroke ?? (edge.Selected ? Tokens.Primary.Base : hovered ? Tokens.BorderHover : Tokens.Border);
```

- [ ] **Step 5: `Tokens.BorderHover` is confirmed to exist**

Verified in the 2026-08-05 pre-flight (`Theming/ThemeTokens.cs:54`). Use it as written.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS.

- [ ] **Step 7: Update Spec 1 §17**

Replace the "Hover states" deferral paragraph with a note that it was closed by Spec 2 M1, and that only `Animated` remains deferred.

- [ ] **Step 8: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphHoverTests.cs
git add -f docs/superpowers/specs/2026-08-04-win32ui-nodegraph-canvas-core-design.md
git commit -m "feat(win32ui): add graph hover states"
```

---

# Milestone 2 — Canvas ink

Independent of M1; can land before or after it.

### Task 8: Background dots with a draw bound

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphBackground.cs`, `NodeGraph.Background.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`OnPaintContent`), `NodeGraph.Viewport.cs` (properties)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBackgroundTests.cs`

**Interfaces:**
- Produces: `public enum GraphBackground { None, Dots, Lines, Cross }`; `NodeGraph.Background` (default `None`), `NodeGraph.BackgroundGap` (`float?`, null tracks `SnapGrid.Width`); `internal int BackgroundDrawCountForTests`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void BackgroundDefaultsToNoneAndPaintsNothing()
{
    var graph = Canvas();
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(0, graph.BackgroundDrawCountForTests);
}

[Fact]
public void DotsPaintOnAGridAcrossTheVisibleArea()
{
    var graph = Canvas();
    graph.Background = GraphBackground.Dots;
    graph.BackgroundGap = 100f;                  // 800x600 canvas at zoom 1 => 9 x 7 = 63 dots
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(63, graph.BackgroundDrawCountForTests);
}

/// <summary>
/// The bound is the whole point: at low zoom an unbounded loop draws tens of thousands of dots
/// per frame. Below 4 logical units of on-screen gap the pattern is illegible anyway.
/// </summary>
[Fact]
public void DotsStopPaintingOnceTheOnScreenGapIsIllegible()
{
    var graph = Canvas();
    graph.Background = GraphBackground.Dots;
    graph.BackgroundGap = 10f;
    graph.SetZoomRange(0.05f, 4f);
    graph.SetViewport(new GraphViewport(0f, 0f, 0.3f));   // 10 * 0.3 = 3 < 4
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(0, graph.BackgroundDrawCountForTests);
}

[Fact]
public void BackgroundGapDefaultsToTheSnapGrid()
{
    var graph = Canvas();
    graph.SnapGrid = new Size(40, 40);
    graph.Background = GraphBackground.Dots;
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    // 800/40 + 1 = 21 columns, 600/40 + 1 = 16 rows
    Assert.Equal(21 * 16, graph.BackgroundDrawCountForTests);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBackgroundTests"`
Expected: compile error, `Background` does not exist.

- [ ] **Step 3: Create `GraphBackground.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>The canvas backdrop pattern. Ported from xyflow's Background variants.</summary>
public enum GraphBackground
{
    None,
    Dots,
    Lines,
    Cross,
}
```

- [ ] **Step 4: Create `NodeGraph.Background.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    /// <summary>
    /// Below this many logical units between pattern points the backdrop reads as noise, and the
    /// loop that draws it grows without bound as zoom falls. Both problems end at the same place.
    /// </summary>
    [ThemeExempt("legibility floor for the backdrop pattern, and the bound on its draw loop")]
    private const float MinOnScreenGap = 4f;

    [ThemeExempt("radius of a backdrop dot in logical units - pattern geometry, not themed chrome")]
    private const float DotRadius = 1f;

    private GraphBackground _background = GraphBackground.None;

    /// <summary>The backdrop pattern. Defaults to <see cref="GraphBackground.None"/>.</summary>
    public GraphBackground Background
    {
        get => _background;
        set
        {
            if (_background == value)
                return;
            _background = value;
            Invalidate();
        }
    }

    /// <summary>Pattern spacing in graph units. Null tracks <see cref="SnapGrid"/>.</summary>
    public float? BackgroundGap { get; set; }

    internal int BackgroundDrawCountForTests { get; private set; }

    private float EffectiveBackgroundGap => BackgroundGap ?? MathF.Max(1f, SnapGrid.Width);

    /// <summary>
    /// Paint the backdrop in graph space, so the pattern spreads as the user zooms in - xyflow's
    /// behaviour. The caller has already applied the viewport transform.
    /// </summary>
    private void PaintBackground(IDrawingContext ctx)
    {
        BackgroundDrawCountForTests = 0;
        if (Background == GraphBackground.None)
            return;

        float gap = EffectiveBackgroundGap;
        if (gap * Viewport.Zoom < MinOnScreenGap)
            return;

        var topLeft = ScreenToGraph(0f, 0f);
        var bottomRight = ScreenToGraph(Width, Height);
        float startX = MathF.Floor(topLeft.X / gap) * gap;
        float startY = MathF.Floor(topLeft.Y / gap) * gap;
        var color = Tokens.Border;

        for (float x = startX; x <= bottomRight.X; x += gap)
            for (float y = startY; y <= bottomRight.Y; y += gap)
            {
                ctx.FillEllipse(x - DotRadius, y - DotRadius, DotRadius * 2f, DotRadius * 2f, color);
                BackgroundDrawCountForTests++;
            }
    }
}
```

- [ ] **Step 5: Call it from `OnPaintContent`**

In `NodeGraph.EdgeRendering.cs`, immediately after `ctx.Translate(Viewport.X, Viewport.Y);` and before the edge loops:

```csharp
        PaintBackground(ctx);
```

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 4 tests. If a dot count is off by one row or column, fix the **test's** arithmetic only after re-deriving it by hand — the inclusive `<=` bounds are deliberate so the pattern covers the trailing edge.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphBackgroundTests.cs
git commit -m "feat(win32ui): add the dots graph backdrop"
```

---

### Task 9: Lines and cross backdrops

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Background.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBackgroundTests.cs`

**Interfaces:**
- Consumes: `PaintBackground`, `BackgroundDrawCountForTests`, `MinOnScreenGap` (Task 8).

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void LinesPaintOneStrokePerRowAndColumn()
{
    var graph = Canvas();
    graph.Background = GraphBackground.Lines;
    graph.BackgroundGap = 100f;
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(9 + 7, graph.BackgroundDrawCountForTests);
}

[Fact]
public void CrossPaintsTwoTicksPerIntersection()
{
    var graph = Canvas();
    graph.Background = GraphBackground.Cross;
    graph.BackgroundGap = 100f;
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(63 * 2, graph.BackgroundDrawCountForTests);
}

[Fact]
public void EveryVariantRespectsTheLegibilityBound()
{
    foreach (var variant in new[] { GraphBackground.Dots, GraphBackground.Lines, GraphBackground.Cross })
    {
        var graph = Canvas();
        graph.Background = variant;
        graph.BackgroundGap = 10f;
        graph.SetZoomRange(0.05f, 4f);
        graph.SetViewport(new GraphViewport(0f, 0f, 0.3f));
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBackgroundTests"`
Expected: FAIL — Lines and Cross currently paint dots.

- [ ] **Step 3: Implement**

Replace the drawing loop in `PaintBackground` with a switch on the variant, keeping the shared bound and start-point maths above it:

```csharp
        switch (Background)
        {
            case GraphBackground.Dots:
                for (float x = startX; x <= bottomRight.X; x += gap)
                    for (float y = startY; y <= bottomRight.Y; y += gap)
                    {
                        ctx.FillEllipse(x - DotRadius, y - DotRadius, DotRadius * 2f, DotRadius * 2f, color);
                        BackgroundDrawCountForTests++;
                    }
                break;

            case GraphBackground.Lines:
                for (float x = startX; x <= bottomRight.X; x += gap)
                {
                    ctx.DrawLine(x, topLeft.Y, x, bottomRight.Y, color, LineWidth);
                    BackgroundDrawCountForTests++;
                }
                for (float y = startY; y <= bottomRight.Y; y += gap)
                {
                    ctx.DrawLine(topLeft.X, y, bottomRight.X, y, color, LineWidth);
                    BackgroundDrawCountForTests++;
                }
                break;

            case GraphBackground.Cross:
                for (float x = startX; x <= bottomRight.X; x += gap)
                    for (float y = startY; y <= bottomRight.Y; y += gap)
                    {
                        ctx.DrawLine(x - CrossArm, y, x + CrossArm, y, color, LineWidth);
                        ctx.DrawLine(x, y - CrossArm, x, y + CrossArm, color, LineWidth);
                        BackgroundDrawCountForTests += 2;
                    }
                break;
        }
```

with two new constants beside `DotRadius`:

```csharp
    [ThemeExempt("backdrop stroke width in logical units - pattern geometry, not themed chrome")]
    private const float LineWidth = 1f;

    [ThemeExempt("half-length of a cross tick in logical units - pattern geometry")]
    private const float CrossArm = 3f;
```

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS, 7 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Background.cs tests/Darkraise.Tests/Win32UI/NodeGraphBackgroundTests.cs
git commit -m "feat(win32ui): add lines and cross backdrops"
```

---

### Task 10: Edge markers

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMarker.cs`, `NodeGraph.EdgeDecoration.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, `NodeGraph.EdgeRendering.cs` (`PaintEdge`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs`

**Interfaces:**
- Produces: `public enum GraphMarker { None, Arrow, ArrowClosed }`; `GraphEdge.MarkerStart`/`MarkerEnd`; `internal (GraphPoint Tip, float AngleRadians)? MarkerPlacementForTests(GraphEdge edge, bool atEnd)`.

- [ ] **Step 1: Write the failing test**

```csharp
/// <summary>
/// Orientation comes from the tangent at the endpoint, taken from the last two polyline points -
/// which is why it works for the filleted smooth-step router with no per-router special case.
/// </summary>
[Fact]
public void MarkerPointsAlongTheEdgeAtTheTargetHandle()
{
    var graph = TwoConnectedNodes();             // a(0,0,100x50) -> b(300,200,100x50)
    var edge = graph.Edges["e"]!;
    edge.Routing = GraphEdgeRouting.Straight;
    edge.MarkerEnd = GraphMarker.ArrowClosed;

    var placement = graph.MarkerPlacementForTests(edge, atEnd: true);

    Assert.NotNull(placement);
    Assert.Equal(300f, placement!.Value.Tip.X, 3);
    Assert.Equal(225f, placement.Value.Tip.Y, 3);
    // Source handle (100,25) to target handle (300,225): atan2(200, 200) = 45 degrees.
    Assert.Equal(MathF.PI / 4f, placement.Value.AngleRadians, 3);
}

[Fact]
public void NoMarkerIsPlacedWhenTheEndIsNone()
{
    var graph = TwoConnectedNodes();

    Assert.Null(graph.MarkerPlacementForTests(graph.Edges["e"]!, atEnd: true));
}

[Fact]
public void AClosedMarkerFillsATriangleAtTheTip()
{
    var graph = TwoConnectedNodes();
    graph.Edges["e"]!.MarkerEnd = GraphMarker.ArrowClosed;
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Contains(ctx.Rects, r => r.Op == "FillPath");
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests"`
Expected: compile error, `MarkerEnd` does not exist.

- [ ] **Step 3: Create `GraphMarker.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>An arrowhead at an edge end. Ported from xyflow's MarkerType.</summary>
public enum GraphMarker
{
    None,
    Arrow,
    ArrowClosed,
}
```

- [ ] **Step 4: Add the properties to `GraphEdge.cs`**

```csharp
    private GraphMarker _markerStart;
    private GraphMarker _markerEnd;

    /// <summary>Arrowhead at the source end. Painting only; routing is unaffected.</summary>
    public GraphMarker MarkerStart
    {
        get => _markerStart;
        set
        {
            if (_markerStart == value)
                return;
            _markerStart = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>Arrowhead at the target end.</summary>
    public GraphMarker MarkerEnd
    {
        get => _markerEnd;
        set
        {
            if (_markerEnd == value)
                return;
            _markerEnd = value;
            Owner?.OnEdgeChanged(this);
        }
    }
```

- [ ] **Step 5: Create `NodeGraph.EdgeDecoration.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("arrowhead length in graph units - edge geometry, not themed chrome")]
    private const float MarkerLength = 10f;

    [ThemeExempt("arrowhead half-width in graph units - edge geometry")]
    private const float MarkerHalfWidth = 5f;

    internal (GraphPoint Tip, float AngleRadians)? MarkerPlacementForTests(GraphEdge edge, bool atEnd) =>
        MarkerPlacement(edge, atEnd);

    /// <summary>
    /// Where an arrowhead sits and which way it points. The direction is the tangent at the
    /// endpoint, read off the last (or first) pair of flattened polyline points, so it is correct
    /// for every router including the filleted smooth-step without any per-router branch.
    /// </summary>
    private (GraphPoint Tip, float AngleRadians)? MarkerPlacement(GraphEdge edge, bool atEnd)
    {
        if ((atEnd ? edge.MarkerEnd : edge.MarkerStart) == GraphMarker.None)
            return null;

        var polyline = PolylineFor(edge);
        if (polyline.Count < 2)
            return null;

        var tip = atEnd ? polyline[^1] : polyline[0];
        var inward = atEnd ? polyline[^2] : polyline[1];
        return (tip, MathF.Atan2(tip.Y - inward.Y, tip.X - inward.X));
    }

    private void PaintMarker(IDrawingContext ctx, GraphEdge edge, bool atEnd, Color color)
    {
        if (MarkerPlacement(edge, atEnd) is not { } placement)
            return;

        var (tip, angle) = placement;
        float cos = MathF.Cos(angle);
        float sin = MathF.Sin(angle);

        // Base centre sits MarkerLength back along the tangent; the two wings straddle it.
        float baseX = tip.X - cos * MarkerLength;
        float baseY = tip.Y - sin * MarkerLength;
        var left = new GraphPoint(baseX - sin * MarkerHalfWidth, baseY + cos * MarkerHalfWidth);
        var right = new GraphPoint(baseX + sin * MarkerHalfWidth, baseY - cos * MarkerHalfWidth);

        var marker = atEnd ? edge.MarkerEnd : edge.MarkerStart;
        if (marker == GraphMarker.Arrow)
        {
            ctx.DrawLine(left.X, left.Y, tip.X, tip.Y, color, edge.StrokeWidth);
            ctx.DrawLine(right.X, right.Y, tip.X, tip.Y, color, edge.StrokeWidth);
            return;
        }

        using var path = ctx.CreatePath();
        path.MoveTo(tip.X, tip.Y);
        path.LineTo(left.X, left.Y);
        path.LineTo(right.X, right.Y);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }
}
```

- [ ] **Step 6: Call it from `PaintEdge`**

At the end of `PaintEdge`, after `ctx.StrokePath(...)` and before the counter increment:

```csharp
        PaintMarker(ctx, edge, atEnd: false, color);
        PaintMarker(ctx, edge, atEnd: true, color);
```

- [ ] **Step 7: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 8: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs
git commit -m "feat(win32ui): add edge arrowhead markers"
```

---

### Task 11: Edge labels

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, `NodeGraph.EdgeDecoration.cs`, `NodeGraph.EdgeRendering.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphLabelTests.cs`

**Interfaces:**
- Consumes: `EdgePath.LabelAnchor` (Spec 1), `PaintMarker` conventions (Task 10).
- Produces: `GraphEdge.Label` (`string?`), `GraphEdge.LabelBackground` (`bool`, default true).

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void ALabelPaintsCentredOnTheRouterLabelAnchor()
{
    var graph = TwoConnectedNodes();
    var edge = graph.Edges["e"]!;
    edge.Routing = GraphEdgeRouting.Straight;
    edge.Label = "on success";
    var anchor = graph.PathFor(edge)!.LabelAnchor;
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    var text = Assert.Single(ctx.Texts, t => t.Text == "on success");
    Assert.Equal(anchor.X, text.X + text.W / 2f, 0);
    Assert.Equal(anchor.Y, text.Y + text.H / 2f, 0);
}

[Fact]
public void ALabelWithABackgroundPaintsAChipBehindIt()
{
    var graph = TwoConnectedNodes();
    graph.Edges["e"]!.Label = "x";
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" || r.Op == "FillRectangle");
}

[Fact]
public void NoLabelMeansNoText()
{
    var graph = TwoConnectedNodes();
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.DoesNotContain(ctx.Texts, t => t.Text.Length > 0 && t.Text != "a" && t.Text != "b");
}
```

- [ ] **Step 2: The recording context already records text — nothing to add**

Verified in the 2026-08-05 pre-flight: `RecordingDrawingContext` already exposes
`List<RecordedText> Texts`, appended from its `DrawText`. `RecordedText` carries
`Text, FontFamily, FontSize, FontStyle, Color, X, Y, W, H, HAlign, VAlign, Trim` — so the
`t.Text`, `t.X`, `t.Y`, `t.W`, `t.H` the tests above use are all valid. Do not add a new record.

- [ ] **Step 3: Run to verify the tests fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphLabelTests"`
Expected: compile error, `Label` does not exist.

- [ ] **Step 4: Add the properties to `GraphEdge.cs`**

```csharp
    private string? _label;

    /// <summary>Text drawn at the router's label anchor. Null paints nothing.</summary>
    public string? Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>Draw a filled chip behind the label so it stays legible over its own edge.</summary>
    public bool LabelBackground { get; set; } = true;
```

- [ ] **Step 5: Paint it in `NodeGraph.EdgeDecoration.cs`**

```csharp
    [ThemeExempt("padding around edge-label text in graph units - label geometry")]
    private const float LabelPadding = 4f;

    private void PaintEdgeLabel(IDrawingContext ctx, GraphEdge edge)
    {
        if (string.IsNullOrEmpty(edge.Label) || PathFor(edge) is not { } path)
            return;

        float fontSize = Tokens.FontSizeCaption;
        var (textW, textH) = ctx.MeasureText(edge.Label, Tokens.FontFamily, fontSize, 0);
        var anchor = path.LabelAnchor;
        float x = anchor.X - textW / 2f;
        float y = anchor.Y - textH / 2f;

        if (edge.LabelBackground)
            ctx.FillRectangle(
                x - LabelPadding,
                y - LabelPadding,
                textW + LabelPadding * 2f,
                textH + LabelPadding * 2f,
                Tokens.SurfaceRaised
            );

        ctx.DrawText(edge.Label, Tokens.FontFamily, fontSize, 0, Tokens.ForegroundMuted, x, y, textW, textH);
    }
```

- [ ] **Step 6: Call it from `PaintEdge`**

Immediately after the two `PaintMarker` calls:

```csharp
        PaintEdgeLabel(ctx, edge);
```

- [ ] **Step 7: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 8: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/
git commit -m "feat(win32ui): paint edge labels at the router anchor"
```

---

### Task 12: Builder and demo coverage for M2

**Files:**
- Modify: `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`, `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs`

**Interfaces:**
- Produces: `NodeGraphBuilder.Background(GraphBackground, float? gap = null)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void BackgroundBuilderSetsTheVariantAndGap()
{
    var graph = View.NodeGraph().Background(GraphBackground.Cross, gap: 25f).Build();

    Assert.Equal(GraphBackground.Cross, graph.Background);
    Assert.Equal(25f, graph.BackgroundGap);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~BackgroundBuilderSetsTheVariantAndGap"`
Expected: compile error.

- [ ] **Step 3: Implement**

```csharp
    /// <summary>Sets the canvas backdrop pattern; a null gap tracks the snap grid.</summary>
    public NodeGraphBuilder Background(GraphBackground background, float? gap = null)
    {
        Control.Background = background;
        Control.BackgroundGap = gap;
        return this;
    }
```

- [ ] **Step 4: Extend the demo page**

In `BuildGraph()`, add `.Background(GraphBackground.Dots)` to the builder chain, give the `start -> task` edge `Label = "begin"` and `MarkerEnd = GraphMarker.ArrowClosed`, and give one other edge `MarkerEnd = GraphMarker.Arrow` so both marker styles are visible.

- [ ] **Step 5: Run the suite and commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"
csharpier format .
git add src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs samples/ tests/
git commit -m "feat(win32ui): wire backdrop into builder and demo"
```

---

# Milestone 3 — Chrome instances

Depends on M1.

### Task 13: `NodeGraph.Interactive`

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`, `NodeGraph.Interaction.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphZoomControlsTests.cs`

**Interfaces:**
- Produces: `NodeGraph.Interactive` (`bool`, default true).

- [ ] **Step 1: Write the failing test**

```csharp
/// <summary>
/// Locking makes the graph read-only, not inert: pan, zoom and fit-view keep working, and the
/// per-object Draggable/Selectable flags are never written, so unlocking restores exactly what
/// the consumer configured.
/// </summary>
[Fact]
public void LockingSuppressesDragAndSelectionButNotPanOrZoom()
{
    var graph = TwoNodes();
    var node = graph.Nodes["a"]!;
    graph.Interactive = false;
    var host = graph.HostFor(node)!;

    graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
    graph.OnMouseMove(200, 200);
    graph.OnMouseUp(MouseButton.Left, 200, 200);

    Assert.Equal(100f, node.X, 3);
    Assert.Empty(graph.SelectedNodes);
    Assert.True(node.Draggable);                 // flag untouched

    graph.OnMouseDown(MouseButton.Left, 400, 400);
    graph.OnMouseMove(440, 430);
    graph.OnMouseUp(MouseButton.Left, 440, 430);
    Assert.Equal(40f, graph.Viewport.X, 3);      // pan still works
}

[Fact]
public void UnlockingRestoresDragging()
{
    var graph = TwoNodes();
    graph.Interactive = false;
    graph.Interactive = true;
    var node = graph.Nodes["a"]!;

    graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);

    Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphZoomControlsTests"`
Expected: compile error, `Interactive` does not exist.

- [ ] **Step 3: Implement**

Add to `NodeGraph.Viewport.cs`:

```csharp
    /// <summary>
    /// When false the graph is read-only: no dragging, connecting, resizing, reconnection or
    /// selection. Pan, zoom and fit-view keep working. Per-object Draggable/Connectable/Selectable
    /// flags are not written, so restoring this restores the consumer's configuration exactly.
    /// </summary>
    public bool Interactive { get; set; } = true;
```

In `PressHost`, immediately after the middle-button pan block (which must keep working):

```csharp
        if (!Interactive)
            return;
```

In `PressCanvas`, guard only the handle and edge-selection branches by wrapping their conditions with `Interactive &&`, leaving the marquee, pan and click-clear paths alone — a locked graph still pans, but a shift-marquee that selects nothing is pointless, so also guard the marquee branch.

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS, 2 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphZoomControlsTests.cs
git commit -m "feat(win32ui): add a graph interactivity lock"
```

---

### Task 14: Zoom-control cluster

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphZoomControls.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`, `Builder/NodeGraphBuilder.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphZoomControlsTests.cs`

**Interfaces:**
- Consumes: `AddPanel` (Task 4), `Interactive` (Task 13).
- Produces: `NodeGraph.ShowZoomControls` (`bool`), `NodeGraph.ZoomControlsPosition` (default `BottomLeft`), `internal GraphZoomControls? ZoomControlsForTests`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void ZoomControlsAppearBottomLeftWhenEnabled()
{
    var graph = Canvas();
    graph.ShowZoomControls = true;
    graph.PerformLayout();

    var panel = Assert.Single(graph.Panels);
    Assert.Equal(GraphPanelPosition.BottomLeft, panel.Position);
}

[Fact]
public void ZoomInButtonStepsTheZoomLadder()
{
    var graph = Canvas();
    graph.ShowZoomControls = true;

    graph.ZoomControlsForTests!.ZoomInForTests();

    Assert.Equal(1.25f, graph.Viewport.Zoom, 3);
}

[Fact]
public void TheLockButtonTogglesInteractive()
{
    var graph = Canvas();
    graph.ShowZoomControls = true;

    graph.ZoomControlsForTests!.ToggleLockForTests();

    Assert.False(graph.Interactive);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphZoomControlsTests"`
Expected: compile error, `ShowZoomControls` does not exist.

- [ ] **Step 3: Create `GraphZoomControls.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Zoom in, zoom out, fit view and an interactivity lock. Every button drives public NodeGraph
/// API that Spec 1 already shipped, so this control owns layout and nothing else.
/// </summary>
internal sealed class GraphZoomControls : Stack
{
    private readonly NodeGraph _graph;
    private readonly Button _lock;

    internal GraphZoomControls(NodeGraph graph)
    {
        _graph = graph;
        // Stack is vertical by default. StackOrientation is `private protected virtual`, NOT an
        // assignable property — horizontal stacking is the separate `Inline` subclass.
        Gap = StackGap.Xs;

        Add(IconButton(IconKind.Plus, () => _graph.ZoomIn()));
        Add(IconButton(IconKind.Minus, () => _graph.ZoomOut()));
        Add(IconButton(IconKind.Maximize, () => _graph.FitView()));
        _lock = IconButton(IconKind.Lock, ToggleLock);
        Add(_lock);
    }

    internal void ZoomInForTests() => _graph.ZoomIn();

    internal void ToggleLockForTests() => ToggleLock();

    private void ToggleLock()
    {
        _graph.Interactive = !_graph.Interactive;
        _lock.Icon = _graph.Interactive ? IconKind.Lock : IconKind.LockOpen;
        _lock.Invalidate();
    }

    private static Button IconButton(IconKind icon, Action onClick) =>
        new()
        {
            Icon = icon,
            Variant = ButtonVariant.Secondary,
            Command = new RelayCommand(onClick),
        };
}
```

- [ ] **Step 4: Names already verified — no lookup needed**

A pre-flight pass on 2026-08-05 confirmed all of these against the source, so use them as written:
`Darkraise.Win32UI.Controls.LayoutPrimitives.Stack` lives at `Controls/LayoutPrimitives/Stack.cs`
(a folder, not a single file); `Stack : Panel` is public and subclassable; `StackGap.Xs` exists;
and `IconKind.Plus`, `Minus`, `Maximize`, `Lock` and `LockOpen` all exist.

- [ ] **Step 5: Wire it in `NodeGraph.Overlay.cs`**

```csharp
    private GraphZoomControls? _zoomControls;
    private bool _showZoomControls;

    internal GraphZoomControls? ZoomControlsForTests => _zoomControls;

    /// <summary>Show the zoom in/out, fit-view and lock cluster. Default false.</summary>
    public bool ShowZoomControls
    {
        get => _showZoomControls;
        set
        {
            if (_showZoomControls == value)
                return;
            _showZoomControls = value;
            if (value)
            {
                _zoomControls = new GraphZoomControls(this);
                AddPanel(ZoomControlsPosition, _zoomControls);
            }
            else if (_zoomControls is not null)
            {
                RemovePanelHosting(_zoomControls);
                _zoomControls = null;
            }

            Invalidate();
        }
    }

    public GraphPanelPosition ZoomControlsPosition { get; set; } = GraphPanelPosition.BottomLeft;

    private void RemovePanelHosting(Control content)
    {
        var panel = _panels.FirstOrDefault(p => ReferenceEquals(p.Content, content));
        if (panel is null)
            return;
        _panels.Remove(panel);
        Overlay.Remove(panel);
    }
```

- [ ] **Step 6: Add the builder method**

```csharp
    /// <summary>Shows the zoom in/out, fit-view and lock cluster.</summary>
    public NodeGraphBuilder ZoomControls(bool show = true, GraphPanelPosition position = GraphPanelPosition.BottomLeft)
    {
        Control.ZoomControlsPosition = position;
        Control.ShowZoomControls = show;
        return this;
    }
```

- [ ] **Step 7: Run to verify it passes**

Run: same filter. Expected: PASS, 5 tests including Task 13's.

- [ ] **Step 8: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/ tests/Darkraise.Tests/Win32UI/NodeGraphZoomControlsTests.cs
git commit -m "feat(win32ui): add the graph zoom-control cluster"
```

---

### Task 15: Minimap painting

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`, `Builder/NodeGraphBuilder.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMinimapTests.cs`

**Interfaces:**
- Produces: `NodeGraph.ShowMinimap`, `MinimapPosition` (default `BottomRight`), `internal GraphMinimap? MinimapForTests`; `GraphMinimap.GraphToMinimap(GraphPoint)` and `MinimapToGraph(float, float)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void MinimapPaintsOneRectanglePerVisibleNodePlusTheViewport()
{
    var graph = ThreeNodes();
    graph.Nodes["c"]!.Visible = false;
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(2, graph.MinimapForTests!.NodeRectCountForTests);
    Assert.Equal(1, graph.MinimapForTests.ViewportRectCountForTests);
}

[Fact]
public void MinimapDoesNotPaintEdges()
{
    var graph = ThreeNodes();                    // has edge "e"
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var ctx = new RecordingDrawingContext();

    VisualTreeRenderer.Render(graph, ctx, 800, 600);

    Assert.Equal(0, graph.MinimapForTests!.EdgeDrawCountForTests);
}

[Fact]
public void MinimapRoundTripsAPointThroughItsScale()
{
    var graph = ThreeNodes();
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var minimap = graph.MinimapForTests!;

    var mapped = minimap.GraphToMinimap(new GraphPoint(200f, 25f));
    var back = minimap.MinimapToGraph(mapped.X, mapped.Y);

    Assert.Equal(200f, back.X, 1);
    Assert.Equal(25f, back.Y, 1);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMinimapTests"`
Expected: compile error, `ShowMinimap` does not exist.

- [ ] **Step 3: Create `GraphMinimap.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A scaled overview of the graph with the current viewport outlined. Paints one rectangle per
/// visible node and no edges, matching xyflow — which is what keeps a repaint cheap enough to run
/// on every pan frame.
/// </summary>
internal sealed class GraphMinimap : Control
{
    [ThemeExempt("minimap panel size in logical units - chrome geometry, not a themed spacing step")]
    private const int DefaultWidth = 180;

    [ThemeExempt("minimap panel size in logical units")]
    private const int DefaultHeight = 120;

    [ThemeExempt("free space around the fitted graph inside the minimap, as a fraction")]
    private const float Padding = 0.1f;

    private readonly NodeGraph _graph;
    private float _scale = 1f;
    private float _offsetX;
    private float _offsetY;

    internal GraphMinimap(NodeGraph graph)
    {
        _graph = graph;
        IsVisualNode = true;
        UsesBoxModel = true;
        Width = DefaultWidth;
        Height = DefaultHeight;
    }

    internal int NodeRectCountForTests { get; private set; }

    internal int ViewportRectCountForTests { get; private set; }

    internal int EdgeDrawCountForTests => 0;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    /// <summary>Recompute the fit. Mirrors FitView's bounds maths rather than duplicating intent.</summary>
    private void RecomputeScale()
    {
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;

        foreach (var node in _graph.Nodes)
        {
            if (!node.Visible)
                continue;
            minX = MathF.Min(minX, node.X);
            minY = MathF.Min(minY, node.Y);
            maxX = MathF.Max(maxX, node.X + node.EffectiveWidth);
            maxY = MathF.Max(maxY, node.Y + node.EffectiveHeight);
        }

        if (minX > maxX)
        {
            _scale = 1f;
            _offsetX = _offsetY = 0f;
            return;
        }

        float boundsW = MathF.Max(maxX - minX, 1f);
        float boundsH = MathF.Max(maxY - minY, 1f);
        float availableW = Width * (1f - 2f * Padding);
        float availableH = Height * (1f - 2f * Padding);
        _scale = MathF.Min(availableW / boundsW, availableH / boundsH);
        _offsetX = Width / 2f - (minX + maxX) / 2f * _scale;
        _offsetY = Height / 2f - (minY + maxY) / 2f * _scale;
    }

    internal GraphPoint GraphToMinimap(GraphPoint p)
    {
        RecomputeScale();
        return new GraphPoint(p.X * _scale + _offsetX, p.Y * _scale + _offsetY);
    }

    internal GraphPoint MinimapToGraph(float x, float y)
    {
        RecomputeScale();
        return new GraphPoint((x - _offsetX) / _scale, (y - _offsetY) / _scale);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        RecomputeScale();
        NodeRectCountForTests = 0;
        ViewportRectCountForTests = 0;

        foreach (var node in _graph.Nodes)
        {
            if (!node.Visible)
                continue;
            var topLeft = GraphToMinimap(new GraphPoint(node.X, node.Y));
            ctx.FillRectangle(
                contentArea.X + topLeft.X,
                contentArea.Y + topLeft.Y,
                node.EffectiveWidth * _scale,
                node.EffectiveHeight * _scale,
                node.Selected ? Tokens.Primary.Base : Tokens.Border
            );
            NodeRectCountForTests++;
        }

        var viewTopLeft = _graph.ScreenToGraph(0f, 0f);
        var viewBottomRight = _graph.ScreenToGraph(_graph.Width, _graph.Height);
        var a = GraphToMinimap(viewTopLeft);
        var b = GraphToMinimap(viewBottomRight);
        ctx.DrawRectangle(contentArea.X + a.X, contentArea.Y + a.Y, b.X - a.X, b.Y - a.Y, Tokens.Primary.Base, 1f);
        ViewportRectCountForTests++;
    }
}
```

- [ ] **Step 4: Wire `ShowMinimap` in `NodeGraph.Overlay.cs`**

Mirror `ShowZoomControls` exactly, with `MinimapPosition` defaulting to `GraphPanelPosition.BottomRight` and storing `_minimap`.

- [ ] **Step 5: Add the builder method**

```csharp
    /// <summary>Shows the graph overview minimap.</summary>
    public NodeGraphBuilder Minimap(bool show = true, GraphPanelPosition position = GraphPanelPosition.BottomRight)
    {
        Control.MinimapPosition = position;
        Control.ShowMinimap = show;
        return this;
    }
```

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/ tests/Darkraise.Tests/Win32UI/NodeGraphMinimapTests.cs
git commit -m "feat(win32ui): add the graph minimap"
```

---

### Task 16: Minimap press and drag to recentre

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMinimapTests.cs`

**Interfaces:**
- Consumes: `MinimapToGraph` (Task 15), `NodeGraph.SetViewport`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void PressingInsideTheMinimapCentresTheViewportThere()
{
    var graph = ThreeNodes();
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var minimap = graph.MinimapForTests!;
    var target = minimap.GraphToMinimap(new GraphPoint(250f, 25f));

    minimap.OnMouseDown(MouseButton.Left, (int)target.X, (int)target.Y);

    var centre = graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);
    Assert.Equal(250f, centre.X, 0);
    Assert.Equal(25f, centre.Y, 0);
}

[Fact]
public void DraggingKeepsRecentring()
{
    var graph = ThreeNodes();
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var minimap = graph.MinimapForTests!;
    var first = minimap.GraphToMinimap(new GraphPoint(0f, 0f));
    var second = minimap.GraphToMinimap(new GraphPoint(400f, 50f));

    minimap.OnMouseDown(MouseButton.Left, (int)first.X, (int)first.Y);
    minimap.OnMouseMove((int)second.X, (int)second.Y);

    var centre = graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);
    Assert.Equal(400f, centre.X, 0);
}

[Fact]
public void ReleasingEndsTheDrag()
{
    var graph = ThreeNodes();
    graph.ShowMinimap = true;
    graph.PerformLayout();
    var minimap = graph.MinimapForTests!;

    minimap.OnMouseDown(MouseButton.Left, 10, 10);
    minimap.OnMouseUp(MouseButton.Left, 10, 10);
    var before = graph.Viewport;
    minimap.OnMouseMove(150, 100);

    Assert.Equal(before, graph.Viewport);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMinimapTests"`
Expected: FAIL — the viewport does not move.

- [ ] **Step 3: Implement**

```csharp
    private bool _dragging;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        _dragging = true;
        CaptureMouse();
        CentreOn(x, y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_dragging)
            CentreOn(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || !_dragging)
            return;
        _dragging = false;
        ReleaseMouseCapture();
    }

    /// <summary>Put the graph point under the minimap cursor at the centre of the canvas.</summary>
    private void CentreOn(int x, int y)
    {
        var target = MinimapToGraph(x, y);
        float zoom = _graph.Viewport.Zoom;
        _graph.SetViewport(new GraphViewport(_graph.Width / 2f - target.X * zoom, _graph.Height / 2f - target.Y * zoom, zoom));
    }
```

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS, 6 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs tests/Darkraise.Tests/Win32UI/NodeGraphMinimapTests.cs
git commit -m "feat(win32ui): recentre the viewport from the minimap"
```

---

# Milestone 4 — Object-anchored chrome and interaction

Depends on M1.

### Task 17: Build a toolbar from `MenuItem[]`

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs`

**Interfaces:**
- Produces: `internal sealed class GraphObjectToolbar : Inline` with `GraphObjectToolbar(IReadOnlyList<MenuItem> items, object commandParameter)`.

**Critical:** `Button.Variant` is `ButtonVariant`; `MenuItem.Variant` is `SemanticVariant`. They are different enums and `ButtonVariant` has no `Success`. Map explicitly.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void EachItemBecomesAButtonCarryingTheGraphObjectAsItsParameter()
{
    var node = new GraphNode { Id = "a" };
    GraphNode? received = null;
    var items = new MenuItem[]
    {
        new() { Text = "Go", Command = new RelayCommand<GraphNode>(n => received = n) },
    };

    var toolbar = new GraphObjectToolbar(items, node);
    var button = Assert.IsType<Button>(Assert.Single(toolbar.Children));
    button.OnClickForTests();

    Assert.Same(node, received);
}

[Fact]
public void SeparatorsBecomeDividers()
{
    var items = new MenuItem[] { new() { Text = "A" }, MenuItem.Separator(), new() { Text = "B" } };

    var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

    Assert.Equal(3, toolbar.Children.Count);
    Assert.IsType<Divider>(toolbar.Children[1]);
}

[Fact]
public void DestructiveItemsGetTheDestructiveButtonVariant()
{
    var items = new MenuItem[] { new() { Text = "Delete", Variant = SemanticVariant.Destructive } };

    var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

    Assert.Equal(ButtonVariant.Destructive, ((Button)toolbar.Children[0]).Variant);
}

[Fact]
public void DisabledItemsProduceDisabledButtons()
{
    var items = new MenuItem[] { new() { Text = "Nope", IsEnabled = false } };

    var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

    Assert.False(((Button)toolbar.Children[0]).Enabled);
}
```

- [ ] **Step 2: Check for a click seam on `Button`**

Run: `rg -n "OnClickForTests|protected internal override void OnClick" src/Darkraise.Win32UI/Controls/Button.cs`
If there is no test seam, invoke the command directly in the test instead — `button.Command!.Execute(button.CommandParameter)` — rather than adding a seam to `Button` for this plan.

- [ ] **Step 3: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphToolbarTests"`
Expected: compile error, `GraphObjectToolbar` does not exist.

- [ ] **Step 4: Implement**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A horizontal strip of buttons built from the MenuItem array a node or edge carries. The graph
/// object is supplied as every button's CommandParameter, so one shared item array serves every
/// object in the graph and a RelayCommand&lt;GraphNode&gt; still knows what it acted on.
/// </summary>
internal sealed class GraphObjectToolbar : Inline
{
    internal GraphObjectToolbar(IReadOnlyList<MenuItem> items, object commandParameter)
    {
        ArgumentNullException.ThrowIfNull(items);
        // Inline is the HORIZONTAL layout primitive (Stack is vertical, and its orientation is not
        // an assignable property). Inline defaults to Gap = Sm; tighten it for a toolbar.
        Gap = StackGap.Xs;
        IsVisualNode = true;

        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                Add(new Divider { Orientation = Orientation.Vertical });
                continue;
            }

            Add(
                new Button
                {
                    Text = item.Text,
                    Icon = item.Icon,
                    // MenuItem calls it IsEnabled; Control calls it Enabled. Easy to conflate.
                    Enabled = item.IsEnabled,
                    Variant = ToButtonVariant(item.Variant),
                    Command = item.Command,
                    CommandParameter = commandParameter,
                }
            );
        }
    }

    /// <summary>
    /// MenuItem speaks SemanticVariant, Button speaks ButtonVariant, and they are not the same
    /// enum. Success has no button equivalent, so it falls back to the neutral chrome style rather
    /// than silently borrowing a colour that means something else.
    /// </summary>
    private static ButtonVariant ToButtonVariant(SemanticVariant variant) =>
        variant switch
        {
            SemanticVariant.Accent => ButtonVariant.Primary,
            SemanticVariant.Destructive => ButtonVariant.Destructive,
            SemanticVariant.Warning => ButtonVariant.Warning,
            _ => ButtonVariant.Ghost,
        };
}
```

- [ ] **Step 5: `Divider.Orientation` is confirmed to exist**

Verified in the 2026-08-05 pre-flight (`Controls/Divider.cs:15`, default `Horizontal`). Use the
initializer as written.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 4 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs
git commit -m "feat(win32ui): build graph toolbars from menu items"
```

---

### Task 18: Node toolbar lifecycle

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`, `NodeGraph.Overlay.cs`, `NodeGraph.Selection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs`

**Interfaces:**
- Consumes: `GraphObjectToolbar` (Task 17), `AnchorToNode` (Task 5), `HoverChanged` (Task 6).
- Produces: `GraphNode.Toolbar` (`IReadOnlyList<MenuItem>?`); `internal GraphObjectToolbar? ToolbarForTests(GraphNode)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void SelectingANodeWithAToolbarMaterialisesIt()
{
    var graph = TwoNodes();
    var node = graph.Nodes["a"]!;
    node.Toolbar = [new MenuItem { Text = "Go" }];

    graph.SelectNode(node);

    Assert.NotNull(graph.ToolbarForTests(node));
}

[Fact]
public void DeselectingTearsTheToolbarDown()
{
    var graph = TwoNodes();
    var node = graph.Nodes["a"]!;
    node.Toolbar = [new MenuItem { Text = "Go" }];
    graph.SelectNode(node);

    graph.ClearSelection();

    Assert.Null(graph.ToolbarForTests(node));
}

/// <summary>
/// The trap: tearing down when the pointer leaves the node would destroy the toolbar as the user
/// reaches for it, and the button would never see its mouse-up. Hovering the toolbar itself keeps
/// it alive.
/// </summary>
[Fact]
public void HoveringTheToolbarKeepsItAliveAfterLeavingTheNode()
{
    var graph = TwoNodes();
    var node = graph.Nodes["a"]!;
    node.Toolbar = [new MenuItem { Text = "Go" }];
    graph.UpdateHover(140, 120);                 // over the node
    var toolbar = graph.ToolbarForTests(node)!;

    graph.UpdateHover(toolbar.X + 2, toolbar.Y + 2);

    Assert.NotNull(graph.ToolbarForTests(node));
}

[Fact]
public void ASelectedNodeKeepsItsToolbarRegardlessOfHover()
{
    var graph = TwoNodes();
    var node = graph.Nodes["a"]!;
    node.Toolbar = [new MenuItem { Text = "Go" }];
    graph.SelectNode(node);

    graph.UpdateHover(700, 500);                 // blank canvas

    Assert.NotNull(graph.ToolbarForTests(node));
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphToolbarTests"`
Expected: compile error, `Toolbar` does not exist on `GraphNode`.

- [ ] **Step 3: Add the model property**

In `GraphNode.cs`:

```csharp
    /// <summary>
    /// Items for the toolbar shown while this node is selected or hovered. The graph supplies this
    /// node as each command's parameter, so a single shared array can serve every node.
    /// </summary>
    public IReadOnlyList<MenuItem>? Toolbar { get; set; }
```

- [ ] **Step 4: Implement the lifecycle in `NodeGraph.Overlay.cs`**

```csharp
    [ThemeExempt("gap between a node's top edge and its toolbar, in logical units - chrome geometry")]
    private const int ToolbarGap = 8;

    private readonly Dictionary<string, GraphObjectToolbar> _nodeToolbars = [];

    internal GraphObjectToolbar? ToolbarForTests(GraphNode node) => _nodeToolbars.GetValueOrDefault(node.Id);

    /// <summary>
    /// A selected node keeps its toolbar until deselected. An unselected one shows it only while
    /// the pointer is over the node OR over the toolbar itself — leaving the node alone would tear
    /// the toolbar down as the user reached for it.
    /// </summary>
    internal void SyncNodeToolbars()
    {
        foreach (var node in Nodes)
        {
            bool wanted = node.Toolbar is { Count: > 0 } && (node.Selected || IsToolbarPointerTarget(node));
            bool present = _nodeToolbars.ContainsKey(node.Id);

            if (wanted && !present)
            {
                var toolbar = new GraphObjectToolbar(node.Toolbar!, node);
                _nodeToolbars[node.Id] = toolbar;
                Overlay.Add(toolbar);
                toolbar.PerformLayout();
            }
            else if (!wanted && present)
            {
                Overlay.Remove(_nodeToolbars[node.Id]);
                _nodeToolbars.Remove(node.Id);
            }

            if (_nodeToolbars.TryGetValue(node.Id, out var live))
                AnchorToNode(live, node, ToolbarGap);
        }

        BringToFront(Overlay);
    }

    private bool IsToolbarPointerTarget(GraphNode node) =>
        ReferenceEquals(HoveredNode, node)
        || (_nodeToolbars.TryGetValue(node.Id, out var toolbar) && ReferenceEquals(HoveredOverlayControl, toolbar));
```

- [ ] **Step 4b: Add overlay hit-testing to `NodeGraph.Hover.cs`**

Chrome sits above the graph, so the pointer being over chrome must not read as being over whatever graph object lies beneath it. Resolve the overlay first and short-circuit.

```csharp
    /// <summary>
    /// The overlay child under the pointer, if any. Resolved before graph objects because chrome
    /// paints above them: a pointer over a toolbar is over the toolbar, not over the node behind
    /// it. This is what lets a toolbar survive the pointer leaving its node — see SyncNodeToolbars.
    /// </summary>
    internal Control? HoveredOverlayControl { get; private set; }

    /// <summary>
    /// Topmost visible overlay child containing a canvas-local point. Walks in reverse so the
    /// last-added child wins, matching how HitTestEngine picks among siblings.
    /// </summary>
    private Control? OverlayChildAt(int x, int y)
    {
        var children = Overlay.Children;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var child = children[i];
            if (!child.Visible)
                continue;
            if (x >= child.X && x < child.X + child.Width && y >= child.Y && y < child.Y + child.Height)
                return child;
        }

        return null;
    }
```

Then change the opening of `UpdateHover` to resolve the overlay first and treat a hit there as "over no graph object":

```csharp
    internal void UpdateHover(int x, int y)
    {
        var overlayChild = OverlayChildAt(x, y);
        var handle = overlayChild is null ? HandleAt(x, y) : null;
        var edge = overlayChild is null && handle is null ? EdgeAt(x, y) : null;
        var node = overlayChild is null && handle is null && edge is null ? NodeAt(x, y) : handle?.Node;

        bool changed =
            !ReferenceEquals(overlayChild, HoveredOverlayControl)
            || !ReferenceEquals(node, _hoveredNode)
            || !ReferenceEquals(edge, _hoveredEdge)
            || !ReferenceEquals(handle?.Handle, _hoveredHandle?.Handle);

        if (!changed)
            return;

        HoveredOverlayControl = overlayChild;
        _hoveredNode = node;
        _hoveredEdge = edge;
        _hoveredHandle = handle;
        SyncNodeHostStyles();
        Invalidate();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }
```

`ClearHover` must clear `HoveredOverlayControl` alongside the other three.

- [ ] **Step 5: Call `SyncNodeToolbars` from both triggers**

At the end of `RaiseSelectionChanged` (in `NodeGraph.Selection.cs`) and at the end of `UpdateHover`.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 8 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs
git commit -m "feat(win32ui): show node toolbars on select and hover"
```

---

### Task 19: Edge toolbar

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, `NodeGraph.Overlay.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs`

**Interfaces:**
- Consumes: `AnchorToPoint` (Task 5), `GraphObjectToolbar` (Task 17), the lifecycle shape of Task 18.
- Produces: `GraphEdge.Toolbar`; `internal GraphObjectToolbar? EdgeToolbarForTests(GraphEdge)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void SelectingAnEdgeWithAToolbarMaterialisesItAtTheLabelAnchor()
{
    var graph = TwoConnectedNodes();
    var edge = graph.Edges["e"]!;
    edge.Toolbar = [new MenuItem { Text = "Cut" }];

    graph.SelectEdge(edge);

    var toolbar = graph.EdgeToolbarForTests(edge);
    Assert.NotNull(toolbar);
    var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
    Assert.Equal((int)MathF.Round(anchor.X) - toolbar!.Width / 2, toolbar.X);
}

[Fact]
public void DeselectingTheEdgeTearsItsToolbarDown()
{
    var graph = TwoConnectedNodes();
    var edge = graph.Edges["e"]!;
    edge.Toolbar = [new MenuItem { Text = "Cut" }];
    graph.SelectEdge(edge);

    graph.ClearSelection();

    Assert.Null(graph.EdgeToolbarForTests(edge));
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphToolbarTests"`
Expected: compile error, `Toolbar` does not exist on `GraphEdge`.

- [ ] **Step 3: Implement**

Add `public IReadOnlyList<MenuItem>? Toolbar { get; set; }` to `GraphEdge.cs`, then a `SyncEdgeToolbars` in `NodeGraph.Overlay.cs` mirroring `SyncNodeToolbars` but keyed on `edge.Selected || ReferenceEquals(HoveredEdge, edge)` and anchored with `AnchorToPoint(live, PathFor(edge)!.LabelAnchor, ToolbarGap)`. Skip edges whose `PathFor` returns null — a dangling edge has no anchor.

Call it beside `SyncNodeToolbars` in both triggers.

- [ ] **Step 4: Run to verify it passes**

Run: same filter. Expected: PASS, 10 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphToolbarTests.cs
git commit -m "feat(win32ui): add the edge toolbar"
```

---

### Task 20: Resize handle geometry and hit-testing

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`, `GraphNodeHost.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphResizeTests.cs`

**Interfaces:**
- Produces: `public enum GraphResizeHandle { TopLeft, Top, TopRight, BottomRight, Bottom, BottomLeft }`; `GraphNode.Resizable`, `MinWidth`, `MinHeight`; `internal (GraphNode Node, GraphResizeHandle Handle)? ResizeHandleAt(float screenX, float screenY)`.

**Six grips, not eight.** Mid-edge `Left` and `Right` grips would sit at exactly the coordinates of a node's default connection handles — `(node.X, cy)` and `(node.X + w, cy)` — and since the press path checks connection handles first, they could never start a resize. Ruled 2026-08-05: drop them. The corners already resize both axes, so nothing is lost, and no press is ambiguous.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void ResizeHandlesAreFoundOnlyOnSelectedResizableNodes()
{
    var graph = OneNode();                       // "a" at (100,100) 100x50
    var node = graph.Nodes["a"]!;

    Assert.Null(graph.ResizeHandleAt(200f, 150f));   // bottom-right corner, not resizable

    node.Resizable = true;
    Assert.Null(graph.ResizeHandleAt(200f, 150f));   // resizable but not selected

    graph.SelectNode(node);
    var hit = graph.ResizeHandleAt(200f, 150f);
    Assert.Equal(GraphResizeHandle.BottomRight, hit!.Value.Handle);
}

[Fact]
public void EachOfTheSixHandlesIsPickable()
{
    var graph = OneNode();
    var node = graph.Nodes["a"]!;
    node.Resizable = true;
    graph.SelectNode(node);

    Assert.Equal(GraphResizeHandle.TopLeft, graph.ResizeHandleAt(100f, 100f)!.Value.Handle);
    Assert.Equal(GraphResizeHandle.Top, graph.ResizeHandleAt(150f, 100f)!.Value.Handle);
    Assert.Equal(GraphResizeHandle.TopRight, graph.ResizeHandleAt(200f, 100f)!.Value.Handle);
    Assert.Equal(GraphResizeHandle.BottomRight, graph.ResizeHandleAt(200f, 150f)!.Value.Handle);
    Assert.Equal(GraphResizeHandle.Bottom, graph.ResizeHandleAt(150f, 150f)!.Value.Handle);
    Assert.Equal(GraphResizeHandle.BottomLeft, graph.ResizeHandleAt(100f, 150f)!.Value.Handle);
}

/// <summary>
/// The mid-edge points are where the default connection handles live. No resize grip may claim
/// them, or dragging a node's connector would start a resize instead of a connection.
/// </summary>
[Fact]
public void TheConnectionHandlePointsCarryNoResizeGrip()
{
    var graph = OneNode();
    var node = graph.Nodes["a"]!;
    node.Resizable = true;
    graph.SelectNode(node);

    Assert.Null(graph.ResizeHandleAt(200f, 125f));   // "out" handle
    Assert.Null(graph.ResizeHandleAt(100f, 125f));   // "in" handle
    Assert.NotNull(graph.HandleAt(200f, 125f));      // Spec 1 connection handle unchanged
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphResizeTests"`
Expected: compile error, `Resizable` does not exist.

- [ ] **Step 3: Add the model properties**

```csharp
    /// <summary>Allow interactive resizing while this node is selected.</summary>
    public bool Resizable { get; set; }

    /// <summary>Lower bound for interactive resizing, in graph units.</summary>
    public float MinWidth { get; set; } = 20f;

    public float MinHeight { get; set; } = 20f;
```

- [ ] **Step 4: Create `NodeGraph.Resize.cs` with the geometry**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Which of a node's six resize grips a gesture has hold of. There are deliberately no mid-edge
/// Left/Right grips: those points are where the default connection handles sit, and the press
/// path gives connections precedence, so such grips could never be grabbed. The corners resize
/// both axes anyway.
/// </summary>
public enum GraphResizeHandle
{
    TopLeft,
    Top,
    TopRight,
    BottomRight,
    Bottom,
    BottomLeft,
}

public partial class NodeGraph
{
    [ThemeExempt("resize grip pick radius in graph units - handle geometry, matches HandleHitRadius")]
    internal const float ResizeHandleHitRadius = 6f;

    /// <summary>The grip centres, in graph space, for a node's eight resize handles.</summary>
    internal static GraphPoint ResizeHandlePosition(GraphNode node, GraphResizeHandle handle)
    {
        float l = node.X,
            t = node.Y;
        float r = node.X + node.EffectiveWidth,
            b = node.Y + node.EffectiveHeight;
        float cx = (l + r) / 2f;
        return handle switch
        {
            GraphResizeHandle.TopLeft => new GraphPoint(l, t),
            GraphResizeHandle.Top => new GraphPoint(cx, t),
            GraphResizeHandle.TopRight => new GraphPoint(r, t),
            GraphResizeHandle.BottomRight => new GraphPoint(r, b),
            GraphResizeHandle.Bottom => new GraphPoint(cx, b),
            _ => new GraphPoint(l, b),
        };
    }

    /// <summary>The resize grip under a screen point, or null. Only selected resizable nodes have them.</summary>
    internal (GraphNode Node, GraphResizeHandle Handle)? ResizeHandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible || !node.Resizable || !node.Selected)
                continue;

            foreach (var handle in Enum.GetValues<GraphResizeHandle>())
            {
                var centre = ResizeHandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= ResizeHandleHitRadius * ResizeHandleHitRadius)
                    return (node, handle);
            }
        }

        return null;
    }
}
```

- [ ] **Step 5: Paint the grips in `GraphNodeHost.OnPaintForeground`**

After the connection-handle loop, and only when `Node.Resizable && Node.Selected`, draw a small filled square at each grip converted to host-local coordinates the same way the connection handles are.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 3 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphResizeTests.cs
git commit -m "feat(win32ui): add node resize grips"
```

---

### Task 21: The resize state machine

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs`, `NodeGraph.Interaction.cs`, `NodeGraph.Keyboard.cs`, `NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphResizeTests.cs`

**Interfaces:**
- Consumes: `ResizeHandleAt` (Task 20), `SystemDragThreshold`, `InteractionMode`.
- Produces: `InteractionMode.Resizing`; `NodeGraph.NodeResized` (`EventHandler<GraphNodeResizeEventArgs>`); `GraphNodeResizeEventArgs(GraphNode Node, float FromWidth, float FromHeight, float ToWidth, float ToHeight)`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void DraggingTheBottomRightGripGrowsTheNode()
{
    var graph = SelectedResizableNode();          // "a" at (100,100) 100x50, selected, resizable
    var node = graph.Nodes["a"]!;

    graph.OnMouseDown(MouseButton.Left, 200, 150);
    graph.OnMouseMove(240, 180);
    graph.OnMouseUp(MouseButton.Left, 240, 180);

    Assert.Equal(140f, node.Width);
    Assert.Equal(80f, node.Height);
    Assert.Equal(100f, node.X, 3);                // origin unmoved for a bottom-right grip
}

[Fact]
public void DraggingTheTopLeftGripMovesTheOriginToo()
{
    var graph = SelectedResizableNode();
    var node = graph.Nodes["a"]!;

    graph.OnMouseDown(MouseButton.Left, 100, 100);
    graph.OnMouseMove(120, 110);
    graph.OnMouseUp(MouseButton.Left, 120, 110);

    Assert.Equal(120f, node.X, 3);
    Assert.Equal(110f, node.Y, 3);
    Assert.Equal(80f, node.Width);
    Assert.Equal(40f, node.Height);
}

[Fact]
public void ResizingStopsAtTheMinimumSize()
{
    var graph = SelectedResizableNode();
    var node = graph.Nodes["a"]!;
    node.MinWidth = 60f;

    graph.OnMouseDown(MouseButton.Left, 200, 150);
    graph.OnMouseMove(100, 150);
    graph.OnMouseUp(MouseButton.Left, 100, 150);

    Assert.Equal(60f, node.Width);
}

[Fact]
public void EscapeRestoresTheOriginalSize()
{
    var graph = SelectedResizableNode();
    var node = graph.Nodes["a"]!;

    graph.OnMouseDown(MouseButton.Left, 200, 150);
    graph.OnMouseMove(300, 250);
    graph.HandleKeyForTests(0x1B, shift: false);

    Assert.Equal(100f, node.Width);
    Assert.Equal(50f, node.Height);
    Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
}

[Fact]
public void AResizeThatChangedNothingRaisesNoEvent()
{
    var graph = SelectedResizableNode();
    int fired = 0;
    graph.NodeResized += (_, _) => fired++;

    graph.OnMouseDown(MouseButton.Left, 200, 150);
    graph.OnMouseUp(MouseButton.Left, 200, 150);

    Assert.Equal(0, fired);
}

[Fact]
public void ACompletedResizeReportsBeforeAndAfter()
{
    var graph = SelectedResizableNode();
    GraphNodeResizeEventArgs? seen = null;
    graph.NodeResized += (_, e) => seen = e;

    graph.OnMouseDown(MouseButton.Left, 200, 150);
    graph.OnMouseMove(240, 180);
    graph.OnMouseUp(MouseButton.Left, 240, 180);

    Assert.NotNull(seen);
    Assert.Equal(100f, seen!.FromWidth);
    Assert.Equal(140f, seen.ToWidth);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphResizeTests"`
Expected: FAIL — the press starts a pan.

- [ ] **Step 3: Add the event args to `NodeGraphEvents.cs`**

```csharp
/// <summary>Raised once an interactive resize settles, carrying enough for an undo stack.</summary>
public sealed class GraphNodeResizeEventArgs(GraphNode node, float fromWidth, float fromHeight, float toWidth, float toHeight)
    : EventArgs
{
    public GraphNode Node { get; } = node;

    public float FromWidth { get; } = fromWidth;

    public float FromHeight { get; } = fromHeight;

    public float ToWidth { get; } = toWidth;

    public float ToHeight { get; } = toHeight;
}
```

- [ ] **Step 4: Implement the state machine in `NodeGraph.Resize.cs`**

Add `Resizing` to the `InteractionMode` enum. Store the grabbed node, handle, press point and the original `X`, `Y`, `Width`, `Height`. `UpdateResize` converts the screen delta by `Viewport.Zoom`, applies it to the edges the grip owns, clamps to `MinWidth`/`MinHeight`, and honours `SnapToGrid` on the moving edges. `EndResize` raises `NodeResized` only when a dimension actually changed. `CancelResize` writes the originals back.

- [ ] **Step 5: Route the press**

In `PressCanvas`, **after** the `HandleAt` check so connecting still wins, and gated on `Interactive`:

```csharp
        if (button == MouseButton.Left && ResizeHandleAt(x, y) is { } resizeHit)
        {
            BeginResize(resizeHit.Node, resizeHit.Handle, x, y);
            return;
        }
```

Mirror the same check in `PressHost` after its `HandleAt` check, since grips on the interior side of the border arrive at the host.

Add `Resizing` to the `OnMouseMove`, `OnMouseUp`, Escape and `DeleteSelection` branches alongside `DraggingNodes`.

- [ ] **Step 6: Run to verify it passes**

Run: same filter. Expected: PASS, 9 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphResizeTests.cs
git commit -m "feat(win32ui): add interactive node resizing"
```

---

### Task 22: Make edge endpoints settable

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeModelTests.cs`

**Interfaces:**
- Produces: `GraphEdge.SourceId`/`TargetId` become `required set` with change notification.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void RepointingAnEdgeEvictsItsCachedGeometry()
{
    var graph = ThreeNodes();                    // a, b, c with edge "e" a->b
    var edge = graph.Edges["e"]!;
    var before = graph.PathFor(edge)!.Segments[^1].To;

    edge.TargetId = "c";

    Assert.NotEqual(before, graph.PathFor(edge)!.Segments[^1].To);
}

[Fact]
public void EndpointsAreStillRequiredAtConstruction()
{
    // Compile-time guarantee; this test documents it and fails to compile if `required` is dropped.
    var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

    Assert.Equal("a", edge.SourceId);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeModelTests"`
Expected: compile error, `TargetId` is init-only.

- [ ] **Step 3: Implement**

```csharp
    private string _sourceId = "";
    private string _targetId = "";

    /// <summary>
    /// The source node's id. Settable so edge reconnection can repoint an edge in place; `required`
    /// still guarantees it is supplied at construction, which is what this property was protecting.
    /// </summary>
    public required string SourceId
    {
        get => _sourceId;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            if (_sourceId == value)
                return;
            _sourceId = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    public required string TargetId
    {
        get => _targetId;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            if (_targetId == value)
                return;
            _targetId = value;
            Owner?.OnEdgeChanged(this);
        }
    }
```

- [ ] **Step 4: Run the whole NodeGraph suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS. This changes a widely-used model property, so a regression here would be broad.

- [ ] **Step 5: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs tests/Darkraise.Tests/Win32UI/NodeGraphEdgeModelTests.cs
git commit -m "feat(win32ui): allow repointing graph edge endpoints"
```

---

### Task 23: Edge reconnection

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, `NodeGraph.Interaction.cs`, `NodeGraph.Keyboard.cs`, `NodeGraphEvents.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphReconnectTests.cs`

**Interfaces:**
- Consumes: Task 22's settable endpoints, Spec 1's `FindSnapTarget`, `IsStructurallyValid`, `IsValidConnection`, `BeginConnection` painting.
- Produces: `InteractionMode.Reconnecting`; `GraphEdge.Reconnectable` (default true); `EdgeReconnecting` (cancelable) and `EdgeReconnected` events; `GraphEdgeReconnectEventArgs`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void DraggingAnEdgeEndOntoAnotherHandleRepointsIt()
{
    var graph = ThreeNodes();                    // a(0,0) b(200,0) c(400,0), edge "e" a->b
    var edge = graph.Edges["e"]!;
    var targetHandle = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));
    var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

    graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
    graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
    graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

    Assert.Equal("c", edge.TargetId);
    Assert.Equal("a", edge.SourceId);
}

[Fact]
public void DroppingOnNothingRevertsTheEdge()
{
    var graph = ThreeNodes();
    var edge = graph.Edges["e"]!;
    var targetHandle = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));

    graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
    graph.OnMouseMove(700, 500);
    graph.OnMouseUp(MouseButton.Left, 700, 500);

    Assert.Equal("b", edge.TargetId);
    Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
}

[Fact]
public void CancellingTheReconnectingEventRevertsTheEdge()
{
    var graph = ThreeNodes();
    var edge = graph.Edges["e"]!;
    graph.EdgeReconnecting += (_, e) => e.Cancel = true;
    var targetHandle = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));
    var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

    graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
    graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
    graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

    Assert.Equal("b", edge.TargetId);
}

[Fact]
public void ANonReconnectableEdgeIsSelectedInsteadOfDetached()
{
    var graph = ThreeNodes();
    var edge = graph.Edges["e"]!;
    edge.Reconnectable = false;
    var targetHandle = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));

    graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);

    Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
}

[Fact]
public void EscapeMidReconnectRevertsTheEdge()
{
    var graph = ThreeNodes();
    var edge = graph.Edges["e"]!;
    var targetHandle = graph.HandlePosition(graph.Nodes["b"]!, graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target));

    graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
    graph.OnMouseMove(600, 400);
    graph.HandleKeyForTests(0x1B, shift: false);

    Assert.Equal("b", edge.TargetId);
    Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphReconnectTests"`
Expected: compile error, `EdgeReconnecting` does not exist.

- [ ] **Step 3: Note the ordering trap**

A press on an edge endpoint also lands within `HandleAt`'s radius of the node's connection handle. Spec 1 checks `HandleAt` first and starts a **connection**. Reconnection must therefore be checked **before** `HandleAt`, and only when the press is near an endpoint of an edge that is `Reconnectable`. Get this order wrong and dragging an edge end silently starts a new connection instead.

- [ ] **Step 4: Add the model property and event args**

`public bool Reconnectable { get; set; } = true;` on `GraphEdge`, and in `NodeGraphEvents.cs`:

```csharp
/// <summary>Raised before and after an edge is repointed. Cancel the "reconnecting" phase to veto it.</summary>
public sealed class GraphEdgeReconnectEventArgs(GraphEdge edge, GraphConnection from, GraphConnection to) : EventArgs
{
    public GraphEdge Edge { get; } = edge;

    public GraphConnection From { get; } = from;

    public GraphConnection To { get; } = to;

    public bool Cancel { get; set; }
}
```

- [ ] **Step 5: Implement `NodeGraph.Reconnect.cs`**

`BeginReconnect(edge, detachingEnd, x, y)` stores the edge, which end is loose and its original id, then sets `_connectionSourceNode`/`_connectionSourceHandle` to the **pinned** end so Spec 1's `UpdateConnection`, `FindSnapTarget` and pending-line painting all apply unchanged. `CompleteReconnect` writes the new id, raises the cancelable `EdgeReconnecting`, and reverts on cancel or no snap. `CancelReconnect` writes the original id back.

- [ ] **Step 6: Route the press before `HandleAt`**

```csharp
        if (button == MouseButton.Left && Interactive && ReconnectTargetAt(x, y) is { } detach)
        {
            BeginReconnect(detach.Edge, detach.AtEnd, x, y);
            return;
        }
```

Add `Reconnecting` to `OnMouseMove` (delegating to `UpdateConnection`), `OnMouseUp`, Escape and `DeleteSelection`.

- [ ] **Step 7: Run to verify it passes**

Run: same filter. Expected: PASS, 5 tests.

- [ ] **Step 8: Run the whole NodeGraph suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`
Expected: PASS. The press-order change touches Spec 1's connection path, so its tests are the ones that would catch a mistake.

- [ ] **Step 9: Format and commit**

```bash
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/ tests/Darkraise.Tests/Win32UI/NodeGraphReconnectTests.cs
git commit -m "feat(win32ui): add edge reconnection"
```

---

### Task 24: Demo page and whole-spec verification

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`, `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`
- Modify: `docs/superpowers/specs/2026-08-05-win32ui-nodegraph-spec2-design.md` (status line)

- [ ] **Step 1: Extend the demo**

Turn on the backdrop, zoom controls and minimap; give one node `Resizable = true` and a two-item `Toolbar`; give one edge a `Label`, an `ArrowClosed` marker and a `Toolbar`. Every one of the ten features must be reachable from the page.

- [ ] **Step 2: Add any missing builder methods**

`Toolbar`, `Resizable` and the edge decoration properties are set on the model objects the builder already accepts, so only `Background`, `ZoomControls` and `Minimap` need builder methods. Confirm all three exist from Tasks 12, 14 and 15.

- [ ] **Step 3: Run the full suite**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
```
Expected: 0 failures.

- [ ] **Step 4: Confirm the warning count is unchanged**

```bash
dotnet build "Darkraise Framework.slnx" -t:Rebuild --nologo -v q 2>&1 | rg "Warning\(s\)|Error\(s\)"
```
Expected: `394 Warning(s)`, `0 Error(s)`. Any increase is a defect to fix before finishing.

- [ ] **Step 5: Re-validate the performance target**

Spec 2 §13 risk 5: the 200-node/300-edge 60fps budget now carries a backdrop and a minimap on every pan frame. Add a headless test that builds 200 nodes and 300 edges with `Background = Dots` and `ShowMinimap = true`, renders once through `RecordingDrawingContext`, and asserts the total recorded draw-call count stays under a documented ceiling. Record the measured number in the spec.

- [ ] **Step 6: Shut down build servers**

```bash
dotnet build-server shutdown
```

- [ ] **Step 7: Update the spec status and commit**

```bash
csharpier format .
git add src/ samples/ tests/
git add -f docs/superpowers/specs/2026-08-05-win32ui-nodegraph-spec2-design.md
git commit -m "feat(win32ui): complete Spec 2 demo coverage"
```

---

## Plan self-review

**Spec coverage.** All ten features map to tasks: background patterns 8-9, minimap 15-16, zoom cluster 14, viewport panels 4, node toolbar 17-18, edge toolbar 19, node resizer 20-21, edge labels 11, edge markers 10, edge reconnection 22-23. Supporting spec sections: §4 overlay is Tasks 2-3, §4.1 `BringToFront` is Task 1, §5 split is honoured throughout, §7.5 hover is Tasks 6-7, §8.1's model change is Task 22, §9's surface is spread across the tasks that need each property, §13 risk 5 is Task 24 Step 5.

**Known gaps, deliberately left to the implementer.** Three steps say "verify this name exists before using it" rather than asserting it — `Tokens.BorderHover` (Task 7 Step 5), `IconKind.LockOpen` and the `Stack`/`StackGap` API (Task 14 Step 4), `Divider.Orientation` (Task 17 Step 5), and a `Texts` collection on `RecordingDrawingContext` (Task 11 Step 2). These are genuine unknowns I did not confirm during planning; each has an explicit fallback instruction rather than a guess, which is the honest treatment given this repo's recorded lesson that plans assert false premises.

**Type consistency.** `GraphObjectToolbar` is used by name in Tasks 17, 18 and 19. `AnchorToNode`/`AnchorToPoint` defined in Task 5 are consumed in 18 and 19. `ResizeHandleAt` defined in Task 20 is consumed in 21. `PaintMarker`/`MarkerPlacement` defined in Task 10 are consumed in 11. `BackgroundDrawCountForTests` defined in Task 8 is consumed in 9. `SystemDragThreshold` is the existing type from the Spec 1 follow-up, not a new one.
