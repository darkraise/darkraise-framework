# Win32UI NodeGraph Spec 3 — Diagramming

**Date:** 2026-08-25
**Status:** Implemented and merged to master through plans `2026-08-25-win32ui-nodegraph-spec3a-shapes-edges.md` and `2026-08-25-win32ui-nodegraph-spec3b-interaction-annotations.md` (status line corrected 2026-10-13; it previously read "Awaiting owner review")
**Scope:** Shape nodes (basic, UML structural, BPMN), edge styles / markers / waypoints, perimeter-attached edges, marquee-by-default interaction with alternative pans, snap and alignment guides, auto-pan, z-order, annotation gestures, inline label editing. Builds on Spec 1 (canvas core) and Spec 2 (chrome, edge enrichment, resizing).

## 1. Purpose

`NodeGraph` today is a node-and-edge canvas whose nodes are host-supplied content controls. That is the right foundation for an application's own node cards (the script editor's `ScriptNodeCard`), but it cannot draw a flowchart, a UML class diagram or a BPMN process from the public API, and its interaction defaults are those of a flow editor (drag to pan, Shift for marquee) rather than a diagramming tool (drag to select, modifier to pan).

Spec 3 makes it a diagramming canvas in the draw.io / excalidraw sense without disturbing the existing custom-content path: shapes are one more built-in node type, edge styling is additive on `GraphEdge`, and the interaction default is a property with the current behaviour still selectable.

## 2. Locked decisions

Settled with the owner on 2026-08-25.

1. **Shape sets:** basic flowchart, UML structural, BPMN. UML behavioural and ER are out.
2. **Drag on empty canvas = marquee.** Pan via Space + drag, middle button, Ctrl + drag, or right-button drag. A right press-and-release without movement still opens the context menu.
3. **Fold in from the old Spec 3 list:** snap-to-grid on resize + alignment helper lines, auto-pan while dragging near the viewport edge, z-order. Sub-flows and viewport virtualization stay deferred.
4. **Two plans from one spec:** 3a shapes + edges (M1–M3), 3b interaction + annotations + editing (M4–M5).

## 3. Framework findings that shape the design

Every claim here was read out of the code on 2026-08-25.

- **Snap already exists for node drag and keyboard nudge.** `SnapToGrid` and `SnapGrid` drive `NodeGraph.NodeDrag.cs:148` and `NodeGraph.Keyboard.cs:124`. New work is resize snapping and the guide lines only.
- **The right button raises the context menu on press** (`NodeGraph.Interaction.cs:108`). Right-drag pan must move that to release-without-movement — a behaviour change every consumer sees.
- **Attachment moves children with the parent but never resizes them** (`GraphNode.cs:87`). A BPMN pool cannot restack its lanes on resize with the existing model.
- **Hit-testing walks `Children` in reverse** (`NodeGraph.Hover.cs:97`) and hosts paint in child order. Z-order must physically reorder `GraphNodeHost` children; a sort key alone changes nothing.
- **Annotations are painted before hosts** (`NodeGraph.EdgeRendering.cs:469`) and carry only `Selectable` / `Deletable`. Moving or resizing one needs new flags and new gestures.
- **`GraphHandle` has four sides and an `Alignment`/`Offset`**; there is no notion of a floating endpoint. `EdgeRouteContext` takes a `HandleSide` per end, which the perimeter attachment must derive.
- **Markers are `None`, `Arrow` (open chevron), `ArrowClosed` (filled triangle)** (`NodeGraph.EdgeDecoration.cs:96`). Dashes exist on `IDrawingContext` (`DrawLine`/`StrokePath` overloads taking `DashStyle`) but `GraphEdge` has no dash property.
- **Routers:** `Bezier`, `SimpleBezier`, `Straight`, `Step`, `SmoothStep`; `IEdgeRouter.Route(in EdgeRouteContext)` returns an `EdgePath` of move/line/cubic/arc segments. Nothing carries waypoints.
- **`IDrawingContext` has `FillPath`/`StrokePath` over `IPathBuilder`, ellipses, rounded rects, clip paths and text measurement** — everything a shape painter needs.
- **`NodeGraph.Json` is at `JsonSchemaVersion = 2`.** New fields bump it to 3 with read-forward.
- **`GraphNode.Label` and `NodeLabelChanged` exist**, as does `GraphEdge.Label`. Inline editing has a model to commit into.
- **Theming:** the DRUI020 analyzer forbids literal colours in controls; every default must come from theme tokens.

## 4. Shape nodes

### 4.1 Model

Two properties on `GraphNode`, consumed only by the built-in node type `"shape"`; custom-content types ignore them and JSON writes them only when set.

```csharp
public GraphShape? Shape { get; set; }        // null on custom-content nodes
public GraphNodeStyle Style { get; }          // always present; every field nullable
```

