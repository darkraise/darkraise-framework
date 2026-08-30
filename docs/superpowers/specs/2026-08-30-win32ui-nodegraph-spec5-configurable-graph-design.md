# NodeGraph Spec 5 — a configurable graph

Three changes, one design: connections started from somewhere other than four fixed ports,
non-box nodes that shrink to their content, and a configuration surface that lets a consumer app
choose which kind of diagram tool NodeGraph behaves like.

They are specified together because the third is the spine the first two plug into. Each feature
adds options; designing the surface without its first real consumers would produce a surface that
does not fit them.

> Revised after an adversarial review. The first draft stood on three wrong premises — a
> configuration surface of "eight properties" that is really nineteen, an "already exists" story
> for labels and snap targets that misread what exists, and a phase 4 whose consumer's code
> contradicts the preset meant to validate it. Every correction is folded in below; the review
> findings are listed in the appendix so the reasoning is not lost.

## Goals

- A node can be connected without aiming at one of four fixed ports, with the edge anchoring
  wherever on the outline faces the peer.
- A node without box chrome occupies only the area its content needs. An icon-only node becomes
  a tight square rather than a card-sized rectangle with an invisible border.
- Graph, node and edge behaviour is configurable by the consumer, and four presets ship.

## Framing decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Scope | One spec, phased plan | The features are coupled through the options surface. |
| Audience | The framework is a product; presets ship | Generality is the requirement, not speculative. |
| Connect model | Per-graph `ConnectMode`: `Ports`, `Center`, `PerimeterHover` | Three real interaction families. One live at a time keeps hit-testing unambiguous. |
| Node footprint | Content only by default; an outside label is paint-only | Tightest packing, with `LabelInFootprint` to opt back in. |
| Label in layout | Opt-in `LabelInFootprint` | The modder already reserves caption space by hand; the framework must be able to express that. |
| Options API | Grouped object, preset factories, nullable per-instance overrides | Discoverable and extensible; presets stay inspectable. |
| Repo scope | Framework, plus a **narrowed** modder adoption | The modder takes the options spine and `Center`; it keeps its own sizing and labels. |
| RScript connect mode | `Center` | The script canvas switches over; its four-side ports become redundant there. |

## What already exists

Verified against the code, because the first draft got this wrong and a spec built on a false
premise is the most expensive failure mode here.

**True, and load-bearing:**

- `EdgeAttachment.Perimeter` computes the outline point facing the peer — `EndpointFor` /
  `AimPointFor`, `NodeGraph.Perimeter.cs:23-63`.
- `PerimeterGripFor(node, kind)` is a synthetic "anywhere on the perimeter" handle the connection
  state machine can start from, with four cached compass grips per node —
  `NodeGraph.Perimeter.cs:68-102`. **Centre-drag needs a new hit-test, not a new drag state
  machine.**
- **The whole-body drop target already ships.** `FindSnapTarget` already resolves a drop anywhere
  inside a Perimeter node's box to `PerimeterGripFor` — `NodeGraph.Connection.cs:121-129` via
  `InsideNode`. This is keyed on per-node `EdgeAttachment`, not on the new `ConnectMode`. Do not
  budget for it as new work.
- `GraphNodeStyle` uses nullable-resolves-to-theme with a `Changed` callback —
  `GraphNodeStyle.cs:13, 90-96`. The options groups extend this idiom.

**True but incomplete, and the difference matters:**

- `LabelPlacement { Inside, Below, Above }` exists, but it is **non-nullable, lives on
  `GraphNodeStyle`, and is shape-only** — consumed by `IShapeGeometry.LabelRect` and
  `ShapeContent.cs:130`. Card and template nodes have **no graph-side label paint path at all**:
  `BuildLabelCard` puts the name *inside* the content (`NodeGraph.cs:104-114`). Outside labels
  for template nodes are therefore **new machinery**, not an edit.
- `MinWidth`/`MinHeight` (`GraphNode.cs:346-349`) is a **resize-gesture floor**
  (`NodeGraph.Resize.cs:203-209`), not a measurement floor, and is always serialised.

**False in the first draft:**

- Configuration is not eight properties. It is nineteen. Beyond `AutoPan`, `CanvasDragMode`,
  `AlignmentGuides`, `SnapToGrid`, `SnapGrid`, `ConnectionLineRouting`, `IsValidConnection` and
  `FitViewOnLoad`, the control also exposes `HandleVisibility`, `DetailFloor`, `MinZoom`,
  `MaxZoom`, `SpreadStepEdges`, `Interactive`, `RouteAroundObstacles`, `BundleFanIn`,
  `CorridorMargin`, `ShowMinimap`, `ShowZoomControls` and `CanvasContextMenu` — all of which the
  modder sets (`ScriptGraphView.cs:231-261`).

