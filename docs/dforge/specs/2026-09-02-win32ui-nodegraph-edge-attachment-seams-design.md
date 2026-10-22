# NodeGraph edge attachment seams — design

Date: 2026-09-02
Repo: `darkraise-framework`
Status: approved by the owner in chat; the framework half of sub-project B of the 2026-09-02
review. The consumer half is `darkraise-modder/docs/superpowers/specs/2026-09-02-script-canvas-
edge-attachment-and-standard-card-design.md`.

## Why

The script canvas wants Step edges to meet a node at one of four side ports while Straight
edges may meet the outline anywhere, and wants a connection drag to start from a port and end
on a node body. Three things in the control stand in the way, all verified 2026-09-02:

- Attachment is per node. `GraphNode.EdgeAttachment` is Fixed or Perimeter
  (`EdgeAttachment.cs`), and `EndpointFor` (`NodeGraph.Perimeter.cs:38-61`) resolves both ends
  from the node alone. Two edges on one node cannot anchor differently.
- A handle is a `Source` or a `Target` (`HandleKind.cs`). A side that both emits and receives
  needs two handles at one position, and the host paints two dots there.
- In `Ports` connect mode a drop lands only within `ConnectionRadius = 20` of a counter-kind
  handle (`NodeGraph.Connection.cs:135-197`); a body drop is accepted only for perimeter nodes
  and non-Ports modes. `HandleHitRadius = 6` is in graph units (`NodeGraph.EdgeRendering.cs:18`),
  so ports become unhittable zoomed out while waypoint grips, which divide by zoom, do not.

## Changes

### 1. Per-edge attachment override

```csharp
public enum EdgeAttachmentOverride { Inherit, Fixed, Perimeter }

public sealed class GraphEdge
{
    public EdgeAttachmentOverride SourceAttachment { get; set; } // default Inherit
    public EdgeAttachmentOverride TargetAttachment { get; set; } // default Inherit
}
```

- `AnchorsOnPerimeter(node)` becomes `AnchorsOnPerimeter(edge, atEnd)`: the edge's override
  for that end when not Inherit, else the node's attachment, else (unchanged) true under
  `GraphConnectMode.Center`. `EndpointFor`, `AimPointFor` and `FindSnapTarget`'s whole-body
  test read the new form. The centre-mode clause stays so existing consumers are unaffected.
- Both setters route through `OnEdgeChanged` (a route change, not a decoration).
- JSON: two optional string fields on the edge record, omitted when Inherit; older documents
  load as Inherit. Covered in `NodeGraphJsonV4Tests` as a round trip.

### 2. `HandleKind.Both`

- `HandleKind` gains `Both`. `IsStructurallyValid` treats a Both handle as a valid start and a
  valid end; the no-self-link rule and `Options.Interaction.IsValidConnection` are unchanged.
- `Normalise` orients an edge started from a Both handle as source-to-target in drag order
  (the handle the drag began on is the source).
- The counter-kind search (`FindSnapTarget`, `NearestHandleToward`) accepts a Both handle
  wherever it wants Source or Target.
- The host paints one dot per handle as before; a consumer that wants one dot per side
  declares one Both handle per side instead of a Source/Target pair.

### 3. Body drop in Ports mode

In `FindSnapTarget`, after the handle-radius search finds nothing, a node whose body contains
the point (`InsideNode`), that is not the source node, and whose effective mode is `Ports`,
resolves to `NearestHandleToward(node, sourceHandlePosition, wanted)` — the handle of the
wanted kind (or Both) nearest the *source* handle, so the edge enters the side facing where it
came from. Topmost-first order is kept. The pending line colours and `ConnectionSnapNode`
highlighting already follow the snap result and need no change.

### 4. Zoom-aware handle hit radius

`HandleAt` tests against `MathF.Max(HandleHitRadius, MinHandleHitDevicePixels / Viewport.Zoom)`
with `MinHandleHitDevicePixels = 6f`, the same shape as `WaypointGripHitRadius / Viewport.Zoom`.
`ConnectAffordanceLostToZoom` is unchanged (it governs the centre disc and painting, not port
hit-testing).

