# NodeGraph — Spec 1: Canvas Core

**Date:** 2026-08-04
**Branch:** `feat/win32ui-framework`
**Status:** Approved (design review by Fable 5 sub-agent, 2026-08-04)
**Project:** `src/Darkraise.Win32UI`

## 1. Purpose

Add `NodeGraph`, a fully interactive node-graph / workflow editor control to the Win32UI
framework, ported in spirit from [xyflow](https://github.com/xyflow/xyflow) (React Flow /
Svelte Flow). Reference source read during design: `C:\Repositories\Community\xyflow`,
principally the framework-agnostic core in `packages/system/src`.

The end goal is a full workflow-editor application built on this control. A faithful port is
too large for one spec, so the work is decomposed into four. This document specifies **Spec 1
only**.

## 2. Decomposition

| Spec | Scope |
| --- | --- |
| **1 (this doc)** | Core coordinate fix; viewport pan/zoom/fit-view; node and edge model; nodes hosting real child controls; five edge routers; handles with drag-to-connect; selection; node dragging with snap-to-grid; deletion; `View` builder entry point; demo page |
| 2 | Background patterns; minimap; zoom-control cluster; viewport-anchored panels; node toolbar; edge toolbar; node resizer; edge labels; edge markers; edge reconnection |
| 3 | Sub-flows and grouping; z-order and elevate-on-select; connection modes; auto-pan; helper lines; viewport virtualization |
| 4 | `ItemsSource`-style binding layer; Draml markup support; JSON serialization; undo/redo |

The Phase 0 coordinate fix lives inside Spec 1 rather than standing alone, because it cannot
be validated without a consumer driving it.

## 3. Locked requirements

1. Full interactive editor, not a viewer.
2. Nodes host **real Win32UI child controls** — a node can contain a working `TextBox`,
   `ComboBox` or `Button` — built with the `View` fluent builder.
3. The framework coordinate pipeline is **fixed properly** with a shared, transform-aware
   mapper, not worked around locally.
4. A typed owned object model is the core (the `TreeView`/`TreeNode` precedent). The
   binding layer is deferred to Spec 4.
5. Custom node types are **registered template factories**: a type-name string maps to a
   factory that builds the node's content control.
6. Control named `NodeGraph`, code under `src/Darkraise.Win32UI/Controls/NodeGraph/`.

## 4. Framework findings that shape the design

All verified by reading the source, cited `file:line`.

- `Control.GetChildRenderTransform()` (`Controls/Control.cs:1375`) returns a nullable
  `ChildRenderTransform` (`ScaleX`, `ScaleY`, `OffsetX`, `OffsetY`). **No control overrides
  it today** — the scaling path exists but has never had a real consumer. Its doc comment
  names a `Viewbox` that does not exist in the tree.
- `Graphics/VisualTreeRenderer.cs:314` applies that transform in world space when rendering
  children.
- `Core/HitTestEngine.cs:29` **inverts** the transform when finding the control under a point.
- `Core/InputRouter.cs:750` `ToLocal()` walks the same ancestor chain subtracting only `X`/`Y`
  and does **not** invert the transform. Hit-testing and coordinate delivery therefore
  disagree under any scale. This is a real latent bug, not a theoretical one.
- `Controls/Popover.cs:992-1013` maps to screen through `FindHwndAncestor`, accumulating
  ancestor offsets and DPI scale but **no ancestor render scale**, so a dropdown inside a
  scaled container would open in the wrong place. The whole Popover family (`Tooltip`,
  `ContextMenu`, `DropdownMenu`, `HoverCard`, `ComboBox` dropdown) inherits this.
- `Control.SetPositionOnly(int, int)` (`Controls/Control.cs:1409`) updates position with no
  size change and no layout — "used by ScrollViewer for fast repositioning". This makes
  panning layout-free.
- `TextBox` keeps its native EDIT **offscreen as a text-buffer and input engine only**; the
  visible text, selection and caret are D2D-painted. `InlineHost` (`Controls/TextBox.cs:463`)
  is the sole mode that shows the raw native field. Real child controls therefore render
  correctly under a render scale.
- `Graphics/IDrawingContext.cs:332,335` expose `Translate`/`Scale` on the world transform.
- `Graphics/VisualTreeRenderer.cs:363` provides a foreground overlay pass, painted after
  children and after `ClipChildren` is released (the scrollbar-thumb slot).
- `Graphics/FrameScheduler.cs:151` defines `IFrameTickable` for continuous frame ticks.
- `Graphics/Direct2D/D2D1Interfaces.cs:116` exposes `StrokeContainsPoint`, but it requires a
  live D2D factory and is unavailable in headless tests.
- `Control.X/Y/Width/Height` are `int`. `Layout/CanvasLayout.cs` provides absolute
  positioning. `Graphics/IPathBuilder.cs` covers `MoveTo`/`LineTo`/`BezierTo`/`ArcTo`/
  `AddBezier`/`CloseFigure`.