`GraphNodeStyle` fields: `Fill`, `Stroke`, `StrokeWidth`, `Dash` (`GraphDash`), `CornerRadius`, `TextColor`, `FontSize`, `LabelPlacement` (`Inside | Below | Above`). A null field resolves to the theme: `Fill → Surface2`, `Stroke → Border`, `TextColor → Foreground`, `FontSize → FontSizeBody`, `StrokeWidth → 1.5`. Changing any field invalidates the node.

`GraphShape` is one enum across all three sets, grouped by prefix in the source: `Rectangle, RoundedRectangle, Ellipse, Diamond, Parallelogram, Hexagon, Triangle, Cylinder, Document, Cloud, Text, StickyNote` · `UmlClass, UmlInterface, UmlPackage, UmlComponent, UmlActor, UmlUseCase, UmlNote` · `BpmnStartEvent, BpmnIntermediateEvent, BpmnEndEvent, BpmnTask, BpmnSubProcess, BpmnExclusiveGateway, BpmnParallelGateway, BpmnInclusiveGateway, BpmnEventGateway, BpmnDataObject, BpmnDataStore, BpmnPool, BpmnLane`.

Compartment and marker data lives in one optional bag, `GraphNode.ShapeData` (`GraphShapeData`): `Compartments` (list of string lists — UML class attributes and operations, pool title), `Stereotype` (UML `«interface»`), `EventIcon` (`None | Message | Timer | Error`), `TaskMarker` (`None | User | Service | Script | SubProcess`). Shapes that do not use a field ignore it.

### 4.2 Geometry

Each shape is an `IShapeGeometry` (internal, one class per shape family, static instances):

```csharp
IPathBuilder Outline(float w, float h, GraphNodeStyle style);       // fill + stroke path
GraphPoint PerimeterToward(float w, float h, GraphPoint target);     // edge attachment
Rectangle LabelRect(float w, float h, LabelPlacement placement);
```

`PerimeterToward` is analytic where the outline is (rectangle, ellipse, diamond, hexagon, parallelogram, triangle) and a ray-march over the path's polyline for the rest (cloud, document, cylinder, actor). The label rectangle is the interior for `Inside`, a text-height strip under or over the node otherwise; `Text` and `StickyNote` are label-only shapes (`Text` paints no fill or stroke).

`ShapeContent` is the content control the `"shape"` type produces. It paints outline, decorations (event icon, task marker, gateway glyph, folded corner, compartments with divider lines) and the label with the existing `DrawText` word-wrap, using only style/theme colours. Icons reuse `IconKind` where one exists (mail, clock, alert, user, settings, file-code); the sub-process marker is a drawn boxed plus.

Resizing uses Spec 2's handles unchanged. Diamonds, gateways and events keep their proportions through `MinWidth`/`MinHeight` defaults, not an aspect lock.

### 4.3 Containers

`BpmnPool` and `BpmnLane` are plain shapes. A lane is attached to its pool through the existing `ParentId`; it moves with the pool and is sized by the user. There is no container layout: resizing the pool does not restack lanes. This is a stated limitation, not a defect.

### 4.4 Sticky note vs annotation

A `StickyNote` is a **node**: z-ordered, selectable with the marquee, movable with the selection, linkable. A `GraphAnnotation` remains the always-behind backdrop rectangle. Hosts that need a grouping backdrop use annotations; hosts that need a note as a diagram element use the shape.

## 5. Edges

### 5.1 Attachment

`GraphNode.EdgeAttachment` (`Fixed | Perimeter`, default `Fixed`). With `Perimeter`, an edge's endpoint on that node is `PerimeterToward(other end)`, where "other end" is the first/last waypoint when present, else the opposite endpoint. The routing side is the outward normal's dominant axis (`Right` for a normal within 45° of +x, and so on), which is what the Bezier tangent uses — an approximation, adequate for the curvature xyflow uses. `SourceHandleId`/`TargetHandleId` are ignored on a perimeter end.

Connection gestures on a perimeter node start from four virtual grips (N/E/S/W, painted on hover like resize handles); the gesture and `ConnectionRequested` are unchanged, and the edge created is perimeter-attached at that end.

### 5.2 Style and markers

`GraphEdge.Dash` (`GraphDash`: `Solid | Dashed | Dotted | Custom(DashStyle)`), `GraphEdge.CornerRadius` (used by `SmoothStep`, default the existing 5). Markers become:

