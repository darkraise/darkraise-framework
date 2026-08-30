# NodeGraph Spec 5 — a configurable graph

Three changes, one design: connections started from a node's centre rather than its ports,
non-box nodes that shrink to their content, and a configuration surface that lets a consumer
app choose which kind of diagram tool NodeGraph behaves like.

They are specified together because the third is the spine the first two plug into. Each new
feature adds options; designing the options surface without its first two real consumers would
produce a surface that does not fit them.

## Goals

- A node can be connected by dragging from a ring at its centre, with the edge anchoring
  wherever on the outline faces the peer, instead of at one of four fixed ports.
- A node without box chrome occupies only the area its content needs. An icon-only node
  becomes a tight square rather than a card-sized rectangle with an invisible border.
- Graph, node and edge behaviour is configurable by the consumer, and four presets ship:
  n8n-like, draw.io-like, UML, and RScript.

## Framing decisions

These were settled before design and drive everything below.

| Decision | Choice | Why |
| --- | --- | --- |
| Scope | One spec, phased plan | The features are coupled through the options surface. |
| Audience | The framework is a product; presets ship | Generality is the requirement, not speculative. |
| Connect model | Per-graph `ConnectMode`: `Ports` or `Center` | One model live at a time keeps hit-testing and the hover affordance unambiguous. |
| Node footprint | Content only; an outside label is paint-only | Tightest packing. The consequence — captions can be overdrawn by edges — is accepted. |
| Options API | Grouped object, preset factories, nullable per-instance overrides | Discoverable and extensible; presets stay inspectable rather than opaque. |
| Repo scope | Framework **and** the modder adopts the RScript preset | The RScript preset only earns its place if a real app uses it. |
| RScript connect mode | `Center` | The script canvas switches over; its four-side ports become redundant there. |

## What already exists

Three pieces of the intended behaviour are already in the codebase, which shrinks the work
considerably and dictates where the new code goes.

- **`EdgeAttachment.Perimeter`** already computes "the point on the node's outline facing the
  other end, ignoring handle ids". Dynamic anchoring is built; the interaction to reach it is not.
- **`NodeGraph.Perimeter.cs`** already has `PerimeterGripFor(node, kind)` — "a synthetic handle
  standing for anywhere on the perimeter … so the connection state machine, which pins a source
  handle, can start from one" — plus four cached synthetic compass grips per perimeter node.
  Centre-drag therefore needs a new hit-test, not a new drag state machine.
- **`LabelPlacement { Inside, Below, Above }`** already exists, and maps exactly onto the
  footprint rule chosen here.

What does not exist is any configuration surface. Options today are eight loose properties
scattered across the `NodeGraph.*.cs` partials: `AutoPan`, `CanvasDragMode`, `AlignmentGuides`,
`SnapToGrid`, `SnapGrid`, `ConnectionLineRouting`, `IsValidConnection`, `FitViewOnLoad`.

## 1. The options spine

`GraphOptions` becomes the configuration root, grouped by the concerns the partials already
follow.

| Group | Holds |
| --- | --- |
| `Interaction` | `ConnectMode`, `CenterGripRadius`, `CanvasDragMode`, `AutoPan`, `AlignmentGuides`, `IsValidConnection` |
| `Nodes` | `Chrome`, `Padding`, `MinSize`, `LabelPlacement`, `HandleVisibility` |
| `Edges` | `Attachment`, `Routing`, `Dash`, marker defaults |
| `Viewport` | `SnapToGrid`, `SnapGrid`, `FitViewOnLoad`, zoom bounds |

**Resolution rule, applied everywhere.** A per-instance property is nullable and `null` means
"inherit the graph default": `node.Chrome ?? graph.Options.Nodes.Chrome`. This extends the
idiom `GraphNodeStyle` already uses, where every colour is nullable and resolves to the theme
at paint time.

**Presets are factories, not modes.** `GraphOptions.N8n()`, `.DrawIo()`, `.Uml()` and
`.RScript()` each return a fully populated, mutable `GraphOptions`. Assigning one and then
overriding two fields is the expected usage; nothing hides behind an enum the consumer cannot
inspect.

**Change propagation** reuses the `Changed` callback `GraphNodeStyle` already wires into
`GraphNode`. Options groups notify the control, which invalidates and re-measures affected
nodes. Nothing repaints on its own in a retained tree, so this has to be explicit.

