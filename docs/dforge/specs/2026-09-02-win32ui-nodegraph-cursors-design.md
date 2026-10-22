# NodeGraph cursors — design

Date: 2026-09-02
Repo: `darkraise-framework` only
Status: approved by the owner in chat after one self-review round; sub-project D of the
2026-09-02 review

## Why

NodeGraph has one cursor rule: `SyncConnectCursor` (`NodeGraph.Hover.cs:116-126`) sets Hand
over a port, the centre disc or the perimeter band, and Arrow everywhere else. It runs only from
`UpdateHover`, which is gated on `_mode == None`, so no cursor is ever set during a drag, pan,
marquee, resize, connect or annotation gesture. Resize, waypoint, reconnect and annotation grips
are press-only affordances with no hover at all. The owner asked for a cursor per action, a
reviewable mapping, and room for custom cursors.

## Decisions

1. **Stock Win32 cursors only** for the shipped defaults. No custom grab/grabbing hands, no
   `.cur` loader. The mapping still accepts a `CustomCursor` per action so a consumer can
   supply one later.
2. **The mapping is an options group** on the graph, `Options.Cursors`, a sibling of
   `Interaction`, `Nodes`, `Edges` and `Viewport`, so presets and consumers restyle it the way
   they restyle everything else.
3. **Idle over blank canvas is Arrow in both drag modes.** There is no stock open-hand cursor.

## Verified constraints

- `Control.Cursor` and `Control.CustomCursor` are plain properties (`Control.cs:694-697`).
  The window resolves the cursor on `WM_SETCURSOR` from `InputRouter.HoveredControl`
  (`Window.cs:1269-1292`, `ResolveCursorTarget` 1639-1650, `MapCursorId` 1670-1684).
- Every graph gesture captures the mouse (`InputRouter.cs:98-99, 238` call `SetCapture`).
  **Windows does not send `WM_SETCURSOR` while the mouse is captured**, so a cursor property
  written at gesture start is not applied until release. `Popover.cs:1156`,
  `MenuPopup.cs:657` and `NotificationBanner.cs:351` already call `SetCursor` directly for
  this reason. NodeGraph does not.
- `Control.HandleSetCursor` (`Control.cs:1190-1210`, the per-HWND path) maps only Hand,
  IBeam, SizeWE, SizeNS, SizeAll and Wait; `Cross`, `SizeNWSE`, `SizeNESW`, `No` and `None`
  fall to Arrow and `CustomCursor` is ignored. `Window.MapCursorId` maps all of them.
- A port straddles the host edge, and consumer cards set `IsHitTestVisible = false`, so the
  deepest hit control is the `GraphNodeHost`; a cursor must be written to both the canvas and
  the host under the pointer (`NodeGraph.Hover.cs:110-114`).
- `ClearHover` (`Hover.cs:158`) and `PruneHover` (`Hover.cs:195`) do not reset the cursor.

## Design

### `GraphCursorOptions`

```csharp
public sealed class GraphCursorOptions : GraphOptionsGroup
{
    public GraphCursor Idle, NodeHover, NodeDrag, Pan, Marquee, Port, Edge, EdgeDrag,
        ConnectFree, ConnectValid, ConnectInvalid, Reconnect, Waypoint, WaypointInsert,
        ResizeNS, ResizeNWSE, ResizeNESW, Annotation, AnnotationDrag, AnnotationResizeNWSE,
        AnnotationResizeNESW, Draw, Minimap, LabelEdit;
}

public readonly record struct GraphCursor(CursorType Type, CustomCursor? Custom = null);
```

Each slot is a property with the usual `Set(ref …)` change notification. Defaults are the
"Suggested" column of the table below. Presets do not override any slot.

### Resolver

One method replaces `SyncConnectCursor`:

```csharp
private void ApplyCursor(GraphCursor cursor, GraphNodeHost? host)
```

It writes `Cursor`/`CustomCursor` on the canvas and on `host` (clearing the previous host the
way `SyncConnectCursor` does today), then, **if the input router has the mouse captured**,
calls the new `Window.RefreshCursor()`, which re-runs the `WM_SETCURSOR` resolution for the
client area with the current hovered/captured control and calls `SetCursor`. Without capture
the next mouse move applies it through the normal message path.

`RefreshCursor` is `internal` on `Window`, reachable from a control through its window, and is
the one new framework seam outside NodeGraph.

Call sites:

- `UpdateHover` — the at-rest cursor from the hover resolution (see below).
- `Begin*` for every gesture (`BeginPan`, `PromoteToNodeDrag`, `BeginMarquee`,
  `BeginConnection`, `BeginReconnect`, `BeginResize`, `BeginWaypointDrag`,
  `BeginDrawAnnotation`, annotation drag/resize begin) — the gesture cursor.