| Marker | Geometry | Typical use |
|---|---|---|
| `None`, `Arrow`, `ArrowClosed` | unchanged: nothing, open chevron, filled triangle | flow |
| `ArrowOpen` | open chevron with longer barbs, no fill | UML dependency |
| `TriangleHollow` | outlined triangle, fill = canvas | UML generalisation / realisation |
| `DiamondFilled`, `DiamondHollow` | rhombus at the node end | UML composition / aggregation |
| `Circle`, `CircleHollow` | disc / ring | BPMN message-flow start, ER optional |
| `Bar` | perpendicular tick | ER one, BPMN association end |
| `CrowsFoot` | three-line fan | ER many |
| `Square` | filled square | generic terminator |

Marker length scales linearly with `StrokeWidth` (existing behaviour, made explicit). Hollow markers fill with `SurfaceSunken` so the line does not show through.

### 5.3 Waypoints

`GraphEdge.Waypoints` (`IList<GraphPoint>`, graph coordinates). `Straight`, `Step` and `SmoothStep` route through them in order as a polyline (`SmoothStep` rounds each bend by `CornerRadius`); `Bezier` and `SimpleBezier` ignore them. Editing when the edge is selected: a hollow grip at each segment midpoint — dragging it inserts a waypoint; a filled grip at each waypoint — dragging moves it, double-click removes it. Raises `EdgeWaypointsChanged(edge, previous, current)`. Reconnecting an edge keeps its waypoints. Waypoints are absolute, so they do not follow either node — the same choice draw.io makes.

## 6. Interaction

### 6.1 Canvas drag mode

`NodeGraph.CanvasDragMode` (`Marquee | Pan`), default `Marquee`. Pan is always available through Space + left drag, middle drag, Ctrl + left drag and right drag. Shift + marquee adds to the selection, Ctrl + marquee toggles membership.

The right button changes from "menu on press" to "menu on release if the pointer moved less than the drag threshold, else pan". Existing consumers keep their menus; the menu appears on release instead of press.

### 6.2 Snap and guides

`SnapToGrid` extends to resize (the moving edge snaps). `AlignmentGuides` (bool, default true) shows helper lines during node drag and resize when the dragged node's left/centre/right or top/middle/bottom comes within `GuideTolerance` (6 screen px) of another visible node's, snapping to it; guides win over grid snap when both apply. Candidates are the nodes intersecting the viewport, so cost is O(visible) per frame. Lines paint in the foreground pass in the accent colour.

### 6.3 Auto-pan

During any pointer gesture (node drag, marquee, connection, reconnection, resize, waypoint, annotation move/resize/draw), a pointer within `AutoPanMargin` (24 px) of the viewport edge scrolls the viewport at a speed proportional to the overshoot, on the existing `FrameScheduler`, and the gesture's graph-space anchor is preserved the way the mid-marquee zoom already preserves it. Stops on release or when the pointer leaves the margin.

### 6.4 Z-order

`GraphNode.ZIndex` (int, default 0). Effective order is `ZIndex`, then parent before child, then list order; hosts are re-sorted when any `ZIndex` changes, so paint order and hit order agree by construction. Methods `BringToFront`, `SendToBack`, `BringForward`, `SendBackward` operate on the selection; `GraphObjectToolbar` gains ready-made `MenuItem`s for them. Annotations stay below every node; edges stay below nodes as today.

### 6.5 Annotations

`GraphAnnotation.Movable` and `.Resizable` (default true). A selected annotation drags by its body and resizes by four corner handles, raising `AnnotationMoved` / `AnnotationResized` with previous and current bounds. `BeginDrawAnnotation()` arms a one-shot draw mode: the next left press-drag-release on empty canvas raises `AnnotationDrawn(x, y, w, h)` and the mode clears; a release below the drag threshold raises it with a 200 × 120 default. The host creates the annotation. Escape cancels.

### 6.6 Inline label editing

`GraphNode.LabelEditable` and `GraphEdge.LabelEditable` (default false). Double-click on the label opens a single-line `TextBox` in the overlay layer over the label rect; Enter commits and raises `LabelEdited(target, previous, current)`, Escape cancels, focus loss commits. Compartment text is not editable inline — hosts set `ShapeData` from their own UI.

## 7. Model, JSON, builder, demo

- `NodeGraph.Json` → `JsonSchemaVersion = 3`: node `shape`, `style`, `shapeData`, `edgeAttachment`, `zIndex`, `labelEditable`; edge `dash`, `cornerRadius`, `waypoints`, `labelEditable`; annotation `movable`, `resizable`. Version 1 and 2 documents load unchanged (a fixture of each is a test).
- `NodeGraphBuilder` gains `.Shape(GraphShape)`, `.Style(Action<GraphNodeStyle>)`, `.ShapeData(...)`, `.Perimeter()`, `.ZIndex(int)`, `.Dash(GraphDash)`, `.Waypoints(params GraphPoint[])`, `.Markers(start, end)`.
- `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs` gains a flowchart, a UML class diagram and a BPMN process built only from the public API, all colours from tokens.

