# NodeGraph — Spec 2: Chrome, Edge Enrichment and Resizing

**Date:** 2026-08-05
**Branch:** `feat/win32ui-framework`
**Status:** Delivered, then corrected after a whole-control review (see §15).
**Project:** `src/Darkraise.Win32UI`
**Builds on:** Spec 1 (canvas core), complete at `c9ac0b15`

## 1. Purpose

Close the remaining gap between `NodeGraph` and xyflow's feature set for everything that is not
sub-flows (Spec 3) or binding, markup and undo (Spec 4). Spec 1 shipped a graph you can pan,
zoom, select in, drag, connect and delete in. It ships with no visible canvas, no controls, no
overview, no way to act on a node without a context menu the consumer wrote, no edge labels or
arrowheads, and no way to resize a node or repoint an edge.

Ten features, taken as a set because they are what a user notices is missing:

| | Feature |
| --- | --- |
| 1 | Background patterns |
| 2 | Minimap |
| 3 | Zoom-control cluster |
| 4 | Viewport-anchored panels |
| 5 | Node toolbar |
| 6 | Edge toolbar |
| 7 | Node resizer |
| 8 | Edge labels |
| 9 | Edge markers |
| 10 | Edge reconnection |

## 2. Locked decisions

These were settled before the design and are not open questions.

1. **All ten ship.** The goal is xyflow parity for this band of features, sequenced into
   milestones, accepting a large spec rather than a narrower one.
2. **Model-driven authoring.** Features are opted into through properties on the existing typed
   model — `graph.Background`, `node.Resizable`, `edge.MarkerEnd` — not by composing components
   into node templates the way xyflow's React API does. This follows Spec 1's locked requirement
   4 ("a typed owned object model is the core"), keeps the fluent builder uniform, and means
   Spec 4's JSON serialization gets these features nearly free. The one exception is
   `GraphPanel`, which hosts a caller-supplied control — that is supplying content, not
   authoring a feature.
3. **Toolbar items are `MenuItem`.** No new item model. The graph supplies the `GraphNode` or
   `GraphEdge` as the command parameter at invoke time, so one shared item array serves every
   node and a `RelayCommand<GraphNode>` still knows what it acted on. Icons, separators,
   submenus, `IsEnabled` and `SemanticVariant.Destructive` all come from the existing type, and
   it matches what `Menu` and `ContextMenu` already consume.
4. **Split by interactivity.** Anything carrying hover, press or focus state is a real control;
   everything else is ink the canvas paints. Section 5 states the split.

```csharp
View.NodeGraph()
    .Background(GraphBackground.Dots)
    .ZoomControls()
    .Minimap()
    .Node(new GraphNode { Id = "a", Resizable = true, Toolbar = NodeTools })
    .Edge(new GraphEdge
    {
        SourceId = "a",
        TargetId = "b",
        Label = "on success",
        MarkerEnd = GraphMarker.ArrowClosed,
    });

static readonly MenuItem[] NodeTools =
[
    new() { Icon = IconKind.Copy, Text = "Duplicate", Command = new RelayCommand<GraphNode>(Duplicate) },
    MenuItem.Separator(),
    new()
    {
        Icon = IconKind.Trash,
        Text = "Delete",
        Variant = SemanticVariant.Destructive,
        Command = new RelayCommand<GraphNode>(Delete),
    },
];
```

## 3. Framework findings that shape the design

All verified by reading the source.

- `NodeGraph` deliberately carries **no** render transform (Spec 1, section 5.2). A plain child
  of it is therefore already immune to pan and zoom, so viewport-anchored chrome needs no
  transform of its own to stay a constant size on screen.
- `Control.PaintOnTop` (`Controls/Control.cs:587`) is honoured by `VisualTreeRenderer` as a
  second sub-pass **inside the same clip** (`Graphics/VisualTreeRenderer.cs:324-335`), so a
  child marked with it composites above its normal siblings without anyone managing insertion
  order.
- **`HitTestEngine` does not consult `PaintOnTop`.** It walks `container.Children` in plain
  reverse insertion order (`Core/HitTestEngine.cs:40-42`). Paint order and pick order therefore
  disagree for any `PaintOnTop` child that is not also last in the list. See section 10.
- `ContainerControl` exposes only `Add` and `Remove` — there is no `Insert` or bring-to-front
  (`Controls/ContainerControl.cs:38,78`).
