# NodeGraph Spec 5 — a configurable graph

Three changes, one design: connections started from somewhere other than four fixed ports,
non-box nodes that shrink to their content, and a configuration surface that lets a consumer app
choose which kind of diagram tool NodeGraph behaves like.

They are specified together because the third is the spine the first two plug into. Each feature
adds options; designing the surface without its first real consumers would produce a surface that
does not fit them.

> Revised after **two** adversarial review passes. The first draft stood on three wrong premises
> — a configuration surface of "eight properties" that is really twenty-two, an "already exists"
> story for labels and snap targets that misread what exists, and a phase 4 whose consumer's code
> contradicts the preset meant to validate it. The second pass found a blocker in the fix for the
> third of those: the JSON compatibility rule protected old documents by corrupting new ones.
> Every correction is folded in below; both passes' findings are listed in the appendix so the
> reasoning is not lost.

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
| RScript connect mode | `Center` | The script canvas switches over. Its four-side ports stay — they still anchor every `Fixed` edge; only their role as press targets ends. |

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

- Configuration is not eight properties. It is **twenty-two**. Beyond `AutoPan`,
  `CanvasDragMode`, `AlignmentGuides`, `SnapToGrid`, `SnapGrid`, `ConnectionLineRouting`,
  `IsValidConnection` and `FitViewOnLoad`, the control also exposes `HandleVisibility`,
  `DetailFloor`, `MinZoom`, `MaxZoom`, `SpreadStepEdges`, `Interactive`, `RouteAroundObstacles`,
  `BundleFanIn`, `CorridorMargin`, `ShowMinimap`, `ShowZoomControls`, `CanvasContextMenu`,
  `Background` and `BackgroundGap` (`NodeGraph.Background.cs:29, 42`). The modder sets most of
  them, `Background` included (`ScriptGraphView.cs:231-261`, `Background` at `:243`).

  The first revision said nineteen and missed `Background`/`BackgroundGap` — the same
  undercount, one iteration later. The lesson is recorded rather than the number alone: enumerate
  by reading every `NodeGraph.*.cs` partial for public settable members, not by pattern-matching
  auto-properties, because several of these are properties with bodies.

## 1. The options spine

`GraphOptions` becomes the configuration root.