- Large-control precedent: `DataGrid` (1,833 lines), `TreeView` (1,438), `CodeDisplay`
  (1,016 plus ~20 partials), each split into partial files under a sub-namespace folder.

## 5. Coordinate architecture

### 5.1 Rejected: a single global canvas transform

The literal port applies one `ChildRenderTransform(zoom, zoom, panX, panY)` to the canvas and
positions node controls in graph coordinates. Because `Control.X`/`Y` are `int`, node
positions would quantize to whole graph units — roughly 4-pixel drag jitter at 4x zoom,
worsening as you zoom further in. Rejected.

### 5.2 Decided: transform at the node boundary

- **Graph space** is `float`; one graph unit equals one logical pixel at zoom 1. The model is
  authoritative and `Control.X/Y/Width/Height` are derived render artifacts. **Control
  integers are never read back into the model.** This one-way flow is the precision invariant
  that eliminates drag jitter.
- The canvas computes each node's screen rectangle in float and **rounds once**, at the final
  pixel, when setting the hosted control's bounds.
- Each `GraphNodeHost` applies `ChildRenderTransform(zoom, zoom, 0, 0)` to **its own**
  children. Node content is measured and arranged at logical size and rendered scaled — the
  `Viewbox` semantics `ChildRenderTransform` was written for.
- The canvas itself carries **no** transform, so canvas hit-testing, wheel routing and
  Popover anchoring on canvas chrome stay plain arithmetic. Only node interiors need
  inversion, which narrows the Phase 0 blast radius.
- **Edges are not controls.** They are painted by the canvas beneath the node children.

### 5.3 Pan and zoom are both layout-free

**Pan**, the hottest interaction: recompute each visible host's screen position in float,
round, `SetPositionOnly`, invalidate. No measure, no arrange. The per-frame cost is the
repaint, identical to what a global transform would cost. A hybrid canvas-level pan offset was
considered and **rejected** — it buys nothing and reintroduces a canvas transform that
popover, tooltip and marquee code would then have to invert.

**Zoom**: screen rectangles change in both position and size. `GraphNodeHost` overrides
arrange so its children are always arranged into `(0, 0, logicalW, logicalH)` while the host's
own integer bounds are the rounded screen rectangle. Content is measured once at logical size,
so zoom never touches text layout, DWrite measurement caches or child arrangement.

### 5.4 Precision and fidelity guarantees

- Node placement error is at most 0.5 device pixels — a single rounding.
- Edges, connection line, marquee and handles are painted by the canvas in float with **no**
  rounding. The sub-pixel mismatch at a node border is absorbed by the host's `ClipChildren`.
- DWrite text under a fractional D2D scale renders with grayscale antialiasing and is slightly
  soft. This matches what browsers do when zooming and is accepted. `ZoomIn()`/`ZoomOut()`
  step a preset ladder (0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4) so the common case is crisp.
- Focus rings (`Graphics/FocusRing.cs`) and the caret are paint-time recipes rendered inside
  the transform, so they scale correctly with no extra work.

### 5.5 Documented limitations

- Node content must not set `TextBox.InlineHost = true`; a raw native EDIT cannot be scaled.
- IME candidate-window placement inside scaled nodes is not corrected in Spec 1.

## 6. Phase 0 — the shared coordinate fix

New internal static class `Core/CoordinateMapper.cs`:

```csharp
internal static class CoordinateMapper
{
    internal static (float X, float Y) ToWindow(Control control, float localX, float localY);
    internal static (float X, float Y) FromWindow(Control control, float windowX, float windowY);
    internal static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) ToHwndClient(Control control);
}
```

It walks the parent chain applying `X`/`Y` offsets and each ancestor's
`ChildRenderTransform`, forward or inverted, in float throughout.

| Call site | Change |
| --- | --- |
| `InputRouter.ToLocal` (`Core/InputRouter.cs:750`) | Body replaced with `CoordinateMapper.FromWindow`, truncated to `int` at delivery. Fixes down, up, move, double-click and hover delivery (`:147`, `:231`, `:274`, `:292`) |
| `HitTestEngine` (`Core/HitTestEngine.cs:23-77`) | Walk in float. Integer arithmetic in float is exact, so behaviour is bit-identical at identity transform. Removes the integer-division error at `:32-34` |
| `Popover.FindHwndAncestor` and `GetTriggerScreenRect` (`Controls/Popover.cs:992-1013,1037`) | Route through `ToHwndClient`; scale the anchor rectangle by the accumulated scale. The whole Popover family inherits the fix |

**Sites verified as needing no change:** focus ring and caret (paint-time, already inside the
transform); `WheelRouter` / `HandleRetainedMouseWheel` (`Controls/Window.cs:1822-1862`), whose
targets come from the corrected `HitTestEngine` and whose args carry window coordinates that
`NodeGraph` maps itself; DPI handling, which `Window.ToLogical` (`Controls/Window.cs:1828`)
normalises at the HWND boundary before any of this.

Blast radius: three files edited, one added.

**Phase 0 lands as its own commit, with the full suite green, before any NodeGraph code.**

## 7. Graph model