- `MenuItem` (`Controls/MenuItem.cs`) carries `Text`, `Icon`, `ShortcutText`, `ICommand`,
  `CommandParameter`, `Children`, `IsSeparator`, `IsEnabled` and `SemanticVariant`.
- `EdgePath.LabelAnchor` already exists and **every** Spec 1 router already computes it. Nothing
  has consumed it until now.
- `GraphEdge.SourceId`/`TargetId` are `required init`, so an edge cannot be repointed in place.
- `CodeDisplay` has a minimap, but it is a reserved right-hand strip with click-to-scroll
  (`CodeDisplay.cs:86-88`, `CodeDisplay.Input.cs:135`). It is a precedent for painting a scaled
  overview, not a component to reuse — a graph minimap is a floating panel with a draggable
  viewport rectangle.
- `Divider`, `ContextMenu`, `Button` and `Toggle` all exist and are reused rather than
  reimplemented.

## 4. Architecture — the overlay layer

`GraphOverlayLayer` is a single `ContainerControl` child of `NodeGraph` that holds every hosted
piece of chrome. It sets `PaintOnTop`, so it composites above all node hosts, and it stays inside
`NodeGraph`'s existing `ClipChildren`, so chrome never escapes the canvas. It carries no
transform, which is what keeps chrome a constant size at every zoom.

Two anchoring modes, both resolved in the same pass that already syncs node-host bounds:

- **Viewport-anchored** — pinned to a canvas corner with an inset, ignoring pan and zoom
  entirely. Used by the zoom cluster, the minimap and consumer panels.
- **Object-anchored** — position derived from a `GraphNode` or `GraphEdge` through
  `GraphToScreen`, so it tracks its object through pan and zoom while its size never scales.
  Used by both toolbars.

**Toolbars materialise lazily**, only while their object is selected or hovered, and are torn
down afterwards. That is also when xyflow shows them, so it costs no fidelity, and it stops 200
nodes from building 200 control trees up front.

### 4.1 Keeping pick order agreeing with paint order

Because `HitTestEngine` ignores `PaintOnTop` (section 3), the overlay must also be **last** in
`Children` or a node host added after it will be picked first — a click on the zoom cluster
sitting over a node would reach the node.

`ContainerControl` gains `BringToFront(Control)`, and `NodeGraph.OnNodeAdded` calls it on the
overlay after adding each host. This is deliberately the local fix. The framework-wide
disagreement between paint order and pick order is real and is recorded as carried debt in
section 13 — it is the same category of latent inconsistency Spec 1's Phase 0 fixed between
`HitTestEngine` and `InputRouter`, one layer up — but correcting it touches the input path that
underpins the whole suite and belongs in its own change, not inside a feature spec.

## 5. The interactivity split

| Painted by the canvas | Hosted as real controls |
| --- | --- |
| Background patterns | `GraphPanel` (consumer content) |
| Edge markers | Zoom-control cluster |
| Edge labels | Minimap |
| Node resize handles | Node toolbar |
| | Edge toolbar |

The rule: hover, press and focus state means a real control, so it inherits `BoxStyle`, the
transition pipeline and keyboard activation instead of reimplementing them. Everything else is
ink, which keeps the expensive things cheap — a background pattern is not a control, and 300
edge labels as controls would compete with the node hosts for layout inside Spec 1's
200-node/300-edge budget.

## 6. Canvas painting

All four paint under the existing viewport transform, so they scale with the graph exactly as
edges and node content already do.

### 6.1 Background patterns

`GraphBackground` is `None` (default), `Dots`, `Lines` or `Cross`, painted below the edge layer.
The gap is in graph units, so the pattern spreads as you zoom in, matching xyflow.

Tiling maps the canvas corners back through `ScreenToGraph`, snaps to the gap and loops.
**This needs a bound.** At zoom 0.25 with a 15-unit gap, a 900-pixel canvas spans 240 columns by
150 rows — 36,000 dots per frame. The pattern therefore draws nothing once the on-screen gap
(`gap * zoom`) falls below 4 logical units, which is also where it stops being legible.

The gap defaults to `SnapGrid`, so what the user sees is what snapping does. Spec 1's section 16
cut a visible grid precisely because snapping worked invisibly; this closes that loop.

### 6.2 Edge markers

`GraphMarker` is `None` (default), `Arrow` (open V) or `ArrowClosed` (filled triangle), settable
per end as `GraphEdge.MarkerStart`/`MarkerEnd`.