| Group | Holds |
| --- | --- |
| `Interaction` | `ConnectMode`, `CenterGripRadius`, `PerimeterHoverBand`, `CanvasDragMode`, `AutoPan`, `AlignmentGuides`, `IsValidConnection`, `Interactive`, `CanvasContextMenu` |
| `Nodes` | `Chrome`, `Padding`, `MinSize`, `LabelPlacement`, `LabelInFootprint`, `HandleVisibility` |
| `Edges` | `Attachment` (default for new nodes), `Routing`, `SpreadStepEdges`, `RouteAroundObstacles`, `BundleFanIn`, `CorridorMargin` |
| `Viewport` | `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, `MinZoom`, `MaxZoom`, `DetailFloor` |
| `Chrome` | `ShowMinimap`, `ShowZoomControls`, `Background`, `BackgroundGap`, panel positions |

`Edges.Routing` is `ConnectionLineRouting` renamed; the forwarder keeps the old name.

**All twenty-two migrate in phase 1**, and the phase gate is that no public settable member
remains on `NodeGraph` without a group behind it. Partial migration is what created the first
draft's contradiction, where `HandleVisibility` appeared in a group while only eight properties
were forwarded — two spellings, no shared backing field, exactly the drift the forwarder rule
exists to prevent.

`MinZoom`/`MaxZoom` keep their coupled validation: both setters route through `SetZoomRange`,
which validates the pair and re-clamps the viewport (`NodeGraph.Viewport.cs:48-78`). The group
form must preserve that, and preset factories set the two together rather than in sequence.

**Resolution rule.** A per-instance property is nullable; `null` inherits the graph default:
`node.Chrome ?? graph.Options.Nodes.Chrome`.

**JSON compatibility rule — schema version 4.** Making an existing property nullable must not
change what an old document means, *and* must survive a write-then-read round trip. Those two
requirements conflict under a single rule, which is why an earlier draft's "absent always means
the historical default" was wrong rather than merely incomplete:

- The writer omits `labelPlacement` when it equals `Inside` (`NodeGraph.Json.cs:168-169`), and
  `TryReadOptional` treats an explicit JSON `null` exactly like an absent key
  (`NodeGraph.Json.cs:622-634`).
- So under "absent means `Inside`", a node with `LabelPlacement = null` inheriting `Below` from
  the n8n preset writes nothing, and reads back as a pinned `Inside` — restyled to a value that
  is neither its rendered one nor the graph default, with its inheritance destroyed. Writing the
  *resolved* value instead preserves pixels but converts every inherited value to an explicit
  one, so later preset changes silently stop applying. Both directions are lossy.

The rule is therefore versioned. `JsonSchemaVersion` goes from 3 to 4 (`NodeGraph.Json.cs:22`).

| Document | Absent or null key means |
| --- | --- |
| version ≤ 3 | the historical default — `labelPlacement` → `Inside`, `edgeAttachment` → `Fixed` |
| version 4 | **inherit** from the graph options |

The writer omits a null (inherited) value and writes every non-null one, including values equal
to a historical default. Old documents keep their exact meaning, new documents round-trip
losslessly, and inheritance survives a save. This applies to the new `chrome`, `padding`,
`minSize` and `labelInFootprint` keys as well as the two existing ones.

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

**Migration.** All twenty-two become forwarding properties onto the groups, marked `[Obsolete]`,
reading and writing the group's backing field — never a parallel copy. **Framework-internal
readers migrate to the groups in the same phase** (`CanvasDragMode` at `Interaction.cs:247`,
`IsValidConnection` at `Connection.cs:65,173`, and the rest); forwarders exist for external
consumers only. Otherwise the framework builds with CS0618 warnings throughout. `NodeGraph.Json`
never touches any of the twenty-two — it serialises viewport, nodes, edges and annotations — so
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
  (`NodeGraph.Connection.cs:41-59`), and a release with no snap target is a no-op (`:162-190`).
  Left as is, clicking the middle of a card — the most natural place to click — would never
  connect and, worse, would bypass the body-press path entirely. So a centre press **selects
  immediately and arms**, exactly as `PressHost` already does (`Interaction.cs:343-353`:
  "Selection is immediate, the drag is not"), promoting to `Connecting` only once the pointer
  leaves the click-tolerance rectangle. Selection stays on **press**, not release — the earlier
  draft said release, which contradicts the machinery it claimed to reuse and would have been a
  behaviour change nobody asked for. The new pending state must also be handled by
  `PruneGesture` (`Interaction.cs:635-654`).
- **Drop targets** already work (see *What already exists*). What is new is `Fixed`-node
  resolution at **both** ends. `Normalise` nulls the handle id only for `Perimeter` nodes
  (`Connection.cs:102-107`), so a synthetic grip pinned on a `Fixed` node records
  `perimeter-in`/`perimeter-out`, resolution fails, and `EndpointFor`
  (`NodeGraph.Perimeter.cs:30-33`) returns null — a dead edge. The target end resolves to the
  node's nearest real handle; **the source end resolves the same way at commit**, toward the
  peer. Fixing only the target, as an earlier draft did, leaves the identical hole at the other
  end. `Center` must not require every node to be `Perimeter`.
- **When the grip is suppressed, the node falls back to `Ports`** — the same fallback
  `PerimeterHover` uses. Without this, a node under about 17 units could be dropped on but never
  connected from.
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
  most of the node. The quantity that must clear the suppression thresholds is therefore the
  **remaining interior core**, `min(w, h) / 2 − band`, not the band itself. Below it the node
  falls back to `Ports`.

**Band geometry is new shape work.** `IShapeGeometry` offers `Outline`, `PerimeterToward`,
`LabelRect` and `DefaultSize` (`Shapes\IShapeGeometry.cs:10-23`) — no containment or
distance-to-outline test. The band test is radial, built on `PerimeterToward`: a point is in-band
when its distance from the centre lies within `[outlineDistance − band, outlineDistance]`. That
is exact for star-convex shapes, which is nearly all of them, and an accepted approximation on
concave art shapes such as `Cloud` and `UmlActor` (corrected in the errata below), where "N units
inside the outline" has no single meaning. Nodes cannot rotate — `GraphNode` has no rotation — so
that case does not arise.

**Press ordering, pinned in full.** The earlier draft pinned the centre disc only against
reconnect, which left three real conflicts. All six resize grips sit on the perimeter
(`NodeGraph.Resize.cs:30-46`), i.e. inside the hover band; a waypoint dragged over a node must
stay grabbable, which the code calls out as its own invariant (`Interaction.cs:327-333`); and the
Ctrl toggle is tested *after* `HandleAt` (`Interaction.cs:337-341`), so a disc covering a third
of the node would swallow Ctrl+click and break deselection. The order is:

```
reconnect → handles → resize grips → waypoint grips
          → centre disc / hover band (unmodified presses only)
          → Ctrl toggle → body