## 1. The options spine

`GraphOptions` becomes the configuration root.

| Group | Holds |
| --- | --- |
| `Interaction` | `ConnectMode`, `CenterGripRadius`, `PerimeterHoverBand`, `CanvasDragMode`, `AutoPan`, `AlignmentGuides`, `IsValidConnection`, `Interactive`, `CanvasContextMenu` |
| `Nodes` | `Chrome`, `Padding`, `MinSize`, `LabelPlacement`, `LabelInFootprint`, `HandleVisibility` |
| `Edges` | `Attachment` (default for new nodes), `Routing`, `SpreadStepEdges`, `RouteAroundObstacles`, `BundleFanIn`, `CorridorMargin` |
| `Viewport` | `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, `MinZoom`, `MaxZoom`, `DetailFloor` |
| `Chrome` | `ShowMinimap`, `ShowZoomControls`, panel positions |

**All nineteen migrate in phase 1.** Partial migration is what created the first draft's
contradiction, where `HandleVisibility` appeared in a group while only eight properties were
forwarded — two spellings, no shared backing field, exactly the drift the forwarder rule exists
to prevent.

**Resolution rule.** A per-instance property is nullable; `null` inherits the graph default:
`node.Chrome ?? graph.Options.Nodes.Chrome`.

**JSON compatibility rule.** Making an existing property nullable must not change what an old
document means. The reader maps an **absent** key to its historical default, never to null:
absent `labelPlacement` → `Inside`, absent `edgeAttachment` → `Fixed` (`NodeGraph.Json.cs:168,
397, 419`). `null` — inherit — arises only from code that deliberately leaves a property unset.
Without this rule, opening an existing document under a preset whose default differs would
silently restyle it.

**`Edges.Attachment` is a default for new nodes, not a graph-wide override.** Attachment is
per-**node** (`GraphNode.EdgeAttachment`), and the modder switches it per node at runtime —
Perimeter for radial nodes, Fixed otherwise (`ScriptGraphProjection.cs:605-607`). A preset that
forced it graph-wide would break that.

**Presets are factories, not modes.** `GraphOptions.N8n()`, `.DrawIo()`, `.Uml()` and
`.RScript()` each return a populated, mutable `GraphOptions`.

**Change propagation** reuses the `Changed` callback idiom. Critical constraint: the migrated
properties keep their **exact current semantics**, including which ones do not invalidate. This
codebase pins invalidation counts in tests (`NodeMovedCountForTests`, `HandlePaintCountForTests`),
so wiring propagation indiscriminately would fail them and would be a real behaviour change in a
phase that claims none.

**Migration.** All nineteen become forwarding properties onto the groups, marked `[Obsolete]`,
reading and writing the group's backing field — never a parallel copy. **Framework-internal
readers migrate to the groups in the same phase** (`CanvasDragMode` at `Interaction.cs:247`,
`IsValidConnection` at `Connection.cs:65,173`, and the rest); forwarders exist for external
consumers only. Otherwise the framework builds with CS0618 warnings throughout. `NodeGraph.Json`
never touches any of the nineteen — it serialises viewport, nodes, edges and annotations — so
there is no serialisation concern here.

**Files.** New `Controls/NodeGraph/Options/`: `GraphOptions.cs`, `GraphInteractionOptions.cs`,
`GraphNodeOptions.cs`, `GraphEdgeOptions.cs`, `GraphViewportOptions.cs`, `GraphChromeOptions.cs`,
`GraphPresets.cs`.

## 2. Connect modes

`ConnectMode` has three members. `Ports` is today's behaviour, unchanged.

### `Center`

A ring at the node's centre, painted on hover per `HandleVisibility`.

- **`CenterGripAt(x, y)`** in a new `NodeGraph.CenterGrip.cs`. It resolves **against the pressed
  host's node only**, not by scanning every node. A global scan in the style of `HandleAt` would
  let a large node's centre, lying beneath a small node stacked on it, steal a press aimed at the
  small node.
- **Press arms, it does not connect.** `BeginConnection` currently enters `Connecting` on press
  (`NodeGraph.Connection.cs:41-59`), and a release with no snap target is a no-op
  (`:162-190`), while node selection happens only on the body-press path
  (`Interaction.cs:343-344`). Left as is, clicking the middle of a card — the most natural place
  to click — would neither select nor connect. So a centre press arms like `PressPending` and
  promotes to `Connecting` only past the drag threshold; a plain release selects the node.
- **Drop targets** already work (see *What already exists*). What is new: when the target node's
  attachment is `Fixed`, snap to its nearest real handle rather than the synthetic perimeter grip.
  Without this, `Normalise` records `perimeter-in`/`perimeter-out` on a Fixed node
  (`Connection.cs:102-107`), `ResolveTargetHandle` fails and `EndpointFor` returns null — a dead
  edge. `Center` must not require every node to be `Perimeter`.
- **Stacked nodes** resolve by z-order. `HandleAt` iterates `Nodes` in reverse
  (`EdgeRendering.cs:893`) while `FindSnapTarget` iterates forward and returns the first
  container (`Connection.cs:116-129`); neither consults `ZIndex`. Whole-body targets make this
  visible, so both are brought onto the host sort order.

**Connect versus move.** The centre disc starts a connection while the rest of the body drags the
node:

```
gripRadius = min(Options.Interaction.CenterGripRadius,
                 0.35 × min(node.EffectiveWidth, node.EffectiveHeight))