**Migration.** The eight existing control properties become forwarding properties onto the new
groups, marked `[Obsolete]` with a message naming the replacement. They read and write the same
backing field on the options group — never a parallel copy — so the two spellings cannot drift.
Nothing breaks for existing callers, including `NodeGraph.Json`, and the compiler points every
consumer at the new home.

**Files.** New `Controls/NodeGraph/Options/`: `GraphOptions.cs`, `GraphInteractionOptions.cs`,
`GraphNodeOptions.cs`, `GraphEdgeOptions.cs`, `GraphViewportOptions.cs`, `GraphPresets.cs`. The
eight properties stay where they are, as forwarders.

## 2. Centre-drag connect

Live only when `Options.Interaction.ConnectMode == Center`.

- **`CenterGripAt(x, y)`** in a new `NodeGraph.CenterGrip.cs`, beside the existing `HandleAt`.
  It resolves a hit to the node's synthetic perimeter grip and hands that to `BeginConnection`,
  which is unchanged.
- **The hover ring** is painted through the existing overlay and hover path, governed by the
  `HandleVisibility` option that already distinguishes `OnHover` from `Always`. Hit-testing
  stays independent of painting, the rule `GraphHandleVisibility` already documents.
- **`FindSnapTarget` gains a `Center` branch.** The drop target is the node under the pointer,
  resolved to its perimeter grip, rather than the nearest counter-handle within
  `ConnectionRadius`. The whole node body becomes a drop target instead of four 20-unit discs,
  which is the usability win of this mode.
- **The four compass grips stop being offered as start points** in `Center` mode. They remain
  as the internal anchoring mechanism.

**Connect versus move.** The centre disc starts a connection while the rest of the body drags
the node. That works for a 200-unit card and fails for a 20-unit icon, where the disc would
swallow the node and it could never be moved — and section 3 exists precisely to produce nodes
that small. The rule:

```
gripRadius = min(Options.Interaction.CenterGripRadius,
                 0.35 × min(node.Width, node.Height))
```

When that radius falls below 6 graph units the grip is suppressed entirely and the node connects
by dragging from its perimeter edge instead — at that size the disc is neither reliably hittable
nor leaves a margin to grab. Six is a starting value, pinned by a test rather than tuned by eye;
the test that matters asserts a 20-unit node still has a draggable margin. A modifier key to
disambiguate was rejected: undiscoverable, and neither draw.io nor n8n needs one.

**Press ordering.** The centre disc is checked *after* the edge-endpoint reconnect test, for
the same reason the existing handle check is: an edge endpoint sits at the same point as a
node's connection handle, and without that ordering a drag on an edge end would start a fresh
connection instead of repointing the edge.

**Out of scope.** Dropping on empty canvas cancels, as today. n8n opens a node picker there;
that is a separate feature with its own UI surface.

**Files.** New `NodeGraph.CenterGrip.cs`; edits to `NodeGraph.Interaction.cs` (press ordering),
`NodeGraph.Connection.cs` (snap branch), `NodeGraph.Hover.cs` and `NodeGraph.Overlay.cs` (ring).

## 3. Content-fitting non-box nodes

**Where the bug is.** `RemeasureContent` sets `MeasuredWidth/Height` from
`host.Children[0].Measure(...)` — the content control measures itself, padding included. Chrome
is a paint-time decision, but the size was baked into the content long before paint, so hiding
the border cannot shrink the node. Fixing this inside each template would correct only the
built-in ones and leave every custom template wrong, the modder's `ScriptNodeCard` included.

**So padding moves out of the content and onto the host.** `GraphNodeHost` insets its child by
a resolved padding, and the footprint becomes:

```
footprint        = clamp(measuredContent + 2 × resolvedPadding, resolvedMinSize)
resolvedPadding  = node.Padding ?? Options.Nodes.Padding
resolvedMinSize  = node.MinSize ?? Options.Nodes.MinSize
```

This is the load-bearing choice of the section. Because the host applies the padding rather
than the template, it works identically for built-in shapes and for arbitrary consumer content,
and chrome genuinely becomes paint-only. An icon-only node with `Chrome.None`, near-zero
padding and a small `MinSize` collapses to a tight square around its glyph.

**`NodeChrome` is `Box` and `None` only.** Fill, stroke, dash and corner radius are already
per-node on `GraphNodeStyle`; `Outline` and `Fill` chrome variants would duplicate that surface.
`Box` resolves to the theme's card padding and today's `20 × 20` minimum, preserving current
sizing. `None` resolves to zero padding and a `0 × 0` minimum, so content alone decides the
footprint — an icon-only node ends up exactly the icon's measured size. Both are options, so a
preset or a node can override either.