### 5. No handles below the detail floor

`GraphNodeHost` already decides `height >= Options.Viewport.DetailFloor` when it positions
itself (`GraphNodeHost.cs:133`) and tells an `IGraphNodeDetail` content about it. The host's
own handle painting keys on `ConnectAffordanceLostToZoom`, which is always false in `Ports`
mode (`NodeGraph.ConnectMode.cs:65-73`), so a consumer that paints icon-only below the floor
would still get four dots. The host stores the detail decision and paints no handles while it
is false. Hit-testing is unchanged: a press still resolves to a port, as it does below the
aiming floor today.

## Tests

- `NodeGraphEdgeAttachmentTests` (new): an edge with `TargetAttachment = Perimeter` on a
  Fixed node ends on the outline; `SourceAttachment = Fixed` on a Perimeter node ends at the
  handle; Inherit follows the node; JSON round trip; changing an override rebuilds the edge
  path (`EdgeGeometryRebuildCountForTests`).
- `NodeGraphDetailFloorTests`: a host below the floor records no handle paints
  (`HandlePaintCountForTests`) in Ports mode with `HandleVisibility = Always`; above it does.
- `NodeGraphConnectionTests`: a drag from a Both handle can end on a Both handle of another
  node; a drop on a node body in Ports mode snaps to the handle facing the source; a drop on
  the source node's own body is refused; body drop honours `IsValidConnection`.
- `NodeGraphHandleTests`: `HandleAt` finds a port at zoom 0.1 within 6 device pixels.
- Existing perimeter, centre-connect, reconnect and JSON suites keep passing; the centre-mode
  clause of `AnchorsOnPerimeter` is pinned by `NodeGraphCenterConnectTests` and stays.

## Out of scope

- Port visuals beyond one dot per handle (hover grow, plus glyph): the consumer paints or a
  later spec adds it.
- Any change to routers, corridors or `RouteAroundObstacles`.

## Errata from the plan (2026-09-02)

Written while `docs/superpowers/plans/2026-09-02-nodegraph-edge-attachment-seams.md` was drafted
against the code. The plan is authoritative where the two differ.

- **Change 1, `FindSnapTarget`'s whole-body test stays on the node rule.** The spec has it read
  the new `AnchorsOnPerimeter(edge, atEnd)` form. A fresh connection drag has no edge yet, so
  there is no override to consult; only `EndpointFor` and `AimPointFor` take the overload. The
  node-level overload also stays for the corridor-routing callers.
- **Change 1, an explicit override beats the centre-mode clause.** `Fixed` on an end anchors at
  the handle even under `GraphConnectMode.Center`; the clause survives only as the fallback the
  spec describes, and it reads the configured mode, never `EffectiveConnectMode`.
- **Change 2, reconnect needs a pinned role.** `Normalise` cannot orient by drag order alone
  once both ends may be `Both`: reconnecting the source end of a Both-to-Both edge would flip
  the edge. The connection state machine records `_connectionPinnedRole` (`Source` or `Target`,
  never `Both`), set by `BeginConnection` from the handle's kind and by `BeginReconnect` from
  the end grabbed, and `Normalise` takes it as a parameter. One predicate `Serves(handle,
  wanted)` replaces every counter-kind comparison.
- **Change 3, the body pass also requires `EdgeAttachment.Fixed`.** A perimeter node already
  accepts a body drop through the existing whole-body test, so the new pass skips it.
- **Change 5, both seams already exist.** `GraphNodeHost.HandlePaintCountForTests`
  (`GraphNodeHost.cs:22`) and the stored detail decision `IsDetailVisible` (`GraphNodeHost.cs:45`,
  assigned by `SyncBounds` at `:133`) are in the code; the task only gates painting on the flag.
  The framework's default `DetailFloor` is `20f` — the floor of `14` in the spec is the modder's
  setting.
- **Change 5, one existing test moves.** `NodeGraphConnectAffordancePaintTests`'
  `ASuppressedNodePaintsNoRingAndKeepsItsPorts` pinned the old below-floor port painting and is
  rewritten with the change.