Type names are `GraphNode`, `GraphEdge`, `GraphHandle`, `GraphViewport`, `GraphPoint` — the
`NodeGraphNode` stutter is rejected. Unprefixed companion types match the existing
`DataGridColumn` and `CascadeNode` precedent. The internal hosting control is `GraphNodeHost`.

Graph coordinates are **`float`**. The entire graphics stack is float (`IPathBuilder`,
`IDrawingContext`, `RectangleF`, `CanvasLayout.CanvasPosition`) and Direct2D is float. Float
precision at coordinates up to a million is about 0.06 pixels, well beyond any plausible
graph. Double would force casts at every draw call for no benefit.

**`GraphNode`** (mutable class): `Id` (init, auto-GUID when omitted, unique per graph), `Type`
(init, default `"default"`), `X`, `Y`, `SetPosition(float, float)` for atomic moves,
`Width`/`Height` (nullable graph units; null means auto-size from content measure), `Label`,
`Tag`, `Selected`, `Draggable`/`Selectable`/`Connectable`/`Deletable` (all default true),
`Visible`, `Handles`, and read-only `MeasuredWidth`/`MeasuredHeight`. `Selected` is read-only
to consumers — see section 18 — and `Handles` is a `GraphHandleCollection`, not a bare list.

**`GraphEdge`** (mutable class): `Id`, `SourceId`, `TargetId`, `SourceHandleId`,
`TargetHandleId`, `Routing` (enum, default `Bezier`), `CustomRouter` (wins when set),
`Selected` (read-only to consumers, as on `GraphNode`), `Deletable`, `Animated`, `Stroke`,
`StrokeWidth` (default 2).

**`GraphHandle`** (class): `Id`, `Kind` (Source or Target), `Side` (Left, Top, Right, Bottom),
`Alignment` (0 to 1 along the side, default 0.5), `Offset`, `Connectable`.

**`GraphViewport`**: `readonly record struct (float X, float Y, float Zoom)`, where
`screen = graph * zoom + offset` — xyflow's `[tx, ty, k]`.

**`GraphConnection`**: `readonly record struct (string SourceId, string? SourceHandleId,
string TargetId, string? TargetHandleId)` — the proposed link passed to validation and to
`ConnectionCreating` before any `GraphEdge` exists. This is xyflow's `Connection` type.

**`GraphPoint`**: `readonly record struct (float X, float Y)`. An edge whose `SourceId` or
`TargetId` does not resolve to a present node is skipped at render and hit-test time — not an
error, so population order is free; removing a node still removes its incident edges.

**`FitViewOptions`**: `Padding` (a fraction of the viewport, default 0.1); the resulting zoom
is clamped to `MinZoom` and `MaxZoom`.

**`NodeGraph` properties** beyond the collections: `Viewport`, `MinZoom` (0.25), `MaxZoom` (4),
`SnapToGrid` (false), `SnapGrid` (15 by 15), `ConnectionLineRouting` (default `Bezier`),
`IsValidConnection`, `FitViewOnLoad` (false). The two zoom bounds are validated and are also
settable together through `SetZoomRange(min, max)` — see section 18.

**Collections**: `GraphNodeCollection` and `GraphEdgeCollection` derive from `Collection<T>`,
enforce id uniqueness, expose `this[string id]`, wire the owner back-reference, and **removing
a node removes its incident edges** (xyflow semantics). `GraphHandleCollection` derives from
`Collection<T>` too, and exists only to notify its node so cached edge geometry cannot outlive
the handles it was routed between.

**Change notification** uses `TreeNode`-style owner callbacks
(`_owner?.OnNodeChanged(node, change)`), not `INotifyPropertyChanged`. In retained mode
consumers hold direct references to the content controls they built; the Spec 4 binding layer
adapts at the collection-callback seam.

**Public events**, kept deliberately small: `SelectionChanged`, `ConnectionCreating`
(cancelable), `ConnectionCreated`, `NodeDragCompleted` (carries old and new positions, as undo
preparation for Spec 4, and covers keyboard nudges as well as pointer drags), `Deleting`
(cancelable), `Deleted`. `SelectionChanged` is raised once per user-level operation: a delete
that cascades through several edges coalesces into a single notification.

## 8. Node type registry

```csharp
void RegisterNodeType(
    string type,
    Func<GraphNode, Control> contentFactory,
    IReadOnlyList<GraphHandle>? defaultHandles = null);
```

Registration is per-graph-instance and mirrored on the builder. The factory builds content
with the `View` fluent API and returns the root control.

**Lifecycle:** content is created once, lazily, when a node is materialised (present in the
collection *and* the graph attached to a window), and disposed when the node is removed or the
graph is disposed. There is **no rebuild machinery** — `Type` is init-only and data updates
happen through references the consumer already holds, which is the point of an owned retained
model. Re-templating is YAGNI until a concrete consumer needs it.

Default handles from the registration are applied when `node.Handles` is empty at
materialisation.