```

`EffectiveWidth`/`EffectiveHeight`, not `Width`/`Height` — the latter are `float?` and null for
auto-sized nodes.

Suppression has **two** conditions, because the radius is in graph units while hittability is a
screen property. The grip is suppressed when the radius falls below 6 graph units, **or** when
its screen projection (`radius × zoom`) falls below 4 pixels. Without the second test, at the
modder's `MinZoom = 0.05` (`ScriptGraphView.cs:265`) a 36-unit node's grip is under one screen
pixel: invisible, unhittable, and yet still a connect trap on the exact centre pixel. Both
thresholds are starting values pinned by tests, and the test that matters asserts a 20-unit node
retains a draggable margin.

### `PerimeterHover`

draw.io's model, and the reason it exists: in the real tool **the body always moves the shape**,
and connections start from a hover band along the outline. A centre disc swallowing 35% of a
shape would feel wrong to anyone who uses it.

- A hover band of `Options.Interaction.PerimeterHoverBand` graph units inside the outline shows
  connect affordances; a press inside the band starts a connection, a press anywhere else drags.
- Drop-target and attachment resolution are shared with `Center`.
- Because the band hugs the outline, the small-node problem inverts: on a tiny node the band is
  most of the node. The same suppression thresholds apply, falling back to `Ports`.

**Press ordering.** The centre disc and hover band are checked after the edge-endpoint reconnect
test. Note the existing comment's rationale does *not* transfer: an edge endpoint sits on the
node's perimeter, never at its centre. For `Center` the ordering is merely harmless; for
`PerimeterHover` it is genuinely required, since band and endpoint do coincide.

**Out of scope.** Dropping on empty canvas cancels, as today. Self-connections stay banned
(`IsStructurallyValid`, `Connection.cs:157`), so the draw.io preset will refuse self-loops that
the real tool accepts.

**Files.** New `NodeGraph.CenterGrip.cs` and `NodeGraph.PerimeterHover.cs`; edits to
`NodeGraph.Interaction.cs`, `NodeGraph.Connection.cs`, `NodeGraph.Hover.cs`,
`NodeGraph.Overlay.cs`.

## 3. Content-fitting non-box nodes

**Where the bug is.** `RemeasureContent` sets `MeasuredWidth/Height` from
`host.Children[0].Measure(...)` (`NodeGraph.cs:127-129`), and the built-in template bakes
`Padding(Tokens.ContainerPadding)` into the content itself (`NodeGraph.cs:106`). Chrome is a
paint-time decision but size was fixed long before paint, so hiding a border cannot shrink a node.

**Padding moves out of the content and onto the host.** `GraphNodeHost` insets its child, and:

```
footprint        = clamp(measuredContent + 2 × resolvedPadding, resolvedMinSize)
resolvedPadding  = node.Padding ?? Options.Nodes.Padding
resolvedMinSize  = node.MinSize ?? Options.Nodes.MinSize
```

Because the host applies padding rather than the template, this works for built-in shapes and
arbitrary consumer content alike, and chrome genuinely becomes paint-only.

**This only preserves current sizing if template-internal padding is stripped in the same phase.**
`BuildLabelCard` and `ShapeContent` must lose their internal padding as part of phase 3, or every
node is padded twice. The first draft claimed both "preserves current sizing" and "every node's
size changes"; the truth is that Box sizing is preserved *exactly because of* that coordinated
strip, and it is a required part of the phase rather than an afterthought.

**`MinSize` versus `MinWidth`/`MinHeight`.** These are different floors: `MinWidth`/`MinHeight`
bound the resize gesture, `MinSize` bounds measurement. They stay separate, and `MinSize`
defaults such that today's behaviour is unchanged. Serialisation of `MinWidth`/`MinHeight` is
untouched.

**`NodeChrome` is `Box` and `None` only.** Fill, stroke, dash and corner radius already live on
`GraphNodeStyle`. `Box` resolves to the theme's card padding; `None` to zero padding and a `0 × 0`
minimum, so content alone decides — an icon-only node ends up exactly its icon's measured size.

**Labels.** `LabelPlacement.Inside` keeps the label within measured content. `Below`/`Above` move
it out, where by default layout, routing, collision and hit-testing do not see it.
`Options.Nodes.LabelInFootprint` opts back in, growing the footprint to include the caption —
which is what the modder does by hand today (`ScriptCardMetrics.cs:74-88`).

Two caveats recorded honestly:

- Outside labels for **template** nodes are new machinery, not an edit (see *What already
  exists*). Today only shapes have a graph-side label path.
- The modder places labels `Below` **and `Right`**; the framework enum has no `Right`
  (`ScriptCanvasPrefs.cs:26, 64`). Closing that gap is deferred until the modder actually adopts
  framework labels — which, per the narrowed phase 4, is not in this project.

**Visual bounds versus footprint, for view-fitting only.** An outside label is invisible to
layout by design, but making it invisible to *everything* breaks things the user sees: `FitView`
uses `X..X+EffectiveWidth` (`Viewport.cs:255-263`), so bottom-row captions clip off-screen at
fit — precisely the state `FitViewOnLoad` produces; the minimap draws `EffectiveWidth/Height`
boxes (`GraphMinimap.cs:74-75, 136-137`), so labels vanish from it; and a caption outside its
host cannot be double-clicked to edit, because the press lands on the canvas path
(`Interaction.cs:73-85`).

So a node exposes a **visual bounds** = footprint ∪ label rect, used by `FitView`, `GraphBounds`,
the minimap, marquee selection and label-edit hit-testing, while layout, routing, collision and
edge anchoring keep using the footprint. This is deliberately narrow: the two-rectangle model was
rejected for layout and is reintroduced only where the user can see the difference.

**Files.** New `NodeChrome.cs`; edits to `GraphNodeHost.cs`, `NodeGraph.cs` (`RemeasureContent`,
`MaterialiseContent`, `BuildLabelCard`), `ShapeContent.cs`, `GraphNode.cs`, `NodeGraph.Json.cs`,
`NodeGraph.Viewport.cs` (`FitView`), `GraphMinimap.cs`, `NodeGraph.LabelEdit.cs`.

## 4. The presets

| | n8n | draw.io | UML | RScript |
| --- | --- | --- | --- | --- |
| `ConnectMode` | Ports | PerimeterHover | PerimeterHover | Center |
| `Edges.Attachment` (new-node default) | Fixed | Perimeter | Perimeter | left to the app's per-node logic |
| `Edges.Routing` | Bezier | Orthogonal | Orthogonal | unchanged |
| `Nodes.Chrome` | Box | Box | Box | per the canvas pref |
| `LabelPlacement` | Below | Inside | Inside | unchanged |
| `LabelInFootprint` | false | false | false | true |
| `HandleVisibility` | Always | OnHover | OnHover | OnHover |
| `SnapToGrid` | on | on | on | off |

n8n falling out as "icon box with the name beneath" is corroboration for the label-outside model.

**The RScript row is deliberately conservative.** The script canvas pins explicit `Width`/`Height`
from `ScriptCardMetrics` (`ScriptGraphProjection.cs:71-72`), so content-fitting is inert there;
and it sets attachment per node at runtime, so a blanket `Perimeter` would change anchoring,
routing and therefore the corpus baselines. `LabelInFootprint = true` records intent and matches
what the canvas does by hand, but has no effect while sizes are explicit. The preset changes
exactly one thing today: `ConnectMode`.

## Testing

- **Options resolution** — `null` inherits, per-instance wins, each preset factory produces its
  documented values, and an absent JSON key still means its historical default.
- **Connect modes** — centre press arms rather than connects, plain release selects, a 20-unit
  node keeps a draggable margin, suppression fires on both the graph-unit and screen-projected
  thresholds, a `Center` drop onto a `Fixed` node produces a live edge, and stacked nodes resolve
  by z-order.
- **Footprint** — padding arithmetic for built-in and custom content, an outside label absent
  from the footprint but present in the visual bounds, and `LabelInFootprint` including it in
  both.
- **View** — `FitView` and the minimap include outside labels; a caption is double-clickable.
- **Showcase** — one sample per preset, which is how the presets get looked at rather than merely
  asserted.
- **Regression** — the framework suite, and in the modder the begin.svr visual check followed by
  the arrange corpus.

Note for whoever runs the full framework suite: six tests fail under full-suite load and pass in
isolation (`StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`,
`NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, three `CalendarRangeFocusTests`,
`ClipboardTests.SetHtml`). Pre-existing and load-sensitive — A/B against a stashed baseline at the
same load before attributing any of them to this work.