```

Two consequences worth stating: the centre disc and band are skipped when a modifier is held, and
a selected node stays resizable because its grips are tested first. Note the existing
press-ordering comment's rationale does not transfer to `Center` — an edge endpoint sits on the
perimeter, never at the centre — but it does apply to `PerimeterHover`, where band and endpoint
genuinely coincide.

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

**Padding applies to built-in content only.** `GraphNodeHost.PerformLayout` arranges every child
to fill the logical box (`GraphNodeHost.cs:123-129`), so insetting *all* content would squeeze
every consumer-registered template the moment phase 3 lands — including the modder's
`ScriptNodeCard`, whose nodes carry explicit sizes with content laid out to fill them. That would
break the begin.svr visual check in phase 3, before any preset adoption, and directly contradict
risk 2. So `Options.Nodes.Padding` resolves to zero for consumer-registered templates; built-in
templates opt in. A consumer that wants host-applied padding sets `node.Padding` or the graph
default explicitly, which is a deliberate act rather than a silent regression.

With that scoping, chrome genuinely becomes paint-only for built-in content, and consumer content
keeps measuring itself exactly as it does today.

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
- **The per-node override stays on `GraphNodeStyle`**, becoming `LabelPlacement?`. It already
  lives there (`GraphNodeStyle.cs:82-88`) and already serialises inside the `style` object
  (`NodeGraph.Json.cs:168`), so keeping it there leaves the JSON shape untouched and confines the
  change to nullability — which the schema-4 rule above already covers. A new `GraphNode`
  property would split one concept across two objects and two JSON locations.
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

Two more consumers belong on that list, both user-visible. `NodeAt` hit-tests the footprint
(`NodeGraph.Hover.cs:96-112`) and feeds **both hover highlighting and the context menu**
(`Interaction.cs:126-133`) — so a right-click on a caption would report blank canvas, and the
modder offers "create object" precisely on blank canvas (`ScriptGraphView.cs:279-284`), meaning
it would offer to create a node on top of an existing node's label. Node toolbars also anchor off
`EffectiveWidth` (`NodeGraph.Overlay.cs:213`) and would collide with an `Above`/`Below` label.

So a node exposes a **visual bounds** = footprint ∪ label rect, used by the content-bounds
computation behind `FitView` (`NodeGraph.Viewport.cs:255-263`), the minimap
(`GraphMinimap.cs:70-76`), marquee selection, label-edit hit-testing, `NodeAt` for hover and
context, and toolbar anchoring. Layout, routing, collision, edge anchoring, alignment guides,
z-order, annotations and serialisation all keep using the footprint. This is deliberately narrow:
the two-rectangle model was rejected for layout and is reintroduced only where the user can see
the difference. The boundary is testable — every consumer is named here, and adding one is a
spec change rather than a judgement call (corrected in the errata below).

**Files.** New `NodeChrome.cs`; edits to `GraphNodeHost.cs`, `NodeGraph.cs` (`RemeasureContent`,
`MaterialiseContent`, `BuildLabelCard`), `ShapeContent.cs`, `GraphNode.cs`, `NodeGraph.Json.cs`,
`NodeGraph.Viewport.cs` (`FitView`), `GraphMinimap.cs`, `NodeGraph.LabelEdit.cs`.

## 4. The presets

| | n8n | draw.io | UML | RScript |
| --- | --- | --- | --- | --- |
| `ConnectMode` | Ports | PerimeterHover | PerimeterHover | Center |
| `Edges.Attachment` (new-node default) | Fixed | Perimeter | Perimeter | left to the app's per-node logic |
| `Edges.Routing` | Bezier | Step | Step | unchanged |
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
exactly one thing today: `ConnectMode`. (Corrected in the errata below.)

**The app applies its own prefs after the preset factory.** The RScript row pins
`HandleVisibility = OnHover`, but the modder maps a live user pref that can be `Always`
(`ScriptGraphView.cs:189-190`, `ScriptCanvasPrefs.cs:80`), and the same holds for `Background`,
link style and chrome. Phase 4 assigns the preset first and then re-applies the canvas prefs, or
it silently overrides settings the user chose.

## Testing

- **Options resolution** — `null` inherits, per-instance wins, each preset factory produces its
  documented values, and no public settable member remains on `NodeGraph` without a group behind
  it (assertable by reflection, which is what makes the phase-1 gate real rather than a promise).
- **JSON versioning** — a v3 document's absent `labelPlacement` still loads as `Inside`; a v4
  document round-trips an inherited (null) value as still inherited; and a v4 node whose value
  equals a historical default survives write-then-read as explicit, not inherited.
- **Connect modes** — centre press selects and arms rather than connecting, a 20-unit node keeps
  a draggable margin, suppression fires on both the graph-unit and screen-projected thresholds,
  a `Center` edge between two `Fixed` nodes is live at **both** ends, stacked nodes resolve by
  z-order, a selected node stays resizable under `PerimeterHover`, Ctrl+click still toggles
  membership inside the centre disc, and a waypoint over a node centre stays grabbable.
- **Padding scope** — a consumer-registered template's size is unchanged by phase 3; a built-in
  one keeps its current size through the padding move plus template strip.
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

## Errata — corrections found during phase 4

The phase 4 preset table above assigns `Edges.Attachment` per preset. **That option was not built,
and the row is struck.** Attachment stays what it is: a per-node property (`GraphNode.EdgeAttachment`)
that the shape builders set for every shape node they create and that the modder varies at runtime.

The reasoning is recorded in full in the phase 4 plan
(`docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase4-presets-showcase-adoption.md`,
"The one genuinely open design call, settled"). In short: phase 2's `EffectiveConnectMode` already
gives `PerimeterHover` nodes whole-body drop targets and both-ends handle resolution without it; the
shape nodes draw.io and UML diagrams are made of already carry `Perimeter`; and real inheritance
means nullable `EdgeAttachment` through fourteen production read sites — five of them on the modder's
routing hot path — plus a JSON bump to schema 5 with its own compatibility table. That is a phase, not
a table row, and it should be spent when a consumer actually needs perimeter anchoring by default on
nodes that are not shapes.

Three further phase 4 decisions on top of section 4, all recorded in that plan:

- The RScript preset also sets `Interaction.CenterGripRadius = 8`. At the default 12 the disc claims
  two thirds of a 36-unit script card and leaves a drag margin of 2–6 screen pixels across the whole
  working zoom band, which would make positioning — compiled semantics on that canvas — unreachable.
- `GraphNode.Padding` now reaches a consumer-registered template when written per node, while the
  graph default still resolves to zero for one. This resolves the contradiction between this spec's
  findings table and its section-3 body in favour of the body, without letting any preset squeeze a
  consumer's content.
- The draw.io preset also sets `Interaction.AlignmentGuides = true`. That equals the framework's own
  default, but `DrawIo()` documents alignment guides as part of what makes it draw.io, and a preset
  writes every value its documented configuration names even when it happens to match today's
  default. `Uml()` shares draw.io's connect mode, routing and label placement but not this line, and
  leaves the value where it already sits.

Two further corrections to this spec's own text, found while implementing this phase:

- **The concave-shape caveat above is half wrong.** Section 3 calls the perimeter hover band's radial
  test "exact for star-convex shapes... and an accepted approximation on concave art shapes such as
  `Cloud` and `UmlActor`." The `UmlActor` half does not hold and is struck; the `Cloud` half stands.
  `UmlActorGeometry` (`Shapes/UmlShapes.cs`) overrides only `Outline()` — the stick figure it paints —
  and `LabelRect()`. It does not override `PerimeterToward` (not `virtual` on `PolygonGeometry`, so it
  cannot be), and its own `Vertices()` returns the plain bounding rectangle, the same four corners
  every ordinary rectangular shape returns. The inherited `PolygonGeometry.PerimeterToward` therefore
  runs its ray test against that rectangle, never against the figure, so the band test on an actor is
  exact, not approximate — the concavity exists only in what is painted, never in what an edge attaches
  to. `CloudGeometry` (`Shapes/CurvedShapes.cs`) is genuinely different: its `Vertices()` is a lobed,
  non-convex 72-point polygon, and the type's own doc comment states that the outline and the perimeter
  are the same curve, so the approximation this caveat describes is real there.
- **The visual-bounds consumer list grew from six to eight.** Section 3 names six consumers of a
  node's visual bounds and states that "adding one is a spec change rather than a judgement call."
  Phase 4 added two, each already reflected in `VisualBounds`'s own doc comment
  (`NodeGraph.NodeMetrics.cs`): viewport culling, so a node scrolled toward the canvas edge does not
  have its still-on-screen caption culled along with an off-screen footprint (`GraphNodeHost.cs`); and
  press selection, so a left click landing on an outside caption selects the node it belongs to instead
  of falling through to arm a marquee (`NodeGraph.Interaction.cs`). The list above now reads eight,
  matching the code.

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
5. **The script canvas's four-side ports stay.** RScript moving to `Center` ends their role as
   *press targets*, nothing more. They still anchor every `Fixed` edge — `EndpointFor` resolves
   them (`NodeGraph.Perimeter.cs:30-33`) and `RouteEdges` reassigns their ids from card positions
   after every command (`ScriptGraphProjection.cs:83-90, 634-637`). Removing them would force
   Perimeter attachment everywhere, changing anchoring, routing and the very baselines risk 2
   says must not move. An earlier draft left this as an open phase 4 decision, which invited
   exactly the wrong answer.

## Phases

1. **Options spine** — all twenty-two properties into groups, internal readers migrated,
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

Two adversarial review passes. The second pass's findings, which changed the design again:

| Finding | Resolution |
| --- | --- |
| **Blocker.** The "absent key means the historical default" rule is lossy on write-then-read: the writer omits a default-valued key and the reader treats explicit null as absent, so an inherited value saves as nothing and reloads as pinned | Versioned instead: `JsonSchemaVersion` → 4; v≤3 absent means the historical default, v4 absent or null means inherit, the writer omits null |
| Twenty-two properties, not nineteen — `Background`/`BackgroundGap` missed, the same undercount one iteration later | Count corrected, both added to `Chrome`, and the phase-1 gate restated as "no public settable member without a group behind it" |
| Host padding would squeeze every consumer template, breaking begin.svr in phase 3 before any preset adoption | Padding resolves to zero for consumer-registered templates; built-in templates opt in |
| The `Fixed`-node dead edge was fixed on the target side only; the source side has the identical hole | Both ends resolve to a real handle at commit |
| Press ordering was pinned only against reconnect, leaving resize grips, waypoint grips and the Ctrl toggle in conflict | Full order pinned; centre disc and band skipped for modified presses |
| The visual-bounds split leaks: `NodeAt` feeds hover *and* the context menu, and toolbars anchor off the footprint | Both added to the visual-bounds consumers; the full list is now exhaustive by construction |
| `PerimeterHover` band geometry is unscoped shape work, undefined on concave shapes | Radial band test specified, with concave shapes an accepted approximation |
| "A plain release selects" contradicts `PressHost`, which selects on press | Corrected to select on press; `PruneGesture` coverage noted |
| `Center` had no stated fallback when the grip is suppressed | Falls back to `Ports`, matching `PerimeterHover` |
| Removing the modder's four-side ports would move the baselines risk 2 protects | Risk 5 rewritten: the ports stay, only their role as press targets ends |
| The RScript preset would override live user prefs | Phase 4 applies prefs after the preset factory |
| `MinZoom`/`MaxZoom` have coupled validation via `SetZoomRange` | Preserved in the group form; presets set both together |
| `PerimeterHover` suppression measures the wrong quantity | The interior core, `min(w,h)/2 − band`, not the band |

The first pass raised nineteen findings. Those that changed the design:

| Finding | Resolution |
| --- | --- |
| Config surface is far larger than eight; `HandleVisibility` would drift | All of it migrates in phase 1 (count corrected again in pass two) |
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