**Built-ins**, registered automatically: `"default"` (label card, target handle left, source
handle right), `"input"` (source only), `"output"` (target only) — xyflow's horizontal default
orientation.

**Chrome versus content:** selection border, background, corner radius and handles are drawn
by `GraphNodeHost` through the `BoxStyle` pipeline, which gives themed transitions for free.
Templates own only the interior. A template must leave grab-able chrome such as padding or a
header; a template that fills the node edge to edge with interactive controls is not draggable
by design, and this contract is documented.

## 9. Handles and connection

Handles are **not controls**. They are painted by `GraphNodeHost` itself as circles of 4 graph
units radius, centred on the node border, scaled by zoom (the host paints in its own
coordinate space — the child render transform does not apply to it — so handle geometry
multiplies by zoom explicitly). Handles may draw outside the host's bounds; a control's own
painting is not clipped to its bounds, the same mechanism the focus-ring halo uses
(`Graphics/FocusRing.cs:33`). The host's bounds remain exactly the node's rounded screen
rectangle — there is no bounds inflation. Hit geometry: a press within 6 graph units (scaled by
zoom) of a handle centre is a handle press. Presses on the in-bounds part reach the host;
presses on the overhang fall through to the canvas, which runs the same handle-proximity test
the connection state machine uses for snapping. Both paths enter the same state machine.

Handle positions resolve from side, alignment fraction and offset against the node's measured
or explicit rectangle. Content controls never define handle positions in Spec 1. Multiple
inputs space themselves via `Alignment`.

**State machine** (port of `XYHandle.onPointerDown`,
`packages/system/src/xyhandle/XYHandle.ts:26-249`):

1. **Idle** → **PressedOnHandle** on mouse-down inside a handle's hit circle; capture goes to
   the `NodeGraph` itself.