## Risks

1. **Template-padding strip.** Phase 3 preserves Box sizing only if `BuildLabelCard` and
   `ShapeContent` lose their internal padding in the same change. Miss it and every node is
   padded twice.
2. **The modder's baselines should NOT move.** Because the script canvas keeps explicit sizes and
   per-node attachment, phase 3 and phase 4 should leave `refused`, `identical`, `crossings` and
   `occlusions` unchanged. A shift is therefore a **regression signal, not an expected re-pin** —
   the inverse of what the first draft assumed. Run the begin.svr visual check first regardless.
3. **Phase 1 invalidation semantics.** Wiring `Changed` propagation onto properties that are
   inert auto-properties today would trip pinned invalidation counters and would be a real
   behaviour change in the one phase that claims none.
4. **Tuned constants assume today's node sizes.** `IndexedValidationCutoff = 32`
   (`OrganicBodyCompactor.cs:67`) and the `128f` grid cell there and in `GraphGeometryValidator`
   / `UnifiedEdgeRouter` were chosen against current dimensions. They shift only for consumers
   that actually adopt auto-shrink — not the modder.
5. **Redundant ports in the script canvas.** RScript moving to `Center` leaves the four-side
   ports added in `2d1e049` unused there. Whether to remove them is a phase 4 decision, not a
   silent deletion of recent work.