Orientation comes from the tangent at the endpoint, taken as the direction between the last two
points of the flattened polyline `PolylineFor` already caches. That works for all five routers,
including the filleted smooth-step, with no new geometry and no per-router special cases.
Markers are sized in graph units, consistent with stroke width, and painted in the edge's
resolved colour so selection tinting carries through.

Edges are **not** shortened to meet a closed arrowhead; the marker paints over the line end, as
SVG markers do.

### 6.3 Edge labels

`GraphEdge.Label`, when non-null, paints centred on `EdgePath.LabelAnchor` over an optional
rounded chip (`GraphEdge.LabelBackground`, default true) so it stays legible where it crosses its
own edge. The anchor needs no new computation — every router has been producing it since Spec 1.

### 6.4 Node resize handles

A node with `Resizable` true and currently selected paints six handles — four corners plus the
top and bottom edge midpoints — from `GraphNodeHost.OnPaintForeground`, next to the connection
handles it already draws there, and hit-tested geometrically exactly as `HandleAt` does. They are
painted rather than hosted because they are geometry, not widgets.

**Six, not eight (ruled 2026-08-05).** Mid-edge `Left` and `Right` grips would sit at exactly the
coordinates of a node's default connection handles, and the press path checks connection handles
first, so they could never start a resize. They are dropped. The corners already resize both axes,
so nothing is lost and no press is ambiguous.

## 7. Hosted chrome

### 7.1 `GraphPanel`

The primitive the rest build on: a container in the overlay layer pinned to a
`GraphPanelPosition` — `TopLeft`, `TopCenter`, `TopRight`, `BottomLeft`, `BottomCenter`,
`BottomRight` — with an inset, hosting a caller-supplied control. Exposed as `NodeGraph.Panels`.

### 7.2 Zoom-control cluster

Opt-in through `ShowZoomControls`, defaulting to `BottomLeft` as xyflow does. A panel instance
whose buttons call `ZoomIn()`, `ZoomOut()` and `FitView()` — all already public from Spec 1 —
plus an interactivity lock bound to a new `NodeGraph.Interactive` property, which collapses
xyflow's separate draggable, connectable and selectable flags into one switch, since Spec 1
already put per-object versions of all three on `GraphNode`.

`Interactive = false` suppresses node dragging, connecting, resizing, reconnection and selection
graph-wide, and cancels any gesture already in flight — the mouse-up handlers do not consult the
flag, so an armed drag would otherwise still commit on release. **Pan, zoom and fit-view keep working** — locking the graph makes it read-only, not
inert, which is what xyflow's lock does. It gates behaviour without writing to the per-object
`Draggable`/`Connectable`/`Selectable` flags, so unlocking restores exactly what the consumer
configured.

### 7.3 Minimap

Opt-in through `ShowMinimap`, defaulting to `BottomRight`. A panel instance that paints one
filled rectangle per **visible** node plus the current viewport as an outline, scaled by reusing
`FitView`'s bounds maths rather than duplicating it. Selected nodes use `Primary`.

It does not draw edges, matching xyflow, which keeps a repaint to 200 rectangles. Being a real
control it gets its own mouse handling: pressing or dragging inside recentres the viewport on
the corresponding graph point.

### 7.4 Node and edge toolbars

`GraphNode.Toolbar` and `GraphEdge.Toolbar` are `IReadOnlyList<MenuItem>`. The toolbar is an
object-anchored panel built from them: text and icon become a `Button`, `IsSeparator` a
`Divider`, `SemanticVariant.Destructive` styles it, `IsEnabled` disables it, and `Children` opens
the existing `ContextMenu` rather than inventing a submenu. The node toolbar sits above its node;
the edge toolbar sits at the edge's label anchor.

The graph supplies the owning `GraphNode` or `GraphEdge` as `CommandParameter` at invoke time, so
a single static item array serves every object in the graph.

Lifetime is precise: a **selected** object keeps its toolbar until it is deselected, and hover is
irrelevant while it is selected. An unselected object shows one only while hovered.

**Hover teardown must key on the pointer being over the node *or its toolbar*.** Tearing down
when the pointer leaves the node alone would destroy the toolbar as the user reaches for it, and
the button would never see its mouse-up.

### 7.5 Hover tracking, and the Spec 1 deferral it closes

Showing a toolbar on hover needs hover tracking `NodeGraph` does not have — which is the exact
reason Spec 1's section 17 gave for deferring hover states. Building it here also lands
`BorderHover` on nodes and edges and the `Primary` highlight on connectable handles, so that
deferral closes as a consequence of this work rather than needing a pass of its own.

`GraphEdge.Animated`, the other section 17 deferral, is **not** closed by this spec. See section
12.