- `UpdateConnection` / reconnect update — `ConnectFree` / `ConnectValid` / `ConnectInvalid`
  from `_connectionSnap` and `_connectionSnapIsValid`.
- `UpdateResize` — the grip's directional cursor (already known from `BeginResize`).
- `End*`, `CancelActiveGesture`, `ResetConnectionState`, `EndPan`, `ClearHover`, `PruneHover`
  — back to the hover resolution, or `Idle` when nothing is hovered.

### Hover resolution

`UpdateHover` today resolves overlay → handle → edge → node → connect affordance
(`Hover.cs:68-79`). It gains, before the node body, the press-only grips in the same order
`PressCanvas`/`PressHost` test them: reconnect grip (`ReconnectTargetAt`), waypoint grip
(`WaypointGripAt`, filled vs midpoint), resize grip (`ResizeHandleAt`, with its side), and
annotation border/corner (`AnnotationAt`, `AnnotationHandleAt`). These affect the cursor only;
`HoverChanged` cardinality and hover painting are unchanged.

### Unify the two resolvers

`Control.HandleSetCursor` delegates to the same `ResolveCursorTarget`/`MapCursorId` pair the
window uses, so directional and custom cursors work for HWND-hosted controls. Covered by
extending `CursorMappingTests`.

### Mapping

| # | State | Where it is decided | Today | Default |
|---|---|---|---|---|
| 1 | Idle over blank canvas | `UpdateHover` | Arrow | Arrow |
| 2 | Hover node body | `UpdateHover` | Arrow | Arrow |
| 3 | Hover port (fixed handle) | `HandleAt` | Hand | Hand |
| 4 | Hover centre disc (Center mode) | `CenterGripAt` | Hand | Hand |
| 5 | Hover perimeter band (PerimeterHover mode) | `PerimeterBandGripAt` | Hand | Hand |
| 6 | Hover perimeter compass grip | `ActiveGrips` via `HandleAt` | Hand | Hand |
| 7 | Hover edge | `EdgeAt` | Arrow | Hand |
| 8 | Hover reconnect grip on a selected edge | `ReconnectTargetAt` (new in hover) | Arrow | SizeAll |
| 9 | Hover waypoint grip (filled) | `WaypointGripAt` (new in hover) | Arrow | SizeAll |
| 10 | Hover midpoint grip (hollow, insert) | `WaypointGripAt` (new in hover) | Arrow | Cross |
| 11 | Hover resize grip Top / Bottom | `ResizeHandleAt` (new in hover) | Arrow | SizeNS |
| 12 | Hover resize grip TopLeft / BottomRight | `ResizeHandleAt` (new in hover) | Arrow | SizeNWSE |
| 13 | Hover resize grip TopRight / BottomLeft | `ResizeHandleAt` (new in hover) | Arrow | SizeNESW |
| 14 | Hover annotation border or caption band | `AnnotationAt` (new in hover) | Arrow | SizeAll |
| 15 | Hover annotation corner grip | `AnnotationHandleAt` (new in hover) | Arrow | SizeNWSE / SizeNESW by corner |
| 16 | Hover overlay buttons (toolbar, zoom) | `Button` | Hand | Hand (unchanged, Button-owned) |
| 17 | Hover minimap | `OverlayChildAt` | Arrow | Hand |
| 18 | Press pending on node | `PressHost` | frozen hover | unchanged until promotion |
| 19 | Dragging nodes | `PromoteToNodeDrag` | none | SizeAll |
| 20 | Dragging nodes over an attach candidate | `NodeGraph.Attachment` | none | SizeAll (no separate state today) |
| 21 | Panning (right, middle, Space+left, locked left, Pan-mode left) | `BeginPan` | none | SizeAll |
| 22 | Marquee | `BeginMarquee` | none | Cross |
| 23 | Connect press pending | `PressHost` | Hand (frozen) | Hand |
| 24 | Connecting, free end over nothing | `UpdateConnection` | none | Cross |
| 25 | Connecting, over a valid snap target | `UpdateConnection` | none | Hand |
| 26 | Connecting, over an invalid snap target | `UpdateConnection` | none | No |
| 27 | Reconnecting an edge end | `BeginReconnect` | none | as 24-26 |
| 28 | Dragging a waypoint / inserting from a midpoint | `BeginWaypointDrag` | none | SizeAll |
| 29 | Resizing a node | `BeginResize` | none | as 11-13 by grip |
| 30 | Dragging an annotation | annotation drag begin | none | SizeAll |
| 31 | Resizing an annotation | annotation resize begin | none | as 15 by corner |
| 32 | Draw-annotation armed (before press) | `BeginDrawAnnotation` | none | Cross on canvas and every host |
| 33 | Drawing an annotation | draw begin | none | Cross |
| 34 | Auto-pan at the canvas edge during any gesture | `AutoPan` | none | the gesture's cursor |
| 35 | Inline label edit | `BeginLabelEdit` | IBeam (TextBox) | IBeam (TextBox-owned) |
| 36 | Locked graph (`Interactive = false`) | `WantsPan` | Arrow | Arrow at rest, SizeAll while panning |