## Phases

1. **Options spine** — all nineteen properties into groups, internal readers migrated,
   `[Obsolete]` forwarders, preset scaffolding. No behaviour change; invalidation semantics
   preserved exactly.
2. **Connect modes** — `Center` and `PerimeterHover`: hit-tests, arming, hover affordances,
   Fixed-target snapping, z-order resolution, suppression rules.
3. **Content-fitting nodes** — host padding *and* the template-padding strip, chrome, `MinSize`,
   outside-label machinery for template nodes, visual bounds for fit/minimap/label-edit.
4. **Presets, showcase, and the narrowed modder adoption** — four preset factories, one sample
   each, and the script canvas onto the options spine and `ConnectMode.Center`, keeping its own
   sizing and labels.

## Appendix — review findings folded in

An adversarial review of the first draft raised nineteen findings. Those that changed the design:

| Finding | Resolution |
| --- | --- |
| Config surface is nineteen properties, not eight; `HandleVisibility` would drift | All nineteen migrate in phase 1 |
| `LabelPlacement` is non-nullable, shape-only; template nodes have no label path | Recorded as new machinery; per-node override location specified |
| Nullable-inherit would change existing documents' meaning | JSON compatibility rule: absent key → historical default |
| Whole-body drop already ships | Claim corrected; `Center` + `Fixed` dead-edge case specified instead |
| `EdgeAttachment` is per-node, and the modder varies it at runtime | Demoted to a new-node default; RScript preset leaves it alone |
| `MinWidth`/`MinHeight` is a resize floor, not a measure floor | Kept separate from `MinSize` |
| A centre click would select nothing | Press arms; promotes past the drag threshold |
| A global centre-grip scan picks the wrong stacked node | Resolves against the pressed host; z-order for drop targets |
| Grip radius ignores zoom and uses nullable inputs | `Effective*` inputs; screen-projected suppression added |
| Phase 3 would double-pad every template | Template-padding strip made part of the phase |
| Outside labels break fit-view, minimap, marquee, label editing | Visual bounds introduced for those consumers only |
| `[Obsolete]` would flood the framework build | Internal readers migrate in phase 1 |
| draw.io does not use a centre disc | `PerimeterHover` mode added; draw.io and UML use it |
| The modder contradicts the footprint rule and pins sizes | `LabelInFootprint` opt-in; phase 4 narrowed to spine + `Center` |
| Risk "baselines will move" was backwards for the modder | Inverted: a shift is now a regression signal |