## 8. Interaction

### 8.1 Edge reconnection

A new `InteractionMode.Reconnecting`. Pressing a **selected** edge within a radius of one
endpoint detaches that end and enters the mode with the opposite end pinned as the connection
source, which lets
the whole Spec 1 connection machinery apply unchanged: `FindSnapTarget`, `IsStructurallyValid`,
the `IsValidConnection` hook and the pending-line painting.

Dropping on a valid counter-handle repoints the edge. Dropping on nothing reverts. A cancelable
`EdgeReconnecting` and a final `EdgeReconnected` mirror the connection events — `EdgeReconnecting`
is raised *before* the repoint, so cancelling vetoes the mutation rather than reverting it. Opt out
per edge with `GraphEdge.Reconnectable` (default true).

**Selection first (ruled 2026-08-05).** Only a selected edge may be reconnected: an already-
connected handle sits at the exact same point as that edge's endpoint, and `IsStructurallyValid`
places no cap on fan-out, so without the restriction it would be impossible to start a second
connection from a handle that already has one. Clicking the edge is the signal that the user means
to grab it rather than start something new.

**Model change this forces.** `GraphEdge.SourceId`/`TargetId` become `required set` with
notification through the existing `OnEdgeChanged` path. `required` still guarantees they are
supplied at construction — which is what commit `013c8027` was protecting — while `init` was
only incidentally blocking reconnection.

### 8.2 Node resizing

A new `InteractionMode.Resizing`, mirroring the node-drag machine: snap-to-grid honoured, Escape
restores the original bounds, and a `NodeResized` event carrying before and after position *and*
size so an undo stack sees resizes exactly as it now sees drags and nudges. `MinWidth`/`MinHeight`
on the node bound it; dragging a top or left handle writes `X`/`Y` as well as size, all through the
existing `OnNodeMoved` notification. A grip writes only the axes it owns, so a node auto-sized on
one axis (`Width`/`Height` null, meaning "measure the content") stays auto-sized on that axis, and
Escape restores each axis to the sizing mode it had at press.

**No drag threshold (ruled 2026-08-05).** Unlike a node-body press, a grip press is unambiguous —
`ResizeHandleAt` already required the pointer to be within the grip's hit radius — so there is no
click-versus-drag question to resolve. `BeginResize` enters `Resizing` immediately on press,
following `BeginConnection`'s precedent rather than routing through `PressPending`.

## 9. Model surface added

| Type | Added |
| --- | --- |
| `GraphNode` | `Resizable`, `MinWidth`, `MinHeight`, `Toolbar` |
| `GraphEdge` | `Label`, `LabelBackground`, `MarkerStart`, `MarkerEnd`, `Toolbar`, `Reconnectable`; `SourceId`/`TargetId` become settable |
| `NodeGraph` | `Background`, `BackgroundGap`, `ShowZoomControls`, `ShowMinimap`, `Interactive`, `Panels` |
| Events | `NodeResized` (before/after position *and* size), `EdgeReconnecting` (cancelable), `EdgeReconnected` |
| New types | `GraphOverlayLayer`, `GraphPanel`, `GraphPanelPosition`, `GraphBackground`, `GraphMarker`, `GraphNodeResizeEventArgs`, `GraphEdgeReconnectEventArgs` |
| Framework | `ContainerControl.BringToFront` |

## 10. File layout

Continuing the `NodeGraph.*` partial convention under
`src/Darkraise.Win32UI/Controls/NodeGraph/`:

| File | Purpose |
| --- | --- |
| `NodeGraph.Overlay.cs` | Overlay layer wiring, anchoring, panel collection, lazy toolbar lifecycle |
| `NodeGraph.Background.cs` | Background pattern painting and tiling bound |
| `NodeGraph.EdgeDecoration.cs` | Edge markers and labels |
| `NodeGraph.Resize.cs` | Resize handle hit-testing and the resize state machine |
| `NodeGraph.Reconnect.cs` | Edge reconnection state machine |
| `NodeGraph.Hover.cs` | Hover tracking for nodes, edges and handles |
| `GraphOverlayLayer.cs`, `GraphPanel.cs` | Overlay container and panel |
| `GraphMinimap.cs`, `GraphZoomControls.cs` | The two built-in panel instances |
| `GraphObjectToolbar.cs` | Object-anchored toolbar built from `MenuItem`, shared by nodes and edges |
| `GraphBackground.cs`, `GraphMarker.cs`, `GraphPanelPosition.cs` | Enums, one per file per repo convention |