**Labels.** `LabelPlacement.Inside` keeps the label within the measured content, so it counts
toward the footprint. `Below` and `Above` move it out: the graph paints it relative to the
footprint, and layout, routing, collision and hit-testing never see it. Because this is
per-node with a graph default, the UML preset sets `Inside` and gets labelled boxes back
without a second mechanism.

**Accepted consequences.**

- Captions can be overdrawn by edges. This is the trade the footprint decision selected.
- Small nodes are smaller click targets. Selection and hover chrome paint *outside* the
  footprint so they stay visible without inflating it.
- Every existing graph's node sizes change the moment padding moves to the host.

**Files.** New `NodeChrome.cs`; edits to `GraphNodeHost.cs` (inset and bounds), `NodeGraph.cs`
(`RemeasureContent`, `MaterialiseContent`), `GraphNode.cs` (nullable `Chrome`, `Padding`,
`MinSize`), and the label paint path. `NodeGraph.Json` gains the new per-node properties.

## 4. The presets

| | n8n | draw.io | UML | RScript |
| --- | --- | --- | --- | --- |
| `ConnectMode` | Ports | Center | Center | Center |
| `Edges.Attachment` | Fixed | Perimeter | Perimeter | Perimeter |
| `Edges.Routing` | Bezier | Orthogonal | Orthogonal | existing RScript routing |
| `Nodes.Chrome` | Box | Box | Box | Box or None, per the canvas pref |
| `LabelPlacement` | Below | Inside | Inside | Below for icon, Inside for box |
| `HandleVisibility` | Always | OnHover | OnHover | OnHover |
| `SnapToGrid` | on | on | on | off |

n8n falling out as "icon box with the name beneath" is corroboration for the label-outside
model: that is the shape the model exists to express.

Options are app configuration and are not serialised by `NodeGraph.Json`; per-node overrides
are.

## Testing

- **Options resolution** — `null` inherits, per-instance overrides win, and each preset factory
  produces its documented values.
- **Centre grip** — hit-test tests including the degradation rule, specifically that a 20-unit
  node retains a draggable margin. That is the case most likely to regress.
- **Footprint** — padding and clamp arithmetic for both built-in and custom content, plus one
  test asserting an outside label is absent from the footprint.
- **Showcase** — one sample per preset, which is also how the presets get looked at rather than
  merely asserted.
- **Round-trip** — `NodeGraph.Json` for the new per-node properties.
- **Regression** — the existing framework suite, and in the modder the begin.svr visual check
  followed by the arrange corpus.

Note for whoever runs the full framework suite: six tests fail under full-suite load and pass
in isolation (`StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`,
`NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, three `CalendarRangeFocusTests`,
and `ClipboardTests.SetHtml`). They are pre-existing and load-sensitive. A/B against a stashed
baseline at the same load before attributing any of them to this work.

## Risks

1. **Footprint churn.** Moving padding to the host changes every node's size, so framework
   layout expectations and the modder's pinned corpus baselines both move. The re-pin must be
   done with the begin.svr visual check first, and a mechanical baseline update must not be
   allowed to paper over a real layout regression.
2. **Two spellings during the forwarder period.** Mitigated by forwarders sharing the options
   group's backing field.
3. **Tuned constants assume today's node sizes.** `IndexedValidationCutoff = 32` and the
   compactor's `128f` grid cell were chosen against current dimensions; smaller nodes may shift
   what they mean. Worth a look during phase 3 rather than a surprise later.
4. **Redundant ports in the script canvas.** RScript moving to `Center` leaves the recently
   added four-side ports unused there. Whether to remove them is a decision for phase 4, not a
   silent deletion.

## Phases

1. **Options spine** — groups, resolution, preset scaffolding, `[Obsolete]` forwarders. No
   behaviour change; the existing suite must stay green unchanged.
2. **Centre-drag connect** — hit-test, hover ring, snap branch, degradation rule.
3. **Content-fitting nodes** — host padding, footprint, chrome, label placement. Framework
   layout expectations re-pinned here.
4. **Presets, showcase, and the modder migration** — four preset factories, one sample each,
   the script canvas onto the RScript preset, and the arrange corpus baselines re-pinned.