Escape and every gesture end restore the hover resolution (rows 1-17) or Idle.

### Tests

- `NodeGraphCursorTests` (new): each gesture begin sets the mapped cursor on the canvas and on
  the host under the pointer; each end/cancel restores; connection over valid/invalid snap
  flips 25/26; hover over each grip in rows 8-15 sets its cursor; `ClearHover` and
  `PruneHover` restore Arrow; a consumer override of one slot is honoured; a `CustomCursor` in
  a slot reaches `Control.CustomCursor`.
- `WindowCursorTests`: `RefreshCursor` calls `SetCursor` with the resolved handle while
  captured (recorded through the existing native shim), and is a no-op without capture.
- `CursorMappingTests`: `Control.HandleSetCursor` maps `Cross`, `SizeNWSE`, `SizeNESW`, `No`,
  `None` and honours `CustomCursor`.
- Existing `NodeGraphConnectAffordancePaintTests` 282-326 (Hand/Arrow on disc, port, body)
  keep passing unchanged.

## Out of scope

- A `.cur`/`.ani` loader and shipped custom cursors (decision 1).
- A distinct "over attach candidate" cursor; the attachment code has no drop-candidate state
  to key it on.

## Errata from the plan (2026-09-02)

Written while `docs/superpowers/plans/2026-09-02-nodegraph-cursors.md` was drafted against the
code. The plan is authoritative where the two differ; its own "Deviations from the spec" section
carries the full reasoning.

- **No `SetCursor` recording seam exists.** `NativeMethods.SetCursor` is a bare `LibraryImport`
  that `Popover`, `MenuPopup` and `NotificationBanner` call directly, and `WindowCursorTests`
  today covers only the pure `ResolveSetCursorId`. The plan adds `Window.SetCursorForTest` and
  routes both the `WM_SETCURSOR` path and `RefreshCursor` through one private setter.
- **`RefreshCursor` loads Arrow itself.** `ResolveCursorTarget` returns "defer to the OS" for
  Arrow, and under capture nothing runs after the refresh, so the refresh path loads `IDC_ARROW`
  explicitly. The `WM_SETCURSOR` path keeps deferring.
- **Two slots are not created: 22, not 24.** No mapping row consumes `EdgeDrag` and there is no
  edge-drag gesture; row 35 leaves the label editor's cursor to `TextBox`, which rewrites
  `Cursor = IBeam` on two internal paths, so a `LabelEdit` slot could not be honoured.
- **Row 17 is decided on the minimap, not in `OverlayChildAt`.** `GraphMinimap` is hit-test
  visible with its own mouse handlers and never forwards moves, so `UpdateHover` never runs over
  it. The `Minimap` slot is written onto the control at construction, on a slot write and on an
  options replacement. Other overlay children read `Idle`.
- **Hover follows the canvas grip order.** `PressCanvas` and `PressHost` test the grips in
  different orders; the hover resolution follows `PressCanvas` (reconnect, waypoint, handle,
  resize, edge). The two disagree only where a waypoint grip coincides with a port or a resize
  grip inside a host.
- **The cursor is applied on every hover move, not only on a hover change.** The new grips are
  not hover objects, so `HoverChanged` would not fire moving between a grip and the body under
  it. `HoverChanged` cardinality and hover painting are still unchanged.
- **Restores re-resolve at the pointer's last position** rather than reusing the hover fields,
  which freeze at press time; `UpdateHover` records the position so a click without a move still
  restores correctly.
- **Restores run before `ReleaseMouseCapture()`**, because `RefreshCursor` is a no-op without
  capture and `WM_SETCURSOR` waits for the next mouse message.
- **Row 23 needs no code** (the press lands on an affordance already painted Hand, and promotion
  goes straight into `UpdateConnection`), and **row 32** reaches each host through the hover pass
  rather than a second host list.
- **Row 14 covers the border and caption bands only.** A selected annotation's interior reads
  `Idle` at rest, as the row states.