Plus `Builder/NodeGraphBuilder.cs` additions and demo-page coverage in
`samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`.

**Every new file here declares `namespace Darkraise.Win32UI.Controls` with no `.NodeGraph`
segment**, exactly as Spec 1's files do and unlike sibling folders `Controls/Tabs/` and
`Controls/Charting/`, which do add one. A `Controls.NodeGraph` namespace would share its simple
name with the `NodeGraph` type, so any consumer writing `using Darkraise.Win32UI.Controls;` and
then naming `NodeGraph` hits CS0118, "namespace used like a type". This is the CA1724
anti-pattern and it is easy to reintroduce when adding files to an established folder.

## 11. Milestones

Each independently green and demoable, following Spec 1's discipline.

| | Scope | Rests on |
| --- | --- | --- |
| **M1** | Overlay layer, `BringToFront`, `GraphPanel`, both anchoring modes, hover tracking — plus the section 17 hover states it unlocks | — |
| **M2** | Background patterns, edge markers, edge labels — pure ink | — |
| **M3** | Zoom cluster, minimap, `Interactive` | M1 |
| **M4** | Node and edge toolbars, node resizer, edge reconnection | M1 |

M2 is independent of M1, so the two can land in either order. M4 is the heaviest and depends on
both M1's object anchoring and its hover tracking.

## 12. Testing strategy

Headless-first in `tests/Darkraise.Tests/Win32UI/`, matching the existing idiom and the
`NodeGraph*Tests.cs` naming.

- **Painted features** assert through `RecordingDrawingContext`: marker geometry and orientation
  per router, label placement at the anchor, background tiling — including a bounded-draw-call
  assertion that pins the legibility cutoff, since that is the one place a performance
  regression would be silent.
- **Overlay and z-order** use a real `InputRouter`, following `NodeGraphFocusRoutingTests`. This
  is where the design is most likely to be subtly wrong, because paint order and pick order
  disagree at the framework level and the spec routes around it rather than fixing it.
- **State machines** (resize, reconnect) follow the Spec 1 drag tests: threshold behaviour,
  Escape restoring, events firing exactly once, and mid-gesture deletion cancelling cleanly.
- **Toolbar lifecycle** covers the teardown trap in section 7.4 explicitly.

## 13. Risks and carried debt

1. **Background tiling cost at low zoom.** Mitigated by the legibility cutoff and pinned by a
   draw-call test.
2. **Paint order versus pick order.** `HitTestEngine` ignores `PaintOnTop`. Routed around
   locally with `BringToFront`; the framework-wide disagreement remains for every other control
   and is carried debt, not a solved problem.
3. **Toolbar teardown racing the click that uses it.** Mitigated by the pointer-over-node-or-
   toolbar rule and a dedicated test.
4. **Widening the edge model's mutable surface.** `SourceId`/`TargetId` becoming settable is
   necessary for reconnection; mitigated by routing through the existing change notification.
5. **The 60fps budget.** Spec 1 committed to 200 nodes and 300 edges at 60fps. That budget now
   has to absorb a background pattern and a minimap repaint on every pan frame. This needs
   re-validating against the target, not assuming.
   **Re-validated in Task 24.** `NodeGraphPerformanceTests.FullSceneStaysUnderTheDrawCallCeiling`
   renders 200 nodes (grid-laid-out) and 300 edges (default Bezier routing) with
   `Background = GraphBackground.Dots` (default 15-unit gap) and `ShowMinimap = true` through
   `RecordingDrawingContext` at 800x600, zoom 1. Measured: **4,118** recorded draw calls (rects +
   text + images + shadows). Ceiling pinned at **5,400** (~1.3x measured, ~1,300 calls of
   headroom) — tight enough to catch a real regression such as an unbounded background loop (the
   category of bug `NodeGraphBackgroundTests.PaintingTerminatesAtAnExtremePan` already guards
   against, which historically inflated counts 10x-plus), loose enough that per-run float/router
   jitter cannot flake it.