## 8. File layout

Under `src/Darkraise.Win32UI/Controls/NodeGraph/`, namespace `Darkraise.Win32UI.Controls` with no `.NodeGraph` segment (see Spec 2 §10 for why):

| File | Purpose |
|---|---|
| `GraphShape.cs`, `GraphNodeStyle.cs`, `GraphShapeData.cs`, `GraphDash.cs`, `EdgeAttachment.cs`, `LabelPlacement.cs` | Enums and style records, one per file |
| `Shapes/IShapeGeometry.cs`, `Shapes/BasicShapes.cs`, `Shapes/UmlShapes.cs`, `Shapes/BpmnShapes.cs`, `Shapes/ShapeGeometryRegistry.cs` | Geometry per family |
| `ShapeContent.cs` | The `"shape"` node type's content control |
| `NodeGraph.Perimeter.cs` | Perimeter endpoints and virtual grips |
| `NodeGraph.Waypoints.cs` | Waypoint grips and the edit state machine |
| `NodeGraph.DragMode.cs` | Canvas drag mode and pan alternatives |
| `NodeGraph.Guides.cs` | Alignment guides and resize snapping |
| `NodeGraph.AutoPan.cs` | Edge auto-pan |
| `NodeGraph.ZOrder.cs` | Z-order commands and host re-sorting |
| `NodeGraph.AnnotationEdit.cs` | Annotation move, resize, draw |
| `NodeGraph.LabelEdit.cs` | Inline label editing |

`GraphMarker.cs`, `GraphEdge.cs`, `GraphNode.cs`, `GraphAnnotation.cs`, the routers, `NodeGraph.Json.cs`, `NodeGraphEvents.cs` and `Builder/NodeGraphBuilder.cs` are modified.

## 9. Milestones

| | Milestone | Plan |
|---|---|---|
| M1 | Shape model, geometry registry, `ShapeContent`, basic set, perimeter attachment + grips | 3a |
| M2 | UML structural and BPMN sets, `ShapeData`, compartments and icons | 3a |
| M3 | Dash, markers, `CornerRadius`, waypoints with editing, JSON v3, builder, demo | 3a |
| M4 | Canvas drag mode + pans, resize snap + guides, auto-pan, z-order | 3b |
| M5 | Annotation gestures, inline label editing, demo interaction coverage | 3b |

## 10. Testing

`tests/Darkraise.Tests/Win32UI/NodeGraph*Tests.cs`, xUnit, headless like Specs 1–2.

- Geometry: `PerimeterToward` for every shape from eight directions lands on the outline (distance to the path < 0.5) and inside the node's bounds; label rects per placement.
- Painting: paint-count and path-segment assertions per shape family; hollow markers emit a fill; marker length tracks stroke width.
- Routing: waypoint polylines through 0, 1 and 3 waypoints per router; `Bezier` ignores them; perimeter endpoints aim at the first waypoint.
- Interaction matrix: (left, middle, right) × (none, Shift, Ctrl, Space) × (moved, not moved) against both `CanvasDragMode` values — every cell asserts the resulting gesture and, for right, whether the menu opened.
- Guides: snapping to left/centre/right/top/middle/bottom, tolerance boundary, guide beats grid.
- Auto-pan: viewport moves while a synthetic drag sits in the margin, stops on release, marquee anchor preserved.
- Z-order: after each command, `Children` order, paint order and `NodeAt` agree; parent-before-child holds under equal `ZIndex`.
- Annotations: move/resize round trip with event args, draw mode with drag and with click-default, Escape cancels, `Movable=false` ignores drag.
- Label editing: commit on Enter and focus loss, cancel on Escape, `LabelEditable=false` ignores double-click.
- JSON: v1 and v2 fixtures load; v3 round-trips every new field.
- The full suite count at branch time is recorded in plan 3a and must not drop; solution warning count must not rise.

## 11. Risks

- **Right-button timing change** (§6.1) — the one behaviour change existing consumers see. Mitigated by the interaction matrix and by checking the script editor's canvas menu in the modder repo before the plan closes.
- **Ray-marched perimeters** for cloud/document/actor are approximate; the tests bound the error.
- **Guide candidates in dense graphs** — capped to visible nodes; if a 1,000-node viewport proves slow, restrict to the 64 nearest.
- **Auto-pan during marquee** interacts with the existing mid-marquee zoom anchor logic; the test pins both.

## 12. Out of scope

Sequence-diagram lifelines, UML behavioural and ER shape sets, an obstacle-avoiding orthogonal router, container layout for pools/lanes, inline compartment editing, sub-flows, viewport virtualization, undo/redo (Spec 4), shape libraries loaded from files.