2. → **Connecting** once movement exceeds 1 pixel (xyflow's `connectionDragThreshold`).
3. Per move: map the pointer to graph space, find the closest connectable counter-handle
   within a **connection radius of 20 graph units** (xyflow's default), snap the line end to
   it, evaluate validity.
4. On mouse-up with a valid snapped target: raise the cancelable `ConnectionCreating`, then
   **add the `GraphEdge` automatically** and raise `ConnectionCreated`. This differs from
   xyflow, where `onConnect` requires the consumer to add the edge; the owned model adds it
   itself.
5. Escape, or release on an invalid target, cancels.

**Validation** is strict-mode only in Spec 1 (source connects to target; connection modes are
Spec 3). Kind mismatches and same-node self-loops are rejected structurally, then the user
hook `Func<GraphConnection, bool>? IsValidConnection` runs, alongside per-handle and per-node
`Connectable`.

**Connection line** paints in the canvas overlay pass using `ConnectionLineRouting` (default
Bezier), tinted with the `Primary` token when the hovered snap target is valid and
`Destructive` when invalid.

## 10. Edge routing

All five xyflow routers are ported: bezier
(`packages/system/src/utils/edges/bezier-edge.ts:121`), smooth-step and step (step is
smooth-step with `borderRadius: 0`, `smoothstep-edge.ts:65+`), straight (`straight-edge.ts`),
and simple-bezier, whose `getSimpleBezierPath` lives in the React layer
(`packages/react/src/components/Edges/SimpleBezierEdge.tsx`). These are pure coordinate maths
and the ports are mechanical.

Output is **not** an SVG string. Each router returns an `EdgePath` — a segment list plus the
label anchor point that xyflow returns as `labelX`/`labelY` — which is written into an
`IPathBuilder`. `MoveTo`, `LineTo`, `BezierTo` and `ArcTo` cover all five routers.

`EdgePath` is an ordered list of segment records (`MoveTo`, `LineTo`, `CubicTo`, `ArcTo`) plus
a `GraphPoint LabelAnchor` — replayable into both an `IPathBuilder` and the flattened
hit-test polyline from one source.

**Extensibility:** `IEdgeRouter { EdgePath Route(in EdgeRouteContext context); }`, where
`EdgeRouteContext` carries source and target points, sides, and options (curvature 0.25,
border radius 5, offset 20 — xyflow's defaults). Built-ins implement the same interface, and
`GraphEdge.CustomRouter` overrides the enum.

**Hit-testing deliberately avoids Direct2D.** `StrokeContainsPoint` exists
(`Graphics/Direct2D/D2D1Interfaces.cs:116`) but requires a live D2D factory and is dead in
headless tests. Instead each edge caches a **flattened polyline in graph space** (béziers at
roughly 24 segments) and is hit via distance-to-segment with tolerance
`max(StrokeWidth, 12 / zoom) / 2` plus slop. This is the managed equivalent of xyflow's
invisible fat interaction path: deterministic, testable, and fast well beyond 10,000 edges.
Edge picking runs in `NodeGraph`'s own mouse-down handling when the hit target is the canvas.

## 11. Interaction

One state machine owned by `NodeGraph` orchestrates every drag; hosts forward their
mouse-downs to it. Capture always goes to the `NodeGraph`, so subsequent moves and ups arrive
with correctly mapped coordinates.

**Mouse-down precedence**, highest first:

1. Deepest interactive child control inside node content — routed normally, no drag. This is
   automatic: `HitTestEngine` returns the deepest hit and `GraphNodeHost` starts a drag only
   when it is itself the target.
2. Handle hit on a host (within the 6-graph-unit hit radius) → connection state machine.
3. Host chrome → click-select, then node drag once the pointer leaves the click-tolerance
   rectangle `SM_CXDRAG` by `SM_CYDRAG` centred on the press point (so half of each metric per
   axis, typically 2 logical units). Below that, release counts as a click. Selection happens on
   the way down regardless; only the drag waits.
4. Edge polyline hit, when the canvas is the target → edge select.
5. Blank canvas: plain left-drag **pans**, Shift plus left-drag draws a **marquee**, and a
   plain click with no movement clears the selection.

Middle-button drag pans from node chrome, edges and blank canvas. It does not pan from over an
interactive child control inside a node: input routing is single-target with no preview or
tunneling, so the child receives the press. Documented limitation.

**Zoom:** a plain wheel zooms about the cursor (xyflow's default), consumed by returning true
from `OnMouseWheel` — except at `MinZoom` and `MaxZoom`, where the notch changes nothing and is
reported unconsumed so it bubbles (section 18). Wheel args bubble innermost-first
(`Controls/MouseWheelEventArgs.cs:13-21`), so `NodeGraph` wins over an enclosing
`ScrollViewer`. Ctrl plus wheel also zooms, which is exactly what Windows precision touchpads
emit for a pinch, so pinch works with no extra code. Range is 0.25 to 4; buttons step the
preset ladder.

**Node drag:** dragging a selected node moves the whole selection. Positions accumulate in
float from device deltas divided by zoom. Snap-to-grid (default 15 by 15, xyflow's default)
snaps with a common multi-drag offset, a port of `calculateSnapOffset`
(`packages/system/src/xydrag/XYDrag.ts:148-155`). Escape cancels and restores.

**Selection:** click selects and Ctrl toggles membership. The marquee selects **intersecting**
nodes rather than fully-contained ones — this is a deliberate departure from xyflow's default,
matching the friendlier Figma and Blender behaviour — plus edges whose endpoints both end up
selected. Edge marquee membership is evaluated once, on marquee completion.

**Keyboard**, with `NodeGraph` focusable **and holding focus itself**: Delete and Backspace
delete the selection respecting `Deletable` and raising the cancelable `Deleting`, first
cancelling any drag, connection or marquee in flight. Arrows nudge the selection by 1 graph
unit, or by 10 with Shift; when `SnapToGrid` is on, an arrow moves exactly one grid cell and
Shift has no further effect. Ctrl+A selects all; Escape cancels an active drag, marquee or
connection, otherwise clears the selection. Keys reaching the canvas by bubbling out of a
control hosted inside a node are ignored — section 18.

`FitView()` is public and `FitViewOnLoad` (default false) is a property. Viewport changes are
instant; animated viewport transitions are cut from Spec 1.

## 12. Rendering and theming

**Paint order:**

1. Canvas background — `SurfaceSunken`.
2. Edge layer in the canvas `OnPaint`, under a `ctx.Translate`/`Scale` viewport transform:
   unselected edges first, then selected on top.
3. Node hosts as ordinary visual-tree children, in insertion order. Elevate-on-select is
   Spec 3.
4. Foreground overlay pass (`VisualTreeRenderer.cs:363`): connection line, then marquee.

**Tokens** from `Theming/ThemeTokens.cs`: edges rest on `Border`, hover `BorderHover`, select
`Primary.Base` with width stepping from 2 to 2.5. Node chrome uses `SurfaceRaised` with
`Border`, `BorderHover` on hover, and a `Primary.Base` border when selected, all through the
`BoxStyle` pipeline so transitions are free. Handles fill `SurfaceRaised` with a `Border`
stroke, switching to `Primary.Base` when hovered or highlighted as connectable; a handle that
cannot be connected — because either it or its node has `Connectable` false — is not painted at
all, so what is visible always matches what hit-testing will return. The marquee
uses `SelectionFill` with a 1 pixel `Primary.Base` border, and an invalid connection uses
`Destructive`. No hardcoded colours.

**Edge geometry is retained, cached in graph space.** What is cached per edge is the resolved
`EdgePath` and its flattened polyline, not an `IPathBuilder` — the builder is created and
replayed at paint time, so no device resource is held between frames. Both caches are rebuilt
only when endpoints, handles or routing change, and **never on pan or zoom**, because the
viewport is applied as a context transform at paint time. Stroke width scales with zoom, which
is correct since everything zooms together.
`Animated` edges tick a dash offset through `IFrameTickable` (`Graphics/FrameScheduler.cs:151`),
active only while at least one animated edge exists.

**Clipping:** `NodeGraph` sets `ClipChildren` on itself so node hosts never paint outside the
canvas, and explicitly sets a clip to its own bounds around the edge-layer and overlay
painting (the renderer does not clip a control's own `OnPaint`). Each `GraphNodeHost` sets
`ClipChildren`, which is what absorbs the sub-pixel rounding mismatch of section 5.4.

## 13. File layout

Under `src/Darkraise.Win32UI/Controls/NodeGraph/`, following the `DataGrid.*` and
`CodeDisplay.*` partial convention:

| File | Purpose |
| --- | --- |
| `NodeGraph.cs` | Control shell: properties, collection wiring, lifecycle, paint orchestration |
| `NodeGraph.Viewport.cs` | Pan and zoom state, wheel handling, `SetViewport`/`FitView`, screen-graph converters |
| `NodeGraph.Interaction.cs` | Pointer state machine: pan, click, marquee and edge-pick arbitration, capture |
| `NodeGraph.NodeDrag.cs` | Node drag, multi-drag, snap offset, Escape cancel |
| `NodeGraph.Connection.cs` | Drag-to-connect state machine, closest-handle snap, validation |
| `NodeGraph.Selection.cs` | Selection set operations, marquee maths |
| `NodeGraph.Keyboard.cs` | Delete, nudge, Ctrl+A, Escape |
| `NodeGraph.EdgeRendering.cs` | Edge layer paint, retained geometry and polyline caches, edge hit-test |
| `GraphNode.cs`, `GraphEdge.cs`, `GraphHandle.cs` | Model classes |
| `HandleKind.cs`, `HandleSide.cs`, `GraphEdgeRouting.cs` | Enums, one per file per repo convention (`DockEdge.cs`, `CursorType.cs`) |
| `GraphNodeCollection.cs`, `GraphEdgeCollection.cs` | Owned collections: id uniqueness, cascade edge removal |
| `GraphHandleCollection.cs` | A node's handles; notifies the node so edge-geometry caches are evicted on mutation |
| `GraphPoint.cs`, `GraphViewport.cs`, `GraphConnection.cs` | Structs plus `FitViewOptions` |
| `GraphNodeHost.cs` | Internal host: chrome `BoxStyle`, child render transform, logical-size arrange, handle paint and proximity hit-test |
| `NodeTypeRegistry.cs` | Registration table and built-in default/input/output templates |
| `IEdgeRouter.cs` | Router interface, `EdgeRouteContext`, `EdgePath` |
| `BezierEdgeRouter.cs`, `SmoothStepEdgeRouter.cs`, `StraightEdgeRouter.cs` | The five routers; step shares with smooth-step, simple-bezier with bezier |
| `NodeGraphEvents.cs` | Event-args records |

Plus `Core/CoordinateMapper.cs` (Phase 0), `Builder/NodeGraphBuilder.cs` with a
`View.NodeGraph(...)` factory added to `Builder/View.cs`, and a demo page under
`samples/Darkraise.Win32UIDemo/Demos/`.

## 14. Testing strategy

Headless-first in `tests/Darkraise.Tests/Win32UI/`, matching the existing idiom — the suite
exercises controls without a message loop and uses seams such as
`CursorWindowPositionForTests` (`Core/InputRouter.cs:175`). Approximately 300 to 325 tests:

| Area | Tests |
| --- | --- |
| Phase 0 mapper and input regressions | ~25 |
| Model and collections | ~40 |
| Viewport maths: round-trips, fit-view, clamping, zoom-about-point | ~35 |
| Edge routers, against xyflow's expected geometries | ~50 |
| Interaction, drag, snap, selection via simulated router events | ~70 |
| Connection state machine and validation | ~35 |
| Registry and host lifecycle, including logical arrange under zoom | ~30 |
| Rendering: paint order and geometry-cache invalidation, via the recording-context pattern used by the Chart and BoxModel render tests | ~25 |
| Builder parity, following `BuilderParitySweepTests` | ~15 |

The Phase 0 regression set specifically covers identity invariance across nested containers,
`ToWindow` composed with `FromWindow` round-tripping under a synthetic scaling container,
hit-test and delivery agreement (the actual latent bug: a control under a 2x container,
clicked at its centre, must receive local coordinates inside itself), Popover anchor rectangles
under a scaled ancestor, wheel-target correctness under scale, and `ClaimsHitTestPoint`
continuing to be honoured under a transform.

Nothing in Spec 1 requires a live-HWND harness. Visual confirmation happens in the demo page.

## 15. Risks

1. **Phase 0 regressions.** The input path underpins all ~9,300 existing tests. Mitigated by a
   float-walk that is bit-identical at identity transform, a full-suite run, and landing
   Phase 0 as its own commit before any NodeGraph code.
2. **Drag and child-control arbitration feels wrong** when a template fills the node with
   interactive controls. Mitigated by built-in templates that guarantee a grab area,
   middle-drag always panning, a documented template contract, and a drag threshold that
   prevents click-jiggle.
3. **Scaled-content edge cases** — a popover from a node's `ComboBox` at 2x, IME placement,
   `InlineHost`. Mitigated by the Phase 0 popover fix and a demo test matrix at 0.5, 1, 2 and
   4 zoom. IME and `InlineHost` are documented limitations.
4. **Performance at scale**, since every pan frame is a full repaint and each node is a real
   control tree. Mitigated by `SetPositionOnly` panning, graph-space retained edge geometry,
   and no per-frame allocation. Explicit Spec 1 target: **200 nodes and 300 edges at 60fps**.
   Virtualization is already Spec 3.
5. **Fractional-zoom text softness.** Mitigated by the preset zoom ladder; accepted as the
   industry norm.
6. **Scope.** Spec 1 is large but coherent, and the four-spec split already removed the
   deferrable surface, so no further features are cut. Instead the work lands in four
   milestones: **(A)** Phase 0 alone; **(B)** model, viewport, node hosting, pan, zoom and
   fit-view; **(C1)** edge rendering, edge/marquee/click selection, node drag with snap,
   deletion and keyboard — a fully demoable static-graph editor with no connection machinery;
   **(C2)** handles, drag-to-connect, validation, connection line, builder and demo page. C1
   gives the connection state machine a stable selection, drag and capture substrate to land
   on, and every milestone stays independently green and demoable.

## 16. Explicitly cut from Spec 1

Native `WM_GESTURE` and `WM_TOUCH` pinch, since Ctrl plus wheel already covers precision
touchpads. Visible grid pattern, since snapping works invisibly and visuals are Spec 2's
background patterns. Auto-pan near the viewport edge during drag or connect, so the `XYHandle`
autopan block is not ported now (Spec 3). Pan-on-scroll mode. Configurable drag threshold,
connection radius and modifier keys, which stay constants. xyflow's `nodeOrigin`, since nodes
are always top-left anchored. `nodeExtent` and `translateExtent` clamping, leaving an infinite
canvas until Spec 3 sub-flows. Animated viewport transitions. Node content re-templating.

Kept despite scrutiny: `Animated` edges, which ride existing dash and `FrameScheduler`
infrastructure, are opt-in, and are part of xyflow's identity; and simple-bezier, a roughly
15-line router whose removal would break the five-router set for no meaningful saving.

## 17. Deferred during implementation

Two behaviours this document specified were not built, and are deferred to Spec 2 by explicit
ruling at the final whole-branch review rather than by omission.

**`Animated` edge dashes.** The `GraphEdge.Animated` flag ships, but nothing ticks it — there is
no `IFrameTickable` registration and no dash painting. The property's documentation states
plainly that the flag is not yet honoured, so the API does not lie about itself. Section 16
argued for keeping `Animated` because it rides existing infrastructure; that remains true and
the work is small, but it is visual polish and belongs with Spec 2's other add-ons.

**Hover states — closed.** Section 12 called for `BorderHover` on nodes and edges and a `Primary`
highlight on hovered or connectable handles. Spec 2's first milestone closed this: hover tracking
now drives `BorderHover` on the hovered node and edge, and a `Primary.Base` fill on the hovered
handle. `Animated` edge dashes remain the only deferral still open from this section.

## 18. Post-review corrections

A full read of the shipped control after Spec 1 closed found ten defects. All ten are fixed on
the branch with regression tests; the notes below record what changed and, where this document
described something the code did not do, which side moved.

**Selection could be forged from outside.** `GraphNode.Selected` and `GraphEdge.Selected` had
public setters, so the natural way to preselect a node while building a graph — assigning the
flag — painted nothing, left `SelectedNodes` empty, and created a phantom that `ClearSelection`
could never reach (it returns early on an empty list) and `DeleteSelection` ignored. Both
setters are now `internal`, making `SelectNode`/`SelectEdge`/`ClearSelection`/`SelectAll` the
only way in. Section 7's own note about `Selectable` being an unwatched mutable flag is the
same hazard one property over, and stands.

**A transposed zoom range turned the next pan into an exception.** Every viewport change clamps
through `Math.Clamp(zoom, MinZoom, MaxZoom)`, which throws on an inverted range, and a zero
minimum would have made `ScreenToGraph` divide by zero. Neither bound was validated. Both now
route through a new public `SetZoomRange(min, max)` that rejects a non-positive minimum and an
inverted pair, and re-clamps the live viewport when the range narrows. `NodeGraphBuilder.ZoomRange`
uses it.

**Canvas key commands fired for keys bubbling out of node content.** `InputRouter` walks
`Parent` from the focused control, and neither `Button` nor `CheckBox` consumes Delete or the
arrows — so pressing Delete while a button inside a node had focus deleted that node.
`TextBox` hid the problem in the demo, because its native EDIT keeps those keys and forwards
only Escape. `OnKeyDown` now acts only when `InputRouter.FocusedControl` is the canvas itself.

**Edges were painted as chords, not curves.** Section 10 specified an `EdgePath` "written into
an `IPathBuilder`", and section 12 specified retained per-edge geometry. The implementation had
instead stroked the flattened hit-test polyline with a run of `DrawLine` calls, so every
smooth-step fillet reached the screen as a straight cut and every bezier as 24 chords. Painting
now replays the `EdgePath` into an `IPathBuilder` and issues one `StrokePath` per edge, which
also gives the corners a real join. Fillets are emitted as quarter-circle Béziers rather than
through `IPathBuilder.ArcTo`: `EdgeSegment` stores an arc as an endpoint plus a radius, so the
tangent corner is recovered from the direction the path arrives in, and the standard circular
constant costs about 0.02% of the radius against the bounding-rect-and-angles form. `Flatten`
survives for hit-testing only and now subdivides arcs too, so the grab area follows the stroke.
The code moved to meet the specification here; section 12's claim that an `IPathBuilder` is
what gets *cached* moved the other way, to match the `EdgePath` the control actually retains.

**Deleting one node raised `SelectionChanged` repeatedly.** Removal cascades through the
incident edges, and each of those removals pruned the selection on its own, re-styling every
host each time. `OnNodeRemoved` and `DeleteSelection` now bracket the cascade so one user-level
operation raises one notification.

**Keyboard nudges were invisible to undo.** `Nudge` moved nodes without raising
`NodeDragCompleted`, whose stated purpose is undo preparation, so an undo stack built on that
event lost every arrow-key move. It now reports before and after positions like a pointer drag.

**Handles were painted on nodes that could not be connected.** `HandleAt` and `FindSnapTarget`
both skip a handle whose own `Connectable` is false or whose node's is, but the host painted
every handle unconditionally — offering targets the user could see and never grab. Painting now
applies the same two tests.

**`DeleteSelection` cancelled a drag and a connection but not a marquee.** The third gesture now
goes with the other two, for the same reason: its eventual release would otherwise commit a
rectangle swept over nodes the call had already removed.

**Mutating a node's handles left stale edge geometry.** An edge with no explicit
`SourceHandleId` resolves to the node's *first* source handle, so inserting one ahead of it
moves where the edge starts — but nothing evicted the cache, because `Handles` was a bare list.
It is now `GraphHandleCollection`, which notifies its node on every mutation. This is what makes
section 12's "rebuilt when endpoints, handles or routing change" true rather than aspirational.

**The wheel was swallowed at the zoom limits.** `OnMouseWheel` returned true for any non-zero
delta, so a canvas parked in a scrolling page trapped the wheel for good once the user reached
`MinZoom` or `MaxZoom`. A notch that leaves the viewport untouched is now reported unconsumed.

Also removed: `GraphNode.EffectiveWidthForTests`, which duplicated an already-`internal`
member, and `NodeGraph.OnNodeInvalidated`, which nothing called.

### Divergence closed afterwards

**The drag threshold, built.** Section 11's mouse-down precedence had always specified a drag
arming only past `SM_CXDRAG`, and nothing implemented it: a press on node chrome armed the drag
immediately, so any jitter during a click moved the node by a pixel or so. `EndNodeDrag`'s
start-versus-end comparison kept that out of the undo stream, which is why it read as harmless,
but the node still visibly shifted under a click.

Now built, and section 11 above is restored to describing it. The `PressPending` state the
`InteractionMode` enum had reserved from the start is finally the one wired: a press selects the
node, records the press point and captures, and only a move outside the tolerance rectangle
promotes it to a real drag.

Three details worth keeping:

- **The threshold is a rectangle centred on the press point**, `SM_CXDRAG` wide by `SM_CYDRAG`
  tall, so the usable per-axis tolerance is *half* each metric — the same reading WinForms'
  `SystemInformation.DragSize` gets. `Core/SystemDragThreshold.cs` does that halving once.
- **It is read at 96 DPI**, via `GetSystemMetricsForDpi`, because controls receive mouse
  coordinates that `Window.ToLogical` has already converted, and a logical unit *is* a 96-DPI
  pixel. Plain `GetSystemMetrics` would answer in whatever space the process's DPI-awareness
  context resolves to, which is not the one the comparison happens in.
- **Promotion measures from the press point, not the crossing point**, so the grab point stays
  under the cursor and the node covers the whole distance the pointer did. The catch-up move is
  applied on the same message that crosses, so the node never lags a frame behind.

The blank-canvas click that clears the selection now shares this tolerance instead of its own
hardcoded 2, which is the same number on default settings and the right one otherwise.

`TreeView.DragDrop` and `Controls/Tabs/Input/TabDragController` each carried their own private
`const int DragThreshold = 4` — unhalved and DPI-blind, so roughly double the real tolerance —
and both now go through `SystemDragThreshold.Exceeds` as well. That is a deliberate sensitivity
change: a 3-pixel move used to sit inside their slop and now correctly starts a drag, which is
what the system metric says it is. The one test that pinned the old boundary moved to a 1-pixel
move, since the threshold is now a user-configurable system value and only its floor of 1 is
guaranteed — pinning an exact boundary would make the suite depend on the host machine's mouse
settings.

The comparison itself lives in one place, `SystemDragThreshold.Exceeds`. NodeGraph passes its own
bounds through the same predicate so a test can pin the threshold per instance without the
comparison drifting from the two callers that use the system value.