Inherited from Spec 1 and **not** addressed here: cascade-removed edges are invisible to
`Deleting`/`Deleted` (Spec 4's undo work must fix it first); drag-snap quantises to grid
multiples while nudge-snap steps by a cell preserving an off-grid offset.

## 14. Explicitly cut from Spec 2

`GraphEdge.Animated` marching dashes — still deferred. It is genuinely small and rides existing
dash and `FrameScheduler` infrastructure, but it is unrelated to any of these ten features and
would ride along only because it is unfinished, which is not a reason.

Edge label editing in place, node toolbars that host arbitrary controls rather than `MenuItem`s,
minimap node colouring callbacks, panel drag-to-reposition, and a resize aspect-ratio lock. Each
is a plausible follow-up and none has a consumer asking for it.

Everything already assigned elsewhere stays there: sub-flows, z-order elevation, connection
modes, auto-pan, helper lines and viewport virtualization are Spec 3; binding, Draml markup,
JSON serialization and undo/redo are Spec 4.

## 15. Post-review corrections

A five-part adversarial review of the whole NodeGraph control (Specs 1 and 2 together) ran after
delivery. Everything it raised was fixed; this section records the outcomes that change what this
document promised, and the judgement calls, so neither has to be rediscovered from the diff.

### 15.1 Two defects the test suite could not see

Both were invisible for structural reasons, and both now have tests that fail without their fix.

- **The viewport transform was composed about the window origin, not the canvas origin.** Context
  operations post-multiply, so the ancestor translation already in the matrix was multiplied by the
  zoom: the edge layer and background landed at `origin * Zoom` while node hosts, positioned as
  ordinary children, sat at `origin`. The two drifted apart by `origin * (Zoom - 1)`, so any canvas
  not mounted at (0, 0) detached its edges from its nodes at every zoom other than 1. Every render
  test mounted the graph as the root at (0, 0), where that term is identically zero.
- **Hover never fired under real input routing.** The router delivers a move to the single deepest
  hit target, and a node host is a target in its own right, so no node could report itself hovered
  in a live window and no hover-shown node toolbar could appear. Arriving at a node also fired the
  canvas's own leave, clearing hover exactly as the pointer got there. Hosts now forward moves and
  leaves; `InputRouter` publishes the incoming target for the duration of a leave callback so a
  container can tell "the pointer left me" from "the pointer moved onto something of mine". Every
  hover test drove the `UpdateHover` seam and so was blind to all of it.

### 15.2 Corrections to text in these specs

- **Spec 1 §8** says content is materialised once the node is in the collection *and* the graph is
  attached to a window. It is materialised eagerly on `Nodes.Add`. The code is what ships; the
  spec text was aspirational.
- **Spec 1 §9** specifies a 1-pixel `connectionDragThreshold` before entering `Connecting`. There is
  no such intermediate state, and no observable difference: a press-and-release without movement
  creates nothing either way. The requirement is withdrawn rather than implemented.
- **Spec 1 §10** gives the edge hit tolerance as `max(StrokeWidth, 12 / zoom) / 2` "plus slop". No
  slop term exists. The implemented tolerance is at least the painted half-width at every zoom, so
  the phrase is withdrawn.
- **Spec 2 §6.1** promised the background gap defaults to `SnapGrid`. It now genuinely does, per
  axis: a single scalar tiled a 20x10 grid as 20x20, putting half the marks where nothing could snap.

### 15.3 Judgement calls

- **A non-draggable node no longer starts a drag at all**, matching xyflow. Previously a grab on a
  pinned node that was part of a selection moved every other selected node while the pinned one
  stayed put — grabbing one thing and moving another.
- **Cascade removal still ignores `GraphEdge.Deletable`.** An edge cannot outlive its endpoint, so a
  node deletion takes its incident edges regardless. This is deliberate and now stated; the related
  debt that those edges stay invisible to `Deleting`/`Deleted` remains Spec 4's first item.
- **The lock glyph still reports the action, not the state** — a closed padlock on an interactive
  graph, meaning "click to lock". xyflow inverts this and shows current state. The existing
  behaviour is tested and deliberate, so it stands, but it is a genuine legibility question worth
  revisiting if the control gains other stateful toggles.
- **`EdgeSegment.Clockwise` is now consumed.** It resolves the corner of a fillet whose middle run is
  exactly consumed by its two radii, where the incoming direction vanishes and the arc used to be
  painted as a chord. `EdgeSegment.Radius` remains metadata for custom consumers only.

### 15.4 Carried framework debt, unchanged

- `HitTestEngine` still ignores `PaintOnTop`, so paint order and pick order disagree framework-wide.
  NodeGraph continues to route around it locally by re-raising the overlay, and hover now resolves
  through host child order so that hover and press agree about what is on top.
- `InputRouter` still never tells a captured control that native capture was taken away, so a popup
  opening mid-gesture strands the interaction mode until the next mouse-up. This affects every
  dragging control, not just this one, and is out of scope here.
