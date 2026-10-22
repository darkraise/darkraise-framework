# NodeGraph Spec 5, Phase 4 — Presets, Showcase, and the Narrowed Modder Adoption

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the four preset factories from stubs into the configurations the spec's table
documents, put one sample on screen for each of them, and move the modder's script canvas onto the
options spine and `ConnectMode.Center` — keeping its own sizing, its own labels, its own four-side
ports, and its arrange baselines exactly where they are.

**Architecture:** `GraphPresets.cs` gains the rows phases 2 and 3 made expressible — connect mode,
label placement, label-in-footprint, chrome — and the two gate tests that pinned "no preset sets
these yet" are replaced by tests that pin the documented values. Four samples in
`Darkraise.Win32UIDemo` then exercise each preset for real: a new n8n-style workflow canvas, the
existing flowchart and UML diagrams adopting draw.io and UML, and the script-canvas demo adopting
RScript as a rehearsal for the modder. `NodeGraphBuilder` learns to take a `GraphOptions` at
construction so a preset cannot be silently overwritten by a later fluent call. The modder then
migrates off the `[Obsolete]` forwarders in one behaviour-free commit and takes the preset in a
second, with the canvas's own settings and the live user prefs applied *after* the preset object is
populated rather than before.

**Tech Stack:** C# 13 / .NET 10 (`net10.0-windows`), `Darkraise.Win32UI`, xUnit
(`Darkraise.Tests`), csharpier (printWidth 130). The modder half is
`D:\Repositories\Personal\darkraise-modder`, which references this framework by **project
reference**, so a framework branch is live for it immediately.

**Spec:** `docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md`
— section 4, "The presets", plus risks 2 and 5. Read it alongside this plan. Its Risks section is a
design constraint here, not a footnote: this is the phase that touches a live consumer.

**Predecessors:** phases 1, 2 and 3, all landed on `master` at `4b4e6ab7`.
- Phase 1: `docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase1-options-spine.md`
- Phase 2: `docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase2-connect-modes.md`
- Phase 3: `docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase3-content-fitting.md`

`GraphOptions` and its five groups exist. `GraphConnectMode`, `EffectiveConnectMode`,
`CenterGripRadiusFor` and the centre ring exist. `NodeChrome`, `ResolvedChrome`, `ResolvedPadding`,
`ResolvedMinSize`, `ResolvedLabelPlacement`, `ResolvedLabelInFootprint`, `CaptionRect` and
`VisualBounds` exist, and `JsonSchemaVersion` is 4.

**Branch:** `feat/nodegraph-presets`, cut from the tip of `master`, which carries this plan and the
spec on top of phase 3 at `4b4e6ab7`. Those are docs-only commits: the code baseline is `4b4e6ab7`.

**This is the last phase of spec 5.** When it lands, the spec is done.

---

## The one genuinely open design call, settled

The spec's preset table assigns `Edges.Attachment` per preset. **That option does not exist**, and
phase 3's design decision E deliberately kept `edgeAttachment` out of the version-4 JSON inherit
rule because there was nothing to inherit from. Phase 4 has to either add it or narrow the table.

### Decision: narrow the table. `Edges.Attachment` is not built. Attachment stays per-node.

The reasoning, so a reviewer can disagree with the decision rather than with the code.

**1. Phase 2 already closed most of the behavioural gap the row was buying.**
`NodeGraph.Connection.cs:145` resolves a whole-body drop target when
`node.EdgeAttachment == Perimeter` **or** `EffectiveConnectMode(node) != Ports`. draw.io and UML are
exactly the presets that set `PerimeterHover`, so under either of them a `Fixed` node already gets
whole-body drop targets and both-ends handle resolution without any attachment change. What
`Attachment = Perimeter` would additionally buy is edge *anchoring* geometry — `EndpointFor`
returning the outline point facing the peer — and the four compass grips.

**2. The nodes those two presets are for already get `Perimeter` without a graph default.**
`GraphNodeShapeExtensions.Perimeter()` (`:36`) and `NodeGraphBuilder.ShapeNode` (`:48`) both set
`EdgeAttachment = Perimeter` on every shape node they create. draw.io and UML diagrams are shape
diagrams — the framework's own `DiagramDemos.Flowchart`, `.UmlClasses` and `.Bpmn` set `.Perimeter()`
node by node today. A graph-wide default would be setting a value that is already set.

**3. The cost is a phase, not a task.** Fourteen production sites read
`node.EdgeAttachment == EdgeAttachment.Perimeter` or `== Fixed`, across
`NodeGraph.Perimeter.cs`, `NodeGraph.Connection.cs`, `NodeGraph.CorridorRouting.cs` (five sites),
`NodeGraph.EdgeRendering.cs`, `NodeGraph.Json.cs` and `GraphNodeHost.cs`. Real inheritance means
`GraphNode.EdgeAttachment` becomes `EdgeAttachment?` plus a `ResolvedAttachment(node)` chain through
all fourteen, a resolution hole for a node not yet in a graph, and its own JSON bump to version 5
with a fresh compatibility table — a retrofit of version 4 is not available, because a version-4
document written *before* the option existed means `Fixed` when the key is absent, which is exactly
the historical-default rule version 4 replaced. And because `EdgeAttachment? == EdgeAttachment.X`
lifts silently, every existing consumer comparison would keep compiling while changing meaning.

The "stamp the default at add time" alternative is worse, not cheaper: distinguishing "left alone"
from "explicitly `Fixed`" needs a set-flag, which is nullability with poorer ergonomics, and it makes
a JSON load ambiguous about whether an absent key should adopt the current graph default.

**4. Risk 2 points the same way.** Three of the fourteen read sites are in `NodeGraph.Perimeter.cs`
and `NodeGraph.CorridorRouting.cs`, both squarely on the modder's routing hot path. Inserting a
resolution indirection there is precisely where an unexplained shift in `crossings` or `occlusions`
would come from — in the phase whose defining constraint is that those numbers must not move.
RScript leaves attachment alone under either design, so option (a) buys the modder nothing and
risks the one thing it must not disturb.

**What this plan does instead:** the `Edges.Attachment` row is struck from the preset table, the
`GraphEdgeOptions` group is left as it is, and Task 12 records the omission in the spec's own text as
an erratum, together with the conditions under which the option would be worth its own phase (a
consumer that creates many non-shape nodes wanting perimeter anchoring by default, at which point
the JSON-5 bump is justified by more than one row of a table). Task 1 adds a test pinning that a
shape-built node already carries `Perimeter`, so the property the table was reaching for is covered
by the mechanism that actually provides it.

---

## Design decisions this plan makes on top of the spec

**A. `Edges.Attachment` is not built.** Above.

**B. The RScript preset lowers `CenterGripRadius` to 8 graph units.** The spec's RScript row says the
preset "changes exactly one thing today: `ConnectMode`". That was written without the arithmetic
against the script canvas's actual card sizes, and the arithmetic does not work at the default
radius of 12.

A Simple-mode script card is a **36 × 36 square** (`ScriptCardMetrics.SimpleSquare = 36`). The disc
radius is `min(CenterGripRadius, 0.35 × min(w, h))` = `min(12, 12.6)` = **12** — a 24-unit disc on a
36-unit card, leaving a 6-unit ring of draggable body. The grip is suppressed only when
`radius × zoom < 4` px, i.e. below zoom 0.33, so across the whole zoom band 0.34–1.0 the disc is live
and the drag margin is between 2 and 6 screen pixels. Dragging a card is how a script's objects are
positioned, and position is compiled semantics on this canvas — making the primary gesture
unreachable across most of the working zoom range is not an acceptable side effect of a preset.

At radius 8: the disc is 16 units on a 36-unit card, leaving 10 units of body (a 5 px margin at the
zoom where the grip becomes live, 10 px at 1:1), and the grip suppresses below zoom 0.5 — which is a
second benefit, because a tidied 241-object script sits well below 0.5 at fit, and there the canvas
silently keeps exactly today's `Ports` behaviour. On a Standard card the `0.35 × min(w, h)` cap binds
first (`StandardHeight = 26` before shape inflation, so the cap is ~9.1), and 8 sits just under it;
those cards are at least 96 units wide, so the horizontal drag margin is ~40 units regardless.

Task 1 pins both the value and the margin it buys.

**C. A factory writes every row of its documented table, including rows that equal the default.**
A preset is meant to be read as a description of a tool. A row left unwritten because it happens to
match today's default is a row a later change to the defaults moves underneath it, and it makes the
preset test vacuous — asserting `Chrome == Box` against a factory that never writes `Chrome` tests
`GraphNodeOptions`'s initialiser, not the preset. The one exception is RScript, whose table says
"unchanged" and "per the canvas pref" for routing, chrome, background and placement: those must stay
**unwritten**, because the app owns them and the preset writing a default would be the silent
override the spec warns about. Task 1's RScript test asserts non-interference by comparing against
`new GraphOptions()` rather than against a hardcoded value.

**D. The builder takes options at construction, not through a fluent setter.** `View.NodeGraph()`
returns a builder wrapping a fresh `NodeGraph`, and every fluent method writes straight into
`Control.Options.<group>`. A `.Preset(...)` method assigning `Control.Options = preset` mid-chain
would silently discard everything set before it — a hazard with no local symptom, in a linear chain
where getting the order wrong is easy. `View.NodeGraph(GraphOptions options)` makes mis-ordering
structurally impossible instead of documenting it.

**E. A press on an outside caption selects its node but does not arm a move.** The spec kept press
selection off the visual-bounds consumer list. Phase 4 makes outside captions the common case (n8n
sets `LabelPlacement.Below`), and a label you can hover, right-click and double-click but not click
to select reads as a bug. Selection is the fix; dragging a node by its caption is a separate
affordance nobody asked for, and routing it through `PressHost` would mean handing that method
host-local coordinates that fall outside the host — where its handle, grip and resize tests are not
defined. So the caption branch selects, honours Ctrl the way the edge branch does, and returns with
`_mode = None`, exactly as a press on an edge does.

**F. An explicit `node.Padding` reaches a consumer-registered template; the graph default still does
not.** The spec contradicts itself here: its findings table says padding is registration-only, its
section-3 body says a consumer wanting host padding "sets `node.Padding`" and calls that "a
deliberate act rather than a silent regression". Phase 3 followed the findings table, which left
`GraphNode.Padding` as a public property that silently does nothing on a consumer template. This plan
resolves it in favour of the section-3 body, and the split is exactly what risk 2 needs: a **graph
default** can never reach a consumer template (so no preset, including RScript, can squeeze the
modder's `ScriptNodeCard`), while a **per-node write** is an explicit act by the app that owns the
template. The modder never writes `node.Padding`, so this is inert there.

**G. The samples migrate off the `[Obsolete]` forwarders; the tests do not.** The framework test
suite exercises the forwarders on purpose and must keep doing so. `samples/` has 23 forwarder call
sites across three demo files, which is the last non-test CS0618 in the repo — small enough to clear
in the task that is already editing two of those files, and clearing it makes "zero CS0618 outside
`tests/`" a checkable phase gate.

---

## Global Constraints

- **Zero third-party dependencies.** `Darkraise.Win32UI` uses the .NET BCL and the framework's own
  code only.
- **Build command:** `dotnet build "Darkraise Framework.slnx"`. **Test command:**
  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`.
- **Format only the files you touched:** `csharpier format <path> <path> ...`, naming them
  explicitly. Use the standalone global tool — **not** `dotnet csharpier`, which fails here: there is
  no tool manifest in this repo. **Never run `csharpier format .`**: the installed csharpier
  disagrees with roughly 180 already-committed files, so a repo-wide run buries the task's diff in
  unrelated churn. It disagrees with committed formatting in `NodeGraphJsonV3Tests.cs` specifically.
  That drift is pre-existing and is not yours to fix.
- **`git add` explicit paths, never a directory.** Each task's commit step names its paths.
- **`docs/superpowers` is gitignored** — commit plan and spec edits with `git add -f`.
- **After any build or test session run `dotnet build-server shutdown`.**
- **File-scoped namespaces, nullable enabled, primary constructors, collection expressions.**
- **Comments explain WHY, never WHAT.** Match the density of the surrounding NodeGraph files, which
  is high and reason-giving. Never reference this plan, this phase, or a task number in a comment.
- **English only** in code, comments, tests and commit messages.
- **Commit format:** `<type>(<scope>): <subject>`, subject no longer than **50 characters**
  *including* the `<type>(<scope>): ` prefix, imperative, no trailing period. Scope is `nodegraph`
  for framework control changes, `demo` for `samples/`, and `studio` for the modder.
- **New numeric constants AND field initialisers need `[ThemeExempt("...")]`** with a reason string.
  `DRUI020` is enforced at error severity in this control and fires on a bare numeric default in a
  field initialiser just as it does on a `const`. Numeric literals inside a method body do not
  trigger it — the existing `new Size(16, 16)` in `GraphPresets.N8n` builds clean.
- **Do not modify an existing test to accommodate this phase**, with exactly two exceptions, both
  named in Task 1: `NodeGraphOutsideLabelTests.ThePresetsStillLeaveTheNodeMetricsAtTheirDefaultsUntilPhaseFourSetsThem`
  and `NodeGraphPerimeterHoverTests.AssigningAPresetLeavesTheModeAtItsDefaultUntilPhaseFourSetsIt`.
  Both exist only to pin that phases 2 and 3 changed no preset, and they are *meant* to fail once
  Task 1 lands. Everywhere else a pinned invalidation or paint counter that moves is a regression to
  investigate, not a number to re-pin.
- **Known-flaky baseline.** Under full-suite load these fail and pass in isolation:
  `StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`,
  `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, and three `CalendarRangeFocusTests`.
  The Calendar three fail even in a small filtered run and are unrelated to NodeGraph. Baseline on
  `master` at `4b4e6ab7` (the docs commits above it change no code): **11,841 passed / 3 failed / 1 skipped**.
- **Test class convention.** NodeGraph test classes carry `[Collection("ThemeManager")]` and call
  `ThemeManager.Initialize()` in the constructor. A graph under test is constructed with
  `IsVisualNode = true` and arranged via `graph.ArrangeOverride(new Rectangle(0, 0, W, H))` before any
  hit-test, or screen-to-graph mapping is meaningless.
- **Reuse the test seams that exist; do not invent parallel ones.** `NodeGraph` already exposes
  `CurrentModeForTests`, `IsConnectingForTests`, `HostFor(GraphNode)`, `OnHostPressedForTests`,
  `OnMouseDownForTests`, `OnMouseMoveForTests`, `OnMouseUpForTests`, `OnMouseDoubleClickForTests`,
  `SetDragThresholdForTests`, `SetZoomForTests`, `CancelActiveGestureForTests`, `HandleKeyForTests`,
  `PaintOrderForTests`, `TopmostFirstForTests`, `NodeAtForTests`, `EffectiveConnectModeForTests`,
  `CenterGripRadiusForTests`, `SelectEdgeForTests`, `BeginMarqueeForTests`, `ToolbarForTests`,
  `MinimapForTests`, `LabelEditorForTests` and the paint counters. `UpdateHover(int, int)`,
  `HoveredNode`, `NodeCentre`, `VisualBounds`, `CaptionRect` and the `Resolved*` chain are `internal`
  and callable from tests. `SetViewport(GraphViewport)` is public and re-syncs every host's bounds.
  `NodeGraphPaddingTests.Canvas()/Card()` and `NodeGraphCenterConnectTests.TwoCards/HostOf/PressAt`
  are `internal static` helpers other test classes already reuse.
- **Painting is asserted through `VisualTreeRenderer.Render(graph, ctx, W, H)` with a
  `RecordingDrawingContext`** (`ctx.Rects` carry `Op`/`Color`, `ctx.Texts` carry `Text`/`X`/`Y`).
  There is no `NullDrawingContext`. Drive a marquee with `BeginMarqueeForTests` + `OnMouseMove` +
  `OnMouseUp` in SCREEN coordinates.
- **Verify every test coordinate against the node's affordance geometry before concluding a failing
  test found a production bug.** Connection ports sit on the node edge with a 6-unit hit radius
  (`HandleAt` runs before the body affordances); the six resize grips sit at the corners and the
  top/bottom mid-points with a 6-unit radius (`ResizeHandleHitRadius`) and exist only on a
  **selected** node — so a second press in a test that already selected the node meets grips the
  first press did not. Phase 2 lost time to this three times, and phase 3 once.
- **Every new test must be proved to discriminate.** See "The process rule" below.

---

## The process rule, carried over from phase 3

Four tests in phase 3 could not fail as the plan wrote them. Three were caught only because
implementers mutation-tested their own work; one shipped before a reviewer noticed. A test that
cannot fail reads as coverage while providing none.

**Every task's "run it to verify it fails" step is a real gate.** If a new test passes before the
production change exists, do not proceed on the assumption that the plan's expectation was merely
worded loosely. Either the assertion does not discriminate, or the behaviour already exists. Find out
which, fix the test so it fails for the stated reason, and **say plainly in the task report that the
test passed at RED and what you changed**.

For a test whose RED step is structurally awkward (a preset value that is trivially readable, say),
prove discrimination the other way: after GREEN, revert the production change, watch the test fail,
restore the change, and record that you did it.

---

## File Structure

**New production files**

| File | Responsibility |
| --- | --- |
| `samples/Darkraise.Win32UIDemo/Demos/WorkflowDemo.cs` | The n8n preset sample: icon nodes, names beneath, always-visible ports, bezier links on a snapped grid. |

**Modified production files**

| File | Change |
| --- | --- |
| `src/.../Controls/NodeGraph/Options/GraphPresets.cs` | The four factories populated to the spec's table, minus the `Edges.Attachment` row. |
| `src/.../Controls/NodeGraph/GraphNodeHost.cs` | `IsInViewport` computed from the visual bounds so an outside caption is not culled with its footprint. |
| `src/.../Controls/NodeGraph/NodeGraph.Interaction.cs` | A caption press selects its node. |
| `src/.../Controls/NodeGraph/NodeGraph.NodeMetrics.cs` | `ResolvedPadding` honours an explicit per-node padding on a consumer template. |
| `src/.../Controls/NodeGraph/NodeGraph.Json.cs` | `OptionalInt32` routes through `TryReadOptional`. |
| `src/.../Controls/NodeGraph/GraphMinimap.cs` | `ContentInset` / `FitPadding` become `internal const` so the test reads them instead of mirroring them. |
| `src/.../Builder/NodeGraphBuilder.cs` | A constructor taking a `GraphOptions`. |
| `src/.../Builder/View.cs` | `NodeGraph(GraphOptions? options = null)`. |
| `samples/.../Demos/DiagramDemos.cs` | `Flowchart` takes `DrawIo()`, `UmlClasses` takes `Uml()`. |
| `samples/.../Demos/ScriptCanvasDemo.cs` | Takes `RScript()`; off the forwarders. |
| `samples/.../Demos/NodeGraphDemos.cs` | The new workflow entry. |
| `samples/.../Demos/LayoutDemo.cs`, `Demos/NodeGraphEditor.cs` | Off the forwarders. |

**Modified modder files** (`D:\Repositories\Personal\darkraise-modder`)

| File | Change |
| --- | --- |
| `src/DarkraiseModder/Views/Studio/ScriptGraphView.cs` | Options built before the graph; the preset; prefs applied after; off the forwarders. |
| `src/DarkraiseModder/Views/Studio/ConfigsRoom.cs` | Off the forwarders (four diagnostic reads). |
| `src/DarkraiseModder/Services/Scripts/{ScriptArrangeTest,ScriptViewTest,ScriptVisualsTest,ScriptEditTest}.cs` | Off the forwarders; two new checks for the preset. |

**New test files**

| File | Covers |
| --- | --- |
| `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionViewportTests.cs` | Task 2. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionPressTests.cs` | Task 3. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderOptionsTests.cs` | Task 6. |

**Modified test files**

| File | Change |
| --- | --- |
| `tests/.../GraphPresetTests.cs` | Rewritten to the full table. |
| `tests/.../NodeGraphOutsideLabelTests.cs` | The metrics gate test replaced (Task 1). |
| `tests/.../NodeGraphPerimeterHoverTests.cs` | The connect-mode gate test replaced (Task 1). |
| `tests/.../NodeGraphPaddingTests.cs` | Appended: the explicit per-node padding case (Task 4). |
| `tests/.../NodeGraphJsonV4Tests.cs` | Appended: the wrong-kind `zIndex` case (Task 5). |
| `tests/.../NodeGraphVisualBoundsTests.cs` | Reads `GraphMinimap`'s constants instead of mirroring them (Task 5). |

---

### Task 0: Branch and baseline

No code. Establish the two numbers every later task is judged against, so a moved baseline is
attributed to the change that moved it rather than discovered at the end.

**Files:** none.

**Interfaces:**
- Produces: the recorded framework suite baseline and the recorded modder corpus baseline, quoted in
  every subsequent task report that claims "unchanged".

- [ ] **Step 1: Cut the branch**

```bash
cd /d/Repositories/Personal/darkraise-framework
git checkout -b feat/nodegraph-presets master
git log --oneline -1
```

Expected: a `docs(nodegraph)` commit carrying this plan. The last code commit beneath it is
`4b4e6ab7 fix(nodegraph): dbl-click still reaches edge`, which is the baseline everything below is
measured against.

- [ ] **Step 2: Framework build and suite baseline**

```bash
dotnet build "Darkraise Framework.slnx"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
dotnet build-server shutdown
```

Expected: zero errors; **11,841 passed / 3 failed / 1 skipped**, the three being
`CalendarRangeFocusTests`. Record the exact line. If the count differs from 11,841 by more than the
known-flaky set, stop and report before writing any code.

- [ ] **Step 3: Modder build baseline**

```bash
cd /d/Repositories/Personal/darkraise-modder
git status --short
dotnet build src/DarkraiseModder/DarkraiseModder.csproj
dotnet build-server shutdown
```

Expected: **0 errors, 56 warnings**, all of them CS0618 on NodeGraph forwarders. Record the warning
count — Task 10's exit is that it reaches zero. The modder's working tree has untracked files
(`.reviews/`, some PNGs, a docs note); leave them alone.

- [ ] **Step 4: Modder arrange-corpus baseline**

The corpus is the gate risk 2 is about. Run it **now**, on unmodified code, and keep the numbers.

```bash
cd /d/Repositories/Personal/darkraise-modder
MODDER_SCRIPTARRANGECORPUS="D:\Games Modding\SRHD\All_Mods_Packs_30_11_2024;D:\Games Modding\SRHD\_assets;D:\Games Modding\SRHD\_tools\rscript\script" \
  ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

The run logs `SCRIPTARRANGECORPUS:` lines. Record, verbatim, every `comparison <style>
crossings=… occlusions=… refused=…` line and the per-style `files=… opened=… refused=…
identical=… mismatched=… threw=…` totals. These four quantities — `refused`, `identical`,
`crossings`, `occlusions` — are the ones the spec says **must not move**.

> If the sweep stalls with CPU pegged inside `OrganicBodyCompactor.DescendTowards`, it has hit the
> known `PC_fem_rangers*.rson` pathology, which predates all of spec 5 and is not caused by this
> work. Narrow the run with `MODDER_SCRIPTARRANGECORPUS_STYLES=hierarchical,tree,organic` and, if it
> still stalls, drop the `All_Mods_Packs_30_11_2024` root and record that you did — a narrowed
> baseline compared against the identically narrowed re-run is still a valid A/B. Do not spend more
> than one attempt widening it.

- [ ] **Step 5: Record**

Write the four numbers and the suite line into the task report. No commit.

---

### Task 1: The four preset factories

Populate `GraphPresets.cs` to the spec's table minus the struck `Edges.Attachment` row, and replace
the two gate tests that exist precisely to fail here.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs` (one test replaced)
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs` (one test replaced)

**Interfaces:**
- Consumes: `GraphConnectMode`, `NodeChrome`, `LabelPlacement`, `GraphEdgeRouting`,
  `GraphHandleVisibility`, `Darkraise.Win32UI.Layout.Size`, `ThemeExemptAttribute`.
- Produces: `GraphOptions.N8n()`, `.DrawIo()`, `.Uml()`, `.RScript()`, each returning a fresh
  instance populated as below. Tasks 7–9 and 11 consume these.

The table this task implements:

| | n8n | draw.io | UML | RScript |
| --- | --- | --- | --- | --- |
| `Interaction.ConnectMode` | `Ports` | `PerimeterHover` | `PerimeterHover` | `Center` |
| `Interaction.CenterGripRadius` | — | — | — | `8` |
| `Interaction.AlignmentGuides` | — | `true` | — | — |
| `Edges.Routing` | `Bezier` | `Step` | `Step` | *unwritten* |
| `Nodes.Chrome` | `Box` | `Box` | `Box` | *unwritten* |
| `Nodes.LabelPlacement` | `Below` | `Inside` | `Inside` | *unwritten* |
| `Nodes.LabelInFootprint` | `false` | `false` | `false` | `true` |
| `Nodes.HandleVisibility` | `Always` | `OnHover` | `OnHover` | `OnHover` |
| `Viewport.SnapToGrid` | `true` (16 × 16) | `true` (10 × 10) | `true` (15 × 15) | `false` |

- [ ] **Step 1: Write the failing tests**

Replace the whole body of `tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs` with:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphPresetTests
{
    public GraphPresetTests() => ThemeManager.Initialize();

    [Fact]
    public void N8nIsFixedPortsBezierLinksAndANameBeneathTheBox()
    {
        var options = GraphOptions.N8n();

        Assert.Equal(GraphConnectMode.Ports, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Below, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.Always, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(16, 16), options.Viewport.SnapGrid);
    }

    [Fact]
    public void DrawIoConnectsFromTheOutlineAndRoutesWithRightAngles()
    {
        var options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(10, 10), options.Viewport.SnapGrid);
        Assert.True(options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void UmlMatchesDrawIoOnACoarserGrid()
    {
        var options = GraphOptions.Uml();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(15, 15), options.Viewport.SnapGrid);
    }

    [Fact]
    public void RScriptConnectsFromTheCentreAndLeavesTheGridOff()
    {
        var options = GraphOptions.RScript();

        Assert.Equal(GraphConnectMode.Center, options.Interaction.ConnectMode);
        Assert.True(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.False(options.Viewport.SnapToGrid);
    }

    /// <summary>
    /// The script canvas paints its own cards, its own labels and its own link style, so a preset
    /// that wrote them would override the app rather than configure it. Compared against a fresh
    /// instance rather than a hardcoded value: what matters is that the preset does not touch these,
    /// not what the framework's own default happens to be.
    /// </summary>
    [Fact]
    public void RScriptLeavesWhatTheAppOwnsAlone()
    {
        var options = GraphOptions.RScript();
        var untouched = new GraphOptions();

        Assert.Equal(untouched.Edges.Routing, options.Edges.Routing);
        Assert.Equal(untouched.Nodes.Chrome, options.Nodes.Chrome);
        Assert.Equal(untouched.Nodes.LabelPlacement, options.Nodes.LabelPlacement);
        Assert.Equal(untouched.Chrome.Background, options.Chrome.Background);
    }

    [Fact]
    public void RScriptSizesItsCentreDiscForASmallSquareCard()
    {
        Assert.Equal(8f, GraphOptions.RScript().Interaction.CenterGripRadius, 3);
    }

    /// <summary>
    /// A script card is 36 units square. The disc has to be small enough that the body around it is
    /// still a target — dragging a card is how a script's objects are positioned, and position is
    /// compiled semantics on that canvas.
    /// </summary>
    [Fact]
    public void TheRScriptDiscArmsAConnectionFromASquareCardsCentre()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // The centre of a 36-unit card at (100, 100).
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 18, 18);

        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void TheRScriptDiscStillLeavesASquareCardAMarginToDragBy()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // Eight units in from the top-left corner: outside the eight-unit disc, outside the
        // six-unit hit circles of the left and top ports, and outside the corner resize grip.
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 8, 8);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void EachCallReturnsAnIndependentInstance()
    {
        var first = GraphOptions.N8n();
        var second = GraphOptions.N8n();

        first.Viewport.SnapToGrid = false;

        Assert.True(second.Viewport.SnapToGrid);
    }

    /// <summary>
    /// The preset table has no attachment row: attachment is per node, and the shape builders that
    /// draw.io and UML diagrams are made of already set it. Pinned here so striking the row from the
    /// table does not leave the behaviour it stood for untested.
    /// </summary>
    [Fact]
    public void AShapeNodeAlreadyAttachesOnItsPerimeterWithoutAGraphDefault()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.Options = GraphOptions.DrawIo();
        var node = new GraphNode
        {
            Id = "d",
            Type = "shape",
            X = 40f,
            Y = 40f,
            Width = 100f,
            Height = 60f,
        }.Shape(GraphShape.Diamond).Perimeter();
        graph.Nodes.Add(node);

        Assert.Equal(EdgeAttachment.Perimeter, node.EdgeAttachment);
    }

    /// <summary>A 36-unit square card under the RScript preset, at graph (100, 100), zoom 1.</summary>
    private static NodeGraph SquareCardCanvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options = GraphOptions.RScript();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "s",
                X = 100f,
                Y = 100f,
                Width = 36f,
                Height = 36f,
            }
        );
        return graph;
    }
}
```

Now replace, in `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs`, the test named
`ThePresetsStillLeaveTheNodeMetricsAtTheirDefaultsUntilPhaseFourSetsThem` — the whole method, including
its `[Fact]` — with:

```csharp
    [Fact]
    public void EachPresetPinsTheNodeMetricsItsTableDocuments()
    {
        var n8n = GraphOptions.N8n();
        Assert.Equal(NodeChrome.Box, n8n.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Below, n8n.Nodes.LabelPlacement);
        Assert.False(n8n.Nodes.LabelInFootprint);

        foreach (var options in new[] { GraphOptions.DrawIo(), GraphOptions.Uml() })
        {
            Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
            Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
            Assert.False(options.Nodes.LabelInFootprint);
        }
    }

    /// <summary>
    /// A preset reaches nodes that already exist: the graph replays its option side effects when the
    /// instance is assigned, so a card built before the preset arrives still ends up captioned.
    /// </summary>
    [Fact]
    public void AssigningTheN8nPresetMovesAnExistingCardsNameOutsideItsBox()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        graph.Options = GraphOptions.N8n();

        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(node));
        Assert.True(graph.VisualBounds(node).Height > node.EffectiveHeight);
    }
```

And in `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs`, replace the test named
`AssigningAPresetLeavesTheModeAtItsDefaultUntilPhaseFourSetsIt` — the whole method — with:

```csharp
    [Fact]
    public void EachPresetPinsTheConnectModeItsTableDocuments()
    {
        Assert.Equal(GraphConnectMode.Ports, GraphOptions.N8n().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, GraphOptions.DrawIo().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, GraphOptions.Uml().Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.Center, GraphOptions.RScript().Interaction.ConnectMode);
    }

    [Fact]
    public void AssigningTheDrawIoPresetSwitchesALiveGraphToTheHoverBand()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        graph.Options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
        Assert.Equal(GraphConnectMode.PerimeterHover, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }
```

> `TwoCards` builds 100 × 50 cards, so the hover band's interior core is `min(100, 50) / 2 − 8` = 17
> graph units — clear of both the 6-unit and the 4-screen-pixel suppression floors at zoom 1. That is
> why `EffectiveConnectMode` returns `PerimeterHover` rather than falling back to `Ports`.

- [ ] **Step 2: Run them to verify they fail**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphPresetTests|FullyQualifiedName~NodeGraphOutsideLabelTests|FullyQualifiedName~NodeGraphPerimeterHoverTests"
```

Expected failures: every new preset assertion for a value the factory does not yet write —
`ConnectMode` on all four, `LabelPlacement` and `Chrome` on n8n/draw.io/UML, `LabelInFootprint` and
`CenterGripRadius` on RScript, both RScript press tests (at the default radius of 12 the disc is
12 units, so a press 8 units in from the corner — 14.1 units from the centre — is still outside it;
this one may pass at RED and **must be re-proved by reversion in Step 4**), and
`AssigningTheN8nPresetMovesAnExistingCardsNameOutsideItsBox`.

`AShapeNodeAlreadyAttachesOnItsPerimeterWithoutAGraphDefault` is expected to pass at RED — it pins
existing behaviour on purpose. Say so in the report.

- [ ] **Step 3: Populate the factories**

Replace the whole of `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs` with:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Starting points, not modes. Each returns a fresh, fully mutable <see cref="GraphOptions"/> —
/// assign one and then override whatever you like.
/// <para/>
/// A factory writes every value its documented configuration names, including one that happens to
/// equal today's default. A preset is meant to read as a description of a tool, and a value left
/// unwritten is one a later change to the defaults moves underneath it. The exception is
/// <see cref="RScript"/>, which deliberately leaves several groups alone; see its own remarks.
/// <para/>
/// None of them sets edge attachment. That is a per-node property the app varies at runtime, and the
/// shape builders these presets' diagrams are made of already set it where it belongs.
/// </summary>
public sealed partial class GraphOptions
{
    [ThemeExempt("connect-affordance geometry in graph units - the disc a 36-unit script card can carry and still be draggable")]
    private const float ScriptCardGripRadius = 8f;

    /// <summary>
    /// n8n: fixed ports with the handles always showing, bezier links on a snapped grid, and the
    /// node's name beneath its box rather than inside it — which is what makes an icon-sized node
    /// read as a step in a workflow rather than as a card.
    /// </summary>
    public static GraphOptions N8n()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Ports;
        options.Edges.Routing = GraphEdgeRouting.Bezier;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Below;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(16, 16);
        return options;
    }

    /// <summary>
    /// draw.io: the body always moves the shape, and a connection starts from a band along the
    /// outline instead — a centre disc swallowing a third of a shape would feel wrong to anyone who
    /// uses the real tool. Right-angle links, a snapped grid and alignment guides.
    /// </summary>
    public static GraphOptions DrawIo()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.PerimeterHover;
        options.Interaction.AlignmentGuides = true;
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Inside;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(10, 10);
        return options;
    }

    /// <summary>As draw.io, on the coarser grid a class diagram is usually drawn to.</summary>
    public static GraphOptions Uml()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.PerimeterHover;
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Inside;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(15, 15);
        return options;
    }

    /// <summary>
    /// The script canvas: connections start from a card's centre, because a 36-unit square offers
    /// nowhere to aim a port press. Deliberately conservative in what it does NOT set — routing,
    /// chrome, label placement and the backdrop belong to the app, which paints its own cards and
    /// maps them to live user preferences, and a preset writing them would override the user rather
    /// than configure the graph. Edge attachment is left alone for the same reason: the canvas
    /// switches it per node at runtime, and forcing it graph-wide would change anchoring, routing
    /// and the layout baselines that depend on them.
    /// <para/>
    /// The disc is smaller than the framework default because the cards are small: at the default
    /// radius it would claim two thirds of a square card's width and leave a margin too thin to
    /// grab, and dragging a card is how a script's objects are positioned. Below roughly half zoom
    /// the disc suppresses itself and the canvas falls back to its ports, which is where a tidied
    /// script sits at fit-to-view anyway.
    /// <para/>
    /// <c>LabelInFootprint</c> records what the canvas already does by hand — its own metrics reserve
    /// the caption band inside the card's footprint — and has no effect while the cards carry
    /// explicit sizes.
    /// </summary>
    public static GraphOptions RScript()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Center;
        options.Interaction.CenterGripRadius = ScriptCardGripRadius;
        options.Nodes.LabelInFootprint = true;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = false;
        return options;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass, and prove the press pair discriminates**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphPresetTests|FullyQualifiedName~NodeGraphOutsideLabelTests|FullyQualifiedName~NodeGraphPerimeterHoverTests"
```

Expected: PASS.

Then prove the margin test is not vacuous: temporarily change `ScriptCardGripRadius` to `12f`, re-run
`--filter "FullyQualifiedName~GraphPresetTests"`, and confirm
`TheRScriptDiscStillLeavesASquareCardAMarginToDragBy` **fails** (at radius 12 the cap is
`0.35 × 36 = 12.6`, so the disc is 12 units and a point 14.1 units from the centre is still outside
it — if it does *not* fail, the coordinate is wrong and the test proves nothing; report that and fix
the coordinate rather than the constant). Restore `8f`, re-run, confirm PASS. Record both runs.

- [ ] **Step 5: Full suite**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
dotnet build-server shutdown
```

Expected: 11,841 ± the four tests removed and the eleven added, minus the known flakes. Any *other*
test that moved is a regression: investigate rather than re-pin.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs
git commit -m "feat(nodegraph): fill in the four graph presets"
```

---

### Task 2: An outside caption is not culled with its footprint

`GraphNodeHost.SyncBounds` computes `IsInViewport` from the footprint alone, and
`VisualTreeRenderer` skips a host that says it is out of view. A node scrolled just off an edge
therefore pops its caption away while the caption is still on screen. At zoom 1 the 24-pixel cull
overscan hides the bug; above roughly 1.1 it does not, and n8n makes outside captions the common
case.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionViewportTests.cs` (new)

**Interfaces:**
- Consumes: `NodeGraph.VisualBounds(GraphNode)`, `NodeGraph.GraphToScreen`,
  `NodeGraph.IntersectsViewport`, all `internal`.
- Produces: no new API. `GraphNodeHost.IsInViewport` changes meaning for a node with an unreserved
  outside caption and for no other node.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionViewportTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCaptionViewportTests
{
    public NodeGraphCaptionViewportTests() => ThemeManager.Initialize();

    /// <summary>A 24-unit icon node at the graph origin, captioned below it.</summary>
    private static (NodeGraph Graph, GraphNode Node) CaptionedIcon()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Label = "Fetch",
            X = 0f,
            Y = 0f,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    [Fact]
    public void ANodeScrolledOffTheTopKeepsPaintingWhileItsCaptionIsOnScreen()
    {
        var (graph, node) = CaptionedIcon();
        var visual = graph.VisualBounds(node);

        // Guard: without a caption below the box this test would assert nothing.
        Assert.True(visual.Bottom > node.EffectiveHeight);

        // Park the footprint's bottom thirty screen pixels above the canvas — past the cull
        // overscan, so the footprint alone is out of view — at a zoom where the caption below it
        // still reaches the visible area.
        const float Zoom = 2f;
        float offsetY = -30f - node.EffectiveHeight * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        // Guard: the caption has to be genuinely on screen for the assertion below to mean anything.
        Assert.True(visual.Bottom * Zoom + offsetY > 0f);

        Assert.True(graph.HostFor(node)!.IsInViewport);
    }

    [Fact]
    public void ANodeAndItsCaptionBothOffScreenAreStillCulled()
    {
        var (graph, node) = CaptionedIcon();
        var visual = graph.VisualBounds(node);

        const float Zoom = 2f;
        // Far enough that even the caption's bottom clears the overscan.
        float offsetY = -200f - visual.Bottom * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        Assert.False(graph.HostFor(node)!.IsInViewport);
    }

    [Fact]
    public void ANodeWithNoOutsideCaptionCullsExactlyAsItDidBefore()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        const float Zoom = 2f;
        float offsetY = -30f - node.EffectiveHeight * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        Assert.False(graph.HostFor(node)!.IsInViewport);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCaptionViewportTests"
```

Expected: `ANodeScrolledOffTheTopKeepsPaintingWhileItsCaptionIsOnScreen` FAILS (the host is culled on
its footprint). The other two pass at RED — they exist to pin that the fix does not over-reach.

- [ ] **Step 3: Cull on what the user can see**

In `GraphNodeHost.SyncBounds`, replace the single `IsInViewport = …` line
(`GraphNodeHost.cs:118`) with:

```csharp
        // Culled on the rectangle the user can SEE, not the one layout reserves: an outside caption
        // paints past its host, so a node whose box has just left the canvas is often still showing
        // its name. The two rectangles are the same for every node without one, so this costs
        // nothing where there is nothing extra to keep.
        var visual = graph.VisualBounds(Node);
        var visualOrigin = graph.GraphToScreen(visual.X, visual.Y);
        IsInViewport =
            Node.Visible
            && graph.IntersectsViewport(
                (int)MathF.Round(visualOrigin.X),
                (int)MathF.Round(visualOrigin.Y),
                (int)MathF.Round(visual.Width * _zoom),
                (int)MathF.Round(visual.Height * _zoom)
            );
```

Leave `SetVisualBoundsSilently(x, y, width, height)` on the line above **unchanged** — the host's own
bounds stay the footprint. Only the culling question is asked of the wider rectangle.

- [ ] **Step 4: Run the tests to verify they pass**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCaptionViewportTests"
```

Expected: PASS, 3 tests.

- [ ] **Step 5: Run the neighbours**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph|FullyQualifiedName~GraphNode|FullyQualifiedName~GraphMinimap"
dotnet build-server shutdown
```

`SyncBounds` runs on every pan, zoom and node move, so a pinned paint or invalidation counter moving
here is the signal to stop. Expected: no new failures.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphCaptionViewportTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphCaptionViewportTests.cs
git commit -m "fix(nodegraph): keep a caption past its box edge"
```

---

### Task 3: A press on an outside caption selects its node

`NodeAt` already resolves a caption to its node — phase 3 put it on the visual-bounds consumer list
for hover and the context menu. The press path does not use it, so a left click on a caption starts a
marquee over blank canvas. See design decision E for why this selects but does not drag.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionPressTests.cs` (new)

**Interfaces:**
- Consumes: `NodeAt(float, float)` and `SelectNode(GraphNode, bool additive = false)`, both private
  or internal to `NodeGraph`.
- Produces: no new API.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphCaptionPressTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCaptionPressTests
{
    public NodeGraphCaptionPressTests() => ThemeManager.Initialize();

    /// <summary>A captioned 24-unit icon node at graph (100, 100), zoom 1, plus a second one at (200, 100).</summary>
    private static NodeGraph TwoCaptionedIcons()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Type = "icon",
                Label = "Fetch",
                X = 100f,
                Y = 100f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Type = "icon",
                Label = "Store",
                X = 200f,
                Y = 100f,
            }
        );
        return graph;
    }

    /// <summary>The centre of a node's caption, in graph space — which is screen space at zoom 1.</summary>
    private static (int X, int Y) CaptionCentre(NodeGraph graph, string id)
    {
        var node = graph.Nodes[id]!;
        var caption = graph.CaptionRect(node);
        return (
            (int)(node.X + caption.X + caption.Width / 2f),
            (int)(node.Y + caption.Y + caption.Height / 2f)
        );
    }

    [Fact]
    public void APressOnACaptionSelectsItsNode()
    {
        var graph = TwoCaptionedIcons();
        var (x, y) = CaptionCentre(graph, "a");

        // Guard: the caption must genuinely lie outside the footprint, or this presses the host.
        Assert.True(y > graph.Nodes["a"]!.Y + graph.Nodes["a"]!.EffectiveHeight);

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.True(graph.Nodes["a"]!.Selected);
    }

    [Fact]
    public void APressOnACaptionDoesNotStartAMarquee()
    {
        var graph = TwoCaptionedIcons();
        var (x, y) = CaptionCentre(graph, "a");

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// Selecting from the caption must not arm a move: the drag would come from a point outside the
    /// host, where the press path's own grip and handle geometry is not defined.
    /// </summary>
    [Fact]
    public void ADragFromACaptionDoesNotMoveTheNode()
    {
        var graph = TwoCaptionedIcons();
        var node = graph.Nodes["a"]!;
        var (x, y) = CaptionCentre(graph, "a");
        float startX = node.X;

        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        graph.OnMouseMoveForTests(x + 40, y);
        graph.OnMouseUpForTests(MouseButton.Left, x + 40, y);

        Assert.Equal(startX, node.X, 3);
    }

    [Fact]
    public void CtrlOnACaptionTogglesMembershipTheWayCtrlOnTheBoxDoes()
    {
        var graph = TwoCaptionedIcons();
        graph.SelectNode(graph.Nodes["b"]!);
        var (x, y) = CaptionCentre(graph, "a");

        graph.OnMouseDownForTests(MouseButton.Left, x, y, control: true);

        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.True(graph.Nodes["b"]!.Selected);
    }

    [Fact]
    public void APressOnBlankCanvasStillStartsAMarquee()
    {
        var graph = TwoCaptionedIcons();

        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);

        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
    }
}
```

> If `InteractionMode.Marquee` is not the member's name, read the enum in
> `NodeGraph.Interaction.cs` and use the real one — do not add a seam to work around it.

- [ ] **Step 2: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCaptionPressTests"
```

Expected: `APressOnACaptionSelectsItsNode`, `APressOnACaptionDoesNotStartAMarquee` and
`CtrlOnACaptionTogglesMembershipTheWayCtrlOnTheBoxDoes` FAIL. `ADragFromACaptionDoesNotMoveTheNode`
and `APressOnBlankCanvasStillStartsAMarquee` pass at RED — they pin what must not change. Say so.

- [ ] **Step 3: Claim the caption in the press path**

In `PressCanvas`, insert this block immediately **after** the `EdgeAt` branch (the one that calls
`SelectEdge` and returns) and **before** the `AnnotationHandleAt` branch:

```csharp
        // A caption placed outside its box paints past its host, so a press on it arrives here
        // rather than at the host. NodeAt already resolves it — hover and the context menu have used
        // the visual bounds since outside labels landed — and a name you can hover, right-click and
        // double-click but not click to select reads as a bug. After the edge branch for the reason
        // the double-click path gives: routing anchors to the plain footprint, so an edge can
        // legitimately pass under a caption strip and must keep the point.
        //
        // Selects only. Arming a move would hand the drag machinery a press point outside the host,
        // where its own grip and handle geometry is not defined.
        if (Options.Interaction.Interactive && button == MouseButton.Left && !shift && NodeAt(x, y) is { Selectable: true } captioned)
        {
            SelectNode(captioned, additive: control);
            _mode = InteractionMode.None;
            return;
        }
```

Shift falls through on purpose: Shift is the additive-marquee modifier, and a marquee begun from a
caption is a marquee, not a selection.

- [ ] **Step 4: Run the tests to verify they pass**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCaptionPressTests"
```

Expected: PASS, 5 tests.

- [ ] **Step 5: Run the interaction neighbours**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph|FullyQualifiedName~GraphNode"
dotnet build-server shutdown
```

Expected: no new failures. `NodeAt` returns null for every node without an outside caption, so no
existing marquee, annotation or blank-canvas test can reach the new branch.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphCaptionPressTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs tests/Darkraise.Tests/Win32UI/NodeGraphCaptionPressTests.cs
git commit -m "fix(nodegraph): select a node from its caption"
```

---

### Task 4: An explicit per-node padding reaches a consumer template

`ResolvedPadding` returns zero for any template that did not opt in, which makes the public
`GraphNode.Padding` property silently inert on consumer content. Design decision F splits the two
cases: a graph default still cannot reach a consumer template, an explicit per-node write can.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs` (doc comment only)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs` (append)

**Interfaces:**
- Consumes: `NodeTypeRegistration.AppliesPadding`, `ResolvedChrome`.
- Produces: `ResolvedPadding` gains one branch. No signature change.

- [ ] **Step 1: Write the failing test**

Append to the `NodeGraphPaddingTests` class:

```csharp
    /// <summary>A 140 x 70 consumer template registered as "custom".</summary>
    private static (NodeGraph Graph, GraphNode Node) CustomCard(string id = "c")
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "custom",
            _ => new Panel
            {
                Width = 140,
                Height = 70,
                IsVisualNode = true,
            }
        );
        var node = new GraphNode { Id = id, Type = "custom" };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    [Fact]
    public void AGraphWidePaddingStillCannotReachAConsumerTemplate()
    {
        var (graph, node) = CustomCard();
        float before = node.EffectiveWidth;

        graph.Options.Nodes.Padding = 12f;

        Assert.Equal(before, node.EffectiveWidth, 3);
        Assert.Equal(0f, graph.ResolvedPadding(node), 3);
    }

    [Fact]
    public void AnExplicitPerNodePaddingDoesReachAConsumerTemplate()
    {
        var (graph, node) = CustomCard();
        float before = node.EffectiveWidth;

        node.Padding = 12f;

        Assert.Equal(12f, graph.ResolvedPadding(node), 3);
        Assert.Equal(before + 24f, node.EffectiveWidth, 3);
    }

    [Fact]
    public void AnExplicitZeroOnAConsumerTemplateIsStillZero()
    {
        var (graph, node) = CustomCard();

        node.Padding = 0f;

        Assert.Equal(0f, graph.ResolvedPadding(node), 3);
    }

    /// <summary>
    /// Chrome still wins: a node with no box has no padding whatever anyone wrote, because the whole
    /// point of dropping the box is that the content alone decides the size.
    /// </summary>
    [Fact]
    public void ChromeNoneStillOverridesAnExplicitPerNodePadding()
    {
        var (graph, node) = CustomCard();
        node.Padding = 12f;

        node.Chrome = NodeChrome.None;

        Assert.Equal(0f, graph.ResolvedPadding(node), 3);
    }
```

- [ ] **Step 2: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests"
```

Expected: `AnExplicitPerNodePaddingDoesReachAConsumerTemplate` FAILS (the resolver returns 0). The
other three pass at RED — they pin the boundaries the fix must not cross. Say so.

- [ ] **Step 3: Split the two cases**

Replace the body of `ResolvedPadding` in `NodeGraph.NodeMetrics.cs`:

```csharp
    internal float ResolvedPadding(GraphNode node)
    {
        if (ResolvedChrome(node) == NodeChrome.None)
            return 0f;

        bool appliesPadding =
            (_nodeTypes.TryGet(node.Type, out var registration) || _nodeTypes.TryGet("default", out registration))
            && registration.AppliesPadding;

        // The graph default and the per-node value are held to different rules on a template the
        // framework did not build. A default reaching every node would squeeze content that is laid
        // out to fill the box it was given, and a consumer would see its cards change the moment
        // some unrelated option was set. A value written on ONE node is that consumer saying so
        // about its own content, which is a request rather than an accident.
        return appliesPadding ? node.Padding ?? Options.Nodes.Padding ?? Tokens.ContainerPadding : node.Padding ?? 0f;
    }
```

Update the `Padding` doc comment on `GraphNodeOptions` so it stops promising the old rule. Replace
its second paragraph with:

```
    /// Applies only to the built-in card templates. A consumer-registered template
    /// (<see cref="NodeGraph.RegisterNodeType"/>) resolves this graph-wide value to zero, because its
    /// content is laid out to fill the box it is given and an inset it never asked for would squeeze
    /// it. The per-node <see cref="GraphNode.Padding"/> override does reach one: writing it on a
    /// single node is that consumer asking for the inset rather than inheriting it by accident.
```

Also update the corresponding sentence in the `GraphNode.Padding` doc comment if it repeats the old
rule; read it first and change only what is now wrong.

- [ ] **Step 4: Run the tests to verify they pass**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests|FullyQualifiedName~GraphNodeMetrics|FullyQualifiedName~NodeGraphRegistryTests|FullyQualifiedName~NodeGraphShapeContentTests"
```

Expected: PASS. `NodeGraphRegistryTests` and `NodeGraphShapeContentTests` pin that consumer and shape
templates measure exactly what they always did — neither writes `node.Padding`, so both are untouched.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs
git commit -m "feat(nodegraph): honour a node's own padding"
```

(If `GraphNode.cs` needed no comment change, drop it from both commands.)

---

### Task 5: Two carried-over hygiene fixes

Neither is caused by this phase; both live in files it is already editing, and both are the kind of
inconsistency that costs an hour when it eventually bites.

**`OptionalInt32`** is the one reader in `NodeGraph.Json.cs` that does not go through
`TryReadOptional`. Its behaviour on a wrong-kind value is not "absent" — it calls `GetInt32()`, which
throws `InvalidOperationException` with a JSON-internal message rather than the
`ArgumentException("'zIndex' is not a Number.")` every other key produces. Same outcome, different
exception type and a message that does not name the key.

**`GraphMinimap.ContentInset` / `FitPadding`** are mirrored as local `const`s in
`NodeGraphVisualBoundsTests` (`:145-146`), with a comment saying so. A stale mirror is a test that
silently stops testing the thing it names.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs` (append)

**Interfaces:**
- Produces: `GraphMinimap.ContentInset` and `GraphMinimap.FitPadding` become `internal const float`
  (from `private const float`). No other signature change.

- [ ] **Step 1: Write the failing test**

Append to the `NodeGraphJsonV4Tests` class:

```csharp
    /// <summary>
    /// Every other key refuses a wrong-kind value with an ArgumentException naming it. zIndex read
    /// its own way and surfaced a JSON-internal exception instead, which is the same refusal wearing
    /// a message that does not say which key was wrong.
    /// </summary>
    [Fact]
    public void AWrongKindZIndexIsRefusedTheWayEveryOtherKeyIs()
    {
        const string Document = """
            {
              "version": 4,
              "nodes": [ { "id": "a", "type": "default", "zIndex": "top" } ],
              "edges": []
            }
            """;
        var graph = new NodeGraph { IsVisualNode = true };

        var error = Assert.Throws<ArgumentException>(() => graph.LoadJson(Document));

        Assert.Contains("zIndex", error.Message, StringComparison.Ordinal);
    }
```

> Read the top of `NodeGraphJsonV4Tests.cs` before writing this: use whatever load entry point and
> document-shape helper the file already uses (`LoadJson`, `NodeGraph.FromJson`, a local
> `Load(string)` helper — take the one that is there) and match its existing `version`/`nodes`
> skeleton exactly. The assertion is what matters, not the plumbing.

- [ ] **Step 2: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphJsonV4Tests"
```

Expected: FAIL — an `InvalidOperationException` escapes where an `ArgumentException` was expected.

- [ ] **Step 3: Route it through the shared reader**

In `NodeGraph.Json.cs`, replace `OptionalInt32`:

```csharp
    private static int? OptionalInt32(JsonElement element, string name) =>
        TryReadOptional(element, name, JsonValueKind.Number, out var value) ? value.GetInt32() : null;
```

- [ ] **Step 4: Un-mirror the minimap constants**

In `GraphMinimap.cs`, change both declarations from `private const float` to `internal const float`,
keeping the existing comments:

```csharp
    internal const float FitPadding = 0.1f;
```
```csharp
    internal const float ContentInset = 1f;
```

In `NodeGraphVisualBoundsTests.cs`, delete the two mirrored locals at `:145-146` and use the real
constants at their use sites:

```csharp
        // Read from GraphMinimap rather than restated here: a mirrored constant is a test that
        // silently stops testing what it names the day the original moves.
        const float contentInset = GraphMinimap.ContentInset;
        const float fitPadding = GraphMinimap.FitPadding;
```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphJson|FullyQualifiedName~NodeGraphVisualBoundsTests|FullyQualifiedName~NodeGraphMinimapTests"
dotnet build-server shutdown
```

Expected: PASS. If any JSON test that loaded a `zIndex` now fails, it was relying on a coercion the
old reader allowed — report it rather than reverting.

- [ ] **Step 6: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs
git commit -m "fix(nodegraph): refuse a wrong-kind zIndex"
```

---

### Task 6: The builder takes a preset at construction

Every `NodeGraphBuilder` method writes into `Control.Options.<group>`. Assigning a whole `GraphOptions`
mid-chain would discard everything set before it, with no local symptom. Take it at construction
instead, where the ordering hazard cannot exist. See design decision D.

**Files:**
- Modify: `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`
- Modify: `src/Darkraise.Win32UI/Builder/View.cs:66`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderOptionsTests.cs` (new)

**Interfaces:**
- Produces: `NodeGraphBuilder(GraphOptions options)` and
  `View.NodeGraph(GraphOptions? options = null)`. Tasks 7 and 8 consume `View.NodeGraph(preset)`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderOptionsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderOptionsTests
{
    public NodeGraphBuilderOptionsTests() => ThemeManager.Initialize();

    [Fact]
    public void ABuilderWithNoOptionsKeepsTheGraphsOwnDefaults()
    {
        var graph = View.NodeGraph().Build();

        Assert.Equal(new GraphOptions().Interaction.ConnectMode, graph.Options.Interaction.ConnectMode);
    }

    [Fact]
    public void ABuilderGivenAPresetCarriesItOntoTheGraph()
    {
        var graph = View.NodeGraph(GraphOptions.DrawIo()).Build();

        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, graph.Options.Edges.Routing);
    }

    /// <summary>
    /// The reason the preset is a constructor argument rather than a fluent step: taken up front, a
    /// later fluent call refines it instead of being thrown away by it.
    /// </summary>
    [Fact]
    public void AFluentCallAfterThePresetOverridesThePresetRatherThanTheOtherWayRound()
    {
        var graph = View.NodeGraph(GraphOptions.DrawIo()).ConnectionLine(GraphEdgeRouting.Straight).Build();

        Assert.Equal(GraphEdgeRouting.Straight, graph.Options.Edges.Routing);
        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
    }

    [Fact]
    public void TwoBuildersCannotShareOneOptionsInstance()
    {
        var shared = GraphOptions.Uml();
        View.NodeGraph(shared).Build();

        Assert.Throws<InvalidOperationException>(() => View.NodeGraph(shared).Build());
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBuilderOptionsTests"
```

Expected: a compile error — `View.NodeGraph` takes no argument. That is the RED state for this task;
record it as such.

- [ ] **Step 3: Add the constructor**

In `NodeGraphBuilder.cs`, replace the parameterless constructor with:

```csharp
    public NodeGraphBuilder()
        : base(new NodeGraph()) { }

    /// <summary>
    /// Starts from a configured <see cref="GraphOptions"/> — a preset, usually. Taken here rather
    /// than offered as a fluent step because every other method on this builder writes INTO the
    /// options: a chain that assigned a whole instance halfway through would silently discard
    /// everything before it, and nothing at the call site would say so. Taken first, a later call
    /// refines the preset instead.
    /// </summary>
    public NodeGraphBuilder(GraphOptions options)
        : base(new NodeGraph { Options = options }) { }
```

In `View.cs`, replace line 66:

```csharp
    /// <summary>Creates a node graph, optionally from a preset such as <c>GraphOptions.DrawIo()</c>.</summary>
    public static NodeGraphBuilder NodeGraph(GraphOptions? options = null) => options is null ? new() : new(options);
```

- [ ] **Step 4: Run the tests to verify they pass**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBuilder"
```

Expected: PASS, including the existing `NodeGraphBuilderTests` and `NodeGraphBuilderShapeTests`
untouched — the default parameter keeps every existing `View.NodeGraph()` call compiling.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs src/Darkraise.Win32UI/Builder/View.cs tests/Darkraise.Tests/Win32UI/NodeGraphBuilderOptionsTests.cs
git add src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs src/Darkraise.Win32UI/Builder/View.cs tests/Darkraise.Tests/Win32UI/NodeGraphBuilderOptionsTests.cs
git commit -m "feat(nodegraph): build a graph from a preset"
```

---

### Task 7: The n8n showcase

The one preset with no existing home, and the only one that shows off phase 3's outside-label
machinery on template nodes: an icon-sized box with the step's name beneath it, ports always visible,
bezier links on a snapped grid.

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/Demos/WorkflowDemo.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs`

**Interfaces:**
- Consumes: `View.NodeGraph(GraphOptions)` from Task 6, `GraphOptions.N8n()` from Task 1.
- Produces: `WorkflowDemo.Build()` returning a `Control`; one `Entry` in the Graph category.

- [ ] **Step 1: Build the sample**

Create `samples/Darkraise.Win32UIDemo/Demos/WorkflowDemo.cs`:

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="GraphOptions.N8n"/> on a workflow: every step is a square carrying one icon, its name
/// reads beneath the box rather than inside it, the ports stay visible so the next link is always
/// one drag away, and the links curve. The name is painted by the GRAPH, not by the node content —
/// that is what the preset's Below placement buys, and it is why the boxes stay square whatever
/// their names are.
/// </summary>
internal static class WorkflowDemo
{
    private const int IconBox = 40;

    /// <summary>The square a step's icon sits in. The name is the graph's business, not this control's.</summary>
    private sealed class StepIcon : ContainerControl
    {
        private readonly Icon _icon;

        public StepIcon(IconKind kind)
        {
            _icon = new Icon
            {
                Kind = kind,
                IconSize = 20,
                StrokeThickness = 1.6f,
                IsHitTestVisible = false,
            };
            Add(_icon);

            // Display-only content must let the press through, or the node is grabbable only on the
            // sliver of box its content does not cover.
            IsHitTestVisible = false;
        }

        public override Size MeasureOverride(Size available) => new(IconBox, IconBox);

        public override void PerformLayout()
        {
            if (Width <= 0 || Height <= 0)
                return;
            _icon.ArrangeOverride(new Rectangle((Width - 20) / 2, (Height - 20) / 2, 20, 20));
        }
    }

    private static readonly (string Id, string Label, IconKind Icon, float X, float Y)[] Steps =
    [
        ("trigger", "Schedule", IconKind.Clock, 48f, 176f),
        ("fetch", "HTTP Request", IconKind.Globe, 208f, 176f),
        ("filter", "Filter", IconKind.Filter, 368f, 176f),
        ("transform", "Edit Fields", IconKind.Braces, 528f, 96f),
        ("notify", "Send Email", IconKind.Mail, 528f, 256f),
        ("store", "Postgres", IconKind.Database, 688f, 176f),
    ];

    private static readonly (string Id, string From, string To)[] Links =
    [
        ("l1", "trigger", "fetch"),
        ("l2", "fetch", "filter"),
        ("l3", "filter", "transform"),
        ("l4", "filter", "notify"),
        ("l5", "transform", "store"),
        ("l6", "notify", "store"),
    ];

    public static Control Build()
    {
        var builder = View
            .NodeGraph(GraphOptions.N8n())
            .Background(GraphBackground.Dots)
            .FitOnLoad()
            .Minimap(false)
            .ZoomControls();

        builder.NodeType("step", node => new StepIcon((IconKind)node.Tag!));

        foreach (var (id, label, icon, x, y) in Steps)
            builder.Node(
                new GraphNode
                {
                    Id = id,
                    Type = "step",
                    Label = label,
                    Tag = icon,
                    X = x,
                    Y = y,
                    LabelEditable = true,
                }
            );

        foreach (var (id, from, to) in Links)
            builder.Edge(
                new GraphEdge
                {
                    Id = id,
                    SourceId = from,
                    TargetId = to,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            );

        return builder.Build();
    }
}
```

> One thing to check against the real API before assuming a compile error is a plan error:
> `NodeGraphBuilder.NodeType(...)`'s parameter list is at `NodeGraphBuilder.cs:55` — match it.
> `Minimap`/`ZoomControls` take `(bool show, GraphPanelPosition position)`. All seven `IconKind`
> members used here exist (`Clock`, `Globe`, `Filter`, `Braces`, `Mail`, `Database`, `Workflow`).

- [ ] **Step 2: Register the entry**

In `NodeGraphDemos.Entries()`, insert immediately after the `"BPMN process"` entry:

```csharp
        // The n8n preset: icon-sized steps with the name beneath the box, ports always showing.
        yield return new Entry("Workflow", IconKind.Workflow, () => WorkflowDemo.Build());
```

- [ ] **Step 3: Build**

```bash
dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
```

Expected: zero errors, and **no new CS0618** from this file — the builder path is not obsolete.

- [ ] **Step 4: Look at it**

```bash
./samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe
```

Navigate to Graph → Workflow. Confirm by eye, and report each: the boxes are square and icon-sized
rather than card-sized; every name reads **below** its box, once, not clipped; the ports are visible
without hovering; the links curve; dragging a node snaps to a 16-unit grid; a node scrolled to the
top edge keeps its caption until the caption itself leaves (Task 2); a click on a caption selects
its node (Task 3); a double-click on a caption opens the label editor. **Close the app** before
moving on.

If any of these is wrong, that is a phase-3 defect this sample has just found. Report it — do not fix
it inside a demo file.

- [ ] **Step 5: Format and commit**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/WorkflowDemo.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs
git add samples/Darkraise.Win32UIDemo/Demos/WorkflowDemo.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs
git commit -m "feat(demo): add the n8n workflow sample"
```

---

### Task 8: The draw.io and UML showcases

Both presets already have a sample; they just are not using them. `Flowchart` is a general shape
diagram — draw.io's own subject — and `UmlClasses` is a class diagram. Adopting the presets there is
the showcase, and it is also the honest test of whether `PerimeterHover` feels right on real shapes.
This task also clears the last non-test `CS0618` in the repo (design decision G).

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/DiagramDemos.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphEditor.cs`

**Interfaces:**
- Consumes: `View.NodeGraph(GraphOptions)` (Task 6), `GraphOptions.DrawIo()` / `.Uml()` (Task 1).
- Produces: no new API.

- [ ] **Step 1: Adopt the presets**

In `DiagramDemos.cs`, change the two chain heads only:

```csharp
    internal static NodeGraph Flowchart() =>
        View.NodeGraph(GraphOptions.DrawIo())
            .Background(GraphBackground.Dots)
            .FitOnLoad()
```

```csharp
    internal static NodeGraph UmlClasses() =>
        View.NodeGraph(GraphOptions.Uml())
            .Background(GraphBackground.Lines)
            .FitOnLoad()
```

Leave every node, edge and `.Perimeter()` call exactly as it is. Leave `Bpmn()` on
`View.NodeGraph()`: BPMN is neither of these tools and the spec ships no preset for it, so it stays
the one graph in this file on the framework defaults — which is also useful as a control when
comparing the three by eye.

Each preset sets `Edges.Routing` graph-wide, but every edge in these two diagrams carries its own
`Routing`, so the visible link shapes do not change. The preset's routing is the default for edges
that do not say.

- [ ] **Step 2: Take the three demo files off the forwarders**

`ScriptCanvasDemo.cs` is Task 9's. In `LayoutDemo.cs` and `NodeGraphEditor.cs`, replace every
`[Obsolete]` NodeGraph property with its group:

| Forwarder | Group |
| --- | --- |
| `graph.Background` | `graph.Options.Chrome.Background` |
| `graph.BackgroundGap` | `graph.Options.Chrome.BackgroundGap` |
| `graph.ConnectionLineRouting` | `graph.Options.Edges.Routing` |
| `graph.SpreadStepEdges` | `graph.Options.Edges.SpreadStepEdges` |
| `graph.RouteAroundObstacles` | `graph.Options.Edges.RouteAroundObstacles` |
| `graph.BundleFanIn` | `graph.Options.Edges.BundleFanIn` |
| `graph.CorridorMargin` | `graph.Options.Edges.CorridorMargin` |
| `graph.HandleVisibility` | `graph.Options.Nodes.HandleVisibility` |
| `graph.ShowMinimap` / `ShowZoomControls` | `graph.Options.Chrome.ShowMinimap` / `.ShowZoomControls` |
| `graph.MinimapPosition` / `ZoomControlsPosition` | `graph.Options.Chrome.MinimapPosition` / `.ZoomControlsPosition` |
| `graph.FitViewOnLoad` | `graph.Options.Viewport.FitViewOnLoad` |
| `graph.SnapToGrid` / `SnapGrid` | `graph.Options.Viewport.SnapToGrid` / `.SnapGrid` |
| `graph.DetailFloor` | `graph.Options.Viewport.DetailFloor` |
| `graph.Interactive` | `graph.Options.Interaction.Interactive` |
| `graph.CanvasDragMode` | `graph.Options.Interaction.CanvasDragMode` |
| `graph.AlignmentGuides` | `graph.Options.Interaction.AlignmentGuides` |
| `graph.AutoPan` | `graph.Options.Interaction.AutoPan` |
| `graph.IsValidConnection` | `graph.Options.Interaction.IsValidConnection` |
| `graph.CanvasContextMenu` | `graph.Options.Interaction.CanvasContextMenu` |
| `graph.MinZoom` / `MaxZoom` | keep `graph.SetZoomRange(min, max)`, which is not obsolete |

This is a mechanical rename. Change no values, no ordering, and nothing else in these two files.

- [ ] **Step 3: Build and confirm the warnings are gone**

```bash
dotnet build "Darkraise Framework.slnx" 2>&1 | grep "CS0618" | grep "samples" | wc -l
```

Expected: `0`. Then confirm the whole solution still has zero errors:

```bash
dotnet build "Darkraise Framework.slnx"
dotnet build-server shutdown
```

- [ ] **Step 4: Look at them**

```bash
./samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe
```

Graph → Flowchart: hovering near a shape's outline shows a connect affordance and a drag from there
starts a link; a press in the **middle** of a shape drags the shape, not a link; a selected shape is
still resizable by its corner grips; Ctrl+click still deselects; dragging snaps to a 10-unit grid.
Graph → UML class diagram: the same, on a 15-unit grid. Graph → BPMN process: unchanged, the control.
Graph → Graph layout: unchanged. Report each, then **close the app**.

Watch specifically for the small shapes: the BPMN start event is 40 × 40 and the exclusive gateway
50 × 50 — those are the sizes where `PerimeterHover`'s interior core, `min(w, h) / 2 − 8`, drops to 12
and 17 units. BPMN is not on a preset so it will not show the effect, but the UML actor at 40 × 70
is: its core is 12 units, so the band is live and the body is small. If the actor feels unusable,
that is a real finding about the band width on small shapes — report it, do not tune it here.

- [ ] **Step 5: Format and commit**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/DiagramDemos.cs samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphEditor.cs
git add samples/Darkraise.Win32UIDemo/Demos/DiagramDemos.cs samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphEditor.cs
git commit -m "feat(demo): put the diagrams on their presets"
```

---

### Task 9: The RScript showcase, as a rehearsal

`ScriptCanvasDemo` is the framework's copy of the modder's canvas configuration. Putting it on
`GraphOptions.RScript()` is the fourth showcase **and** the dry run for Tasks 10–11: the same
preset, the same ordering problem, in a file where getting it wrong costs nothing.

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ScriptCanvasDemo.cs`

**Interfaces:**
- Consumes: `GraphOptions.RScript()`.
- Produces: no new API. Task 11 copies this shape into `ScriptGraphView`.

- [ ] **Step 1: Build the options first, the graph second**

In `ScriptCanvasDemo.Build()`, replace the `new NodeGraph { … }` initialiser with:

```csharp
        // Populated BEFORE the graph is constructed, not after: assigning an options instance
        // replaces the whole configuration, so anything set on the graph first would be discarded by
        // the preset rather than refined by it. Everything the preset deliberately leaves to the app
        // — the backdrop, the link style — is set here, on top of it.
        var options = GraphOptions.RScript();
        options.Chrome.Background = GraphBackground.Dots;
        options.Chrome.ShowMinimap = false;
        options.Chrome.ShowZoomControls = true;
        options.Edges.Routing = GraphEdgeRouting.SmoothStep;
        options.Edges.SpreadStepEdges = true;
        options.Viewport.FitViewOnLoad = true;

        var graph = new NodeGraph { Options = options };
```

- [ ] **Step 2: Build**

```bash
dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj 2>&1 | grep -c "CS0618"
```

Expected: `0` for this project.

- [ ] **Step 3: Look at it, and specifically at the centre disc**

```bash
./samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe
```

Graph → Script canvas. The nodes here are 36-unit squares — exactly the modder's Simple card size —
so this is where design decision B is judged by hand rather than by arithmetic. Report each:

- A drag from the **middle** of a square starts a link.
- A drag from the **edge** of a square still moves the node. This is the one that matters. If the
  draggable ring feels too thin at 1:1, say so with the zoom you were at — that is a finding about
  the radius, and it is cheaper to act on now than after the modder takes it.
- Zooming out past roughly half scale makes the disc disappear and the four ports become the only way
  to connect, which is the intended fallback rather than a bug.
- The labels below each square are the demo's own paint, unchanged.
- The links still route smooth-step in three dashes.

**Close the app.**

- [ ] **Step 4: Format and commit**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/ScriptCanvasDemo.cs
git add samples/Darkraise.Win32UIDemo/Demos/ScriptCanvasDemo.cs
git commit -m "feat(demo): put the script canvas on RScript"
```

---

### Task 10: The modder onto the options spine — no behaviour change

A mechanical migration off 56 `[Obsolete]` forwarder call sites, and nothing else. Kept separate from
Task 11 on purpose: if a baseline moves, this task's diff has nothing in it that could plausibly have
moved it, which makes the two halves independently attributable.

**Repository:** `D:\Repositories\Personal\darkraise-modder`. It references the framework by project
reference, so it must be built with `feat/nodegraph-presets` checked out in the framework repo.

**Files:**
- Modify: `src/DarkraiseModder/Views/Studio/ScriptGraphView.cs`
- Modify: `src/DarkraiseModder/Views/Studio/ConfigsRoom.cs`
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs`
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptViewTest.cs`
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs`
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptEditTest.cs`

**Interfaces:**
- Consumes: the `GraphOptions` groups.
- Produces: no new API. `ScriptGraphView.Graph` is unchanged in type and in every observable value.

- [ ] **Step 1: Cut the modder branch**

```bash
cd /d/Repositories/Personal/darkraise-modder
git checkout -b feat/script-canvas-options master
git log --oneline -1
```

Expected: `93eec96 test(svr): re-pin the census to the four-root set`.

- [ ] **Step 2: Migrate every forwarder**

Use the same mapping table as Task 8, Step 2. The sites are:

- `ScriptGraphView.cs:190` — `Graph.HandleVisibility = …` → `Graph.Options.Nodes.HandleVisibility = …`
- `ScriptGraphView.cs:229-259` — the `new NodeGraph { … }` initialiser: `FitViewOnLoad`,
  `Interactive`, `Background`, `ConnectionLineRouting`, `SpreadStepEdges`, `RouteAroundObstacles`,
  `BundleFanIn`, `CorridorMargin`, `ShowMinimap`, `ShowZoomControls`, `MinimapPosition`,
  `ZoomControlsPosition`. **Do not restructure it in this task** — keep it an object initialiser and
  simply drop the twelve settings into an `Options` assignment done first:

```csharp
        var options = new GraphOptions();
        options.Viewport.FitViewOnLoad = true;

        // Layout is semantics here: the compiler sorts siblings by position, so a drag changes
        // compiled output. That is why the canvas unlocks only for a document that can accept
        // edits at all, and why every gesture below becomes a command rather than a silent write.
        options.Interaction.Interactive = !document.IsReadOnly;

        // Furniture. SnapToGrid stays OFF for the same reason the canvas locks: snapping
        // manufactures coordinate ties, and a tie falls through to SortByPosition's # tie-break,
        // which would silently reorder emission. The grid is a visual anchor for panning only.
        options.Chrome.Background = GraphBackground.Dots;
        options.Edges.Routing = GraphEdgeRouting.Bezier;

        // A tidied script is columns of cards; links into one column all turn in the same gap,
        // and the layered planner widens that gap to fit them (ScriptArrange.Resolve).
        options.Edges.SpreadStepEdges = true;

        // Spec 4b: every step link is routed round the cards from the live positions and
        // cached until something moves; the moved card's links take the plain path mid-drag.
        options.Edges.RouteAroundObstacles = true;
        options.Edges.BundleFanIn = ScriptCanvasPrefs.BundleLinksValue;
        options.Edges.CorridorMargin = ScriptCanvasPrefs.CorridorMarginFor(ScriptCanvasPrefs.Density);
        options.Chrome.ShowMinimap = true;
        options.Chrome.ShowZoomControls = true;

        // Opposite corners: both overlay in the same layer and would otherwise stack.
        options.Chrome.MinimapPosition = GraphPanelPosition.BottomRight;
        options.Chrome.ZoomControlsPosition = GraphPanelPosition.BottomLeft;

        Graph = new NodeGraph { Options = options };
```

  Carry the existing comments across verbatim — they explain decisions that are still true. The
  `Graph.SetZoomRange(0.05f, 4f)` call and the `ApplyPortVisibility()` call below stay exactly where
  they are; `SetZoomRange` is not obsolete.

- `ScriptGraphView.cs:279` — `Graph.CanvasContextMenu = args => …` →
  `Graph.Options.Interaction.CanvasContextMenu = args => …`
- `ScriptGraphView.cs:335` — `Graph.BundleFanIn = …` → `Graph.Options.Edges.BundleFanIn = …`
- `ScriptGraphView.cs:342` — `Graph.CorridorMargin = …` → `Graph.Options.Edges.CorridorMargin = …`
- `ConfigsRoom.cs:326, 346, 355, 358` — `canvas.Graph.BundleFanIn` / `.CorridorMargin` → the group
  reads. Diagnostics only.
- `ScriptArrangeTest.cs:4338-4352, 4679` — `view.Graph.RouteAroundObstacles`, `.BundleFanIn`,
  `.CorridorMargin`, `organicView.Graph.MinZoom` → the group reads.
- `ScriptViewTest.cs:106, 108, 301, 304, 307, 1378, 1379` — `.HandleVisibility`, `.Interactive`,
  `.RouteAroundObstacles`, `.CorridorMargin` → the group reads and writes.
- `ScriptVisualsTest.cs:217, 226, 229, 241, 243, 244, 245, 249` — `.CanvasContextMenu`,
  `.Background`, `.ShowMinimap`, `.ShowZoomControls`, `.MinimapPosition`, `.ZoomControlsPosition`,
  `.SnapToGrid` → the group reads.
- `ScriptEditTest.cs:428, 466, 563` — `.Interactive` → the group read.

Line numbers are from the pre-change file and will drift as you edit; find each by the property name.
Sweep with `grep -rn "Graph\.\(HandleVisibility\|Background\|…\)"` afterwards to confirm none is left.

- [ ] **Step 3: Build clean**

```bash
cd /d/Repositories/Personal/darkraise-modder
dotnet build src/DarkraiseModder/DarkraiseModder.csproj 2>&1 | tail -5
```

Expected: **0 errors, 0 warnings** — down from 56. Any remaining CS0618 is a site the sweep missed.

- [ ] **Step 4: Run the modder's own suites**

```bash
MODDER_SCRIPTVIEWTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTVISUALSTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTEDITTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTARRANGETEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Expected: **0 FAIL** in every one. This task changes no value, so every check must still pass.

- [ ] **Step 5: The begin.svr visual check**

Per risk 2, this comes before the corpus.

```bash
MODDER_VERIFY_SCRIPTGRAPH="file=D:\Games Modding\SRHD\_tools\rscript\script\begin.svr,mode=Simple,tidy=organic" \
MODDER_CAPTURE="C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\56d37c77-44e1-4ff4-a187-abb85b93443d\scratchpad\t10-begin-simple.png" \
MODDER_CAPTURE_DELAY=12000 \
  ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Open the PNG and confirm it looks like a script canvas: cards laid out, labels below them, links
routed. This task should change nothing visible. Report what you see.

- [ ] **Step 6: The arrange corpus, A/B against Task 0**

Run the identical command Task 0 ran (same roots, same style narrowing if any):

```bash
MODDER_SCRIPTARRANGECORPUS="D:\Games Modding\SRHD\All_Mods_Packs_30_11_2024;D:\Games Modding\SRHD\_assets;D:\Games Modding\SRHD\_tools\rscript\script" \
  ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Expected: `refused`, `identical`, `crossings` and `occlusions` **identical to Task 0's numbers**, and
`mismatched=0 threw=0`. Quote both sets side by side in the report.

**A shift is a regression signal, not a re-pin.** If any of the four moves, stop, report the exact
delta and the style it moved in, and do not commit. This task assigns no new value to any option; a
moved number means the migration changed a value it should have carried across, and the diff is small
enough to find it.

- [ ] **Step 7: Commit**

```bash
cd /d/Repositories/Personal/darkraise-modder
csharpier format src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Views/Studio/ConfigsRoom.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs src/DarkraiseModder/Services/Scripts/ScriptViewTest.cs src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs src/DarkraiseModder/Services/Scripts/ScriptEditTest.cs
git add src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Views/Studio/ConfigsRoom.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs src/DarkraiseModder/Services/Scripts/ScriptViewTest.cs src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs src/DarkraiseModder/Services/Scripts/ScriptEditTest.cs
git commit -m "refactor(studio): canvas onto the options spine"
```

---

### Task 11: The modder takes the RScript preset

One value changes: the connect mode. Everything else in this task exists to make sure nothing else
changes with it.

**Files:**
- Modify: `src/DarkraiseModder/Views/Studio/ScriptGraphView.cs`
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs` (two new checks)

**Interfaces:**
- Consumes: `GraphOptions.RScript()`.
- Produces: no new API.

- [ ] **Step 1: Take the preset, then re-apply what the app owns**

In `ScriptGraphView`'s constructor, change the first line of the options block from
`var options = new GraphOptions();` to:

```csharp
        // The preset first, the canvas's own settings on top of it. The order is the whole point:
        // RScript sets the connect mode and the grip that goes with it and deliberately says nothing
        // about routing, chrome or the backdrop, because those follow live user preferences. Taking
        // it after those were set would silently replace a user's choices with a framework default.
        var options = GraphOptions.RScript();
```

Every assignment below it stays exactly as Task 10 left it. Two of them now deliberately overwrite a
preset value, which is correct and worth saying:

```csharp
        // Overwrites the preset's OnHover: the port visibility is a live user preference, re-applied
        // by ApplyPortVisibility below and again whenever the preference changes.
```

Place that comment above the existing `ApplyPortVisibility();` call rather than inside the options
block, since that is where the re-application happens.

Confirm by reading, and state in the report, that `ApplyPortVisibility()` is called **after**
`Graph = new NodeGraph { Options = options }`. It is at `ScriptGraphView.cs:266` today, immediately
after `Graph.SetZoomRange(0.05f, 4f)`, which is already after the construction.

- [ ] **Step 2: Add the two checks**

In `ScriptVisualsTest.cs`, beside the existing canvas-furniture checks (`canvas-has-a-dot-grid`,
`snap-to-grid-stays-off`), add:

```csharp
        Check("canvas-connects-from-the-card-centre", view.Graph.Options.Interaction.ConnectMode == GraphConnectMode.Center);
        Check("centre-disc-leaves-a-square-card-draggable", view.Graph.Options.Interaction.CenterGripRadius * 2f < ScriptCardMetrics.SimpleSquare * 0.5f);
```

The second is the one that matters: it says the disc's diameter is less than half a Simple card's
width, so more than half the card is still body. It fails at the framework's default radius of 12
(24 ≥ 18) and passes at RScript's 8 (16 < 18) — which is what makes it a test rather than a
restatement.

Add the `using` for `GraphConnectMode` if the file does not already have
`Darkraise.Win32UI.Controls` imported.

- [ ] **Step 3: Build and run the suites**

```bash
cd /d/Repositories/Personal/darkraise-modder
dotnet build src/DarkraiseModder/DarkraiseModder.csproj 2>&1 | tail -3
MODDER_SCRIPTVISUALSTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTVIEWTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTEDITTEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
MODDER_SCRIPTARRANGETEST=1 ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Expected: 0 errors, 0 warnings, **0 FAIL** in all four, with two more checks passing in
`SCRIPTVISUALSTEST` than before.

Watch `ScriptViewTest`'s port-visibility checks in particular
(`the-port-chooser-sets-the-pref-and-the-graph`, `the-graph-follows-a-port-pref-set-elsewhere`).
Those are exactly the assertions that would fail if the preset overrode the live preference, which is
the failure mode the spec names.

- [ ] **Step 4: The begin.svr visual check, first**

```bash
MODDER_VERIFY_SCRIPTGRAPH="file=D:\Games Modding\SRHD\_tools\rscript\script\begin.svr,mode=Simple,tidy=organic" \
MODDER_CAPTURE="C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\56d37c77-44e1-4ff4-a187-abb85b93443d\scratchpad\t11-begin-simple.png" \
MODDER_CAPTURE_DELAY=12000 \
  ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Compare against `t10-begin-simple.png` from Task 10. They should be **indistinguishable**: connect
mode is a press-routing decision, not a paint one. If anything differs — cards moved, links re-routed,
ports drawn differently — stop and report; something is reaching further than a press path.

Also capture Standard mode, where the cards are wider and shorter and the `0.35 × min(w, h)` cap
binds instead of the radius:

```bash
MODDER_VERIFY_SCRIPTGRAPH="file=D:\Games Modding\SRHD\_tools\rscript\script\begin.svr,mode=Standard,tidy=organic" \
MODDER_CAPTURE="…\t11-begin-standard.png" MODDER_CAPTURE_DELAY=12000 \
  ./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

- [ ] **Step 5: The arrange corpus, A/B against Task 0**

Same command, same roots.

Expected: `refused`, `identical`, `crossings`, `occlusions` **identical to Task 0 and Task 10**.
Connect mode touches no layout, no routing and no attachment, so there is no mechanism by which these
could move — which is exactly what makes a move here informative. Quote all three sets.

Risk 5 in one line, to check by reading rather than by running: the canvas's four-side ports are
**still there**. `ScriptGraphProjection.cs:605-607` still assigns `EdgeAttachment` per node, and
`RouteEdges` still reassigns handle ids from card positions after every command. Confirm both are
untouched in this diff and say so.

- [ ] **Step 6: Drive it by hand**

```bash
./src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
```

Open a script in the studio, Simple mode. Report each:

- Dragging from a card's middle starts a link; dropping it on another card creates one.
- Dragging from a card's edge still moves the card, and the move still becomes an undoable command.
- The four ports still take a press directly — they are tested before the centre disc, so their role
  as press targets has narrowed rather than ended.
- Zooming out past roughly half scale makes the disc go away and the ports become the only way to
  connect.
- The port-visibility preference still works in both directions.

**Close the app.**

- [ ] **Step 7: Commit**

```bash
csharpier format src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs
git add src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Services/Scripts/ScriptVisualsTest.cs
git commit -m "feat(studio): canvas connects from card centres"
```

---

### Task 12: The phase gate

Close spec 5: pin the preset table by reflection, record the struck `Edges.Attachment` row and the
two carried-over items this phase did not take, and run the whole thing once more.

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs` (append)
- Modify: `docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md`
- Modify: `docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase4-presets-showcase-adoption.md`

- [ ] **Step 1: Pin the table itself**

Append to `GraphPresetTests`:

```csharp
    /// <summary>
    /// A preset must be a whole configuration, not a partial one. Phase 1's gate was that no public
    /// settable member remains on NodeGraph without a group behind it; this is its counterpart —
    /// every factory returns an instance the graph will accept and reconcile, so a preset that left
    /// a group in an invalid state would be caught here rather than at a consumer.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryPreset))]
    public void EveryPresetProducesAnInstanceALiveGraphAccepts(string name)
    {
        var factory = typeof(GraphOptions).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;
        var options = (GraphOptions)factory.Invoke(null, null)!;
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        graph.Options = options;

        Assert.Same(options, graph.Options);
        Assert.True(graph.Options.Viewport.MinZoom > 0f);
        Assert.True(graph.Options.Viewport.MaxZoom >= graph.Options.Viewport.MinZoom);
        Assert.True(graph.Options.Interaction.CenterGripRadius > 0f);
        Assert.True(graph.Options.Interaction.PerimeterHoverBand > 0f);
    }

    public static TheoryData<string> EveryPreset() => new() { "N8n", "DrawIo", "Uml", "RScript" };

    /// <summary>
    /// The four factories the spec ships, by name. A fifth appearing without a documented row — or
    /// one of these quietly disappearing — is a spec change, and this is where it shows up.
    /// </summary>
    [Fact]
    public void TheShippedPresetsAreExactlyTheFourTheSpecNames()
    {
        var factories = typeof(GraphOptions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(GraphOptions) && m.GetParameters().Length == 0)
            .Select(m => m.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { "DrawIo", "N8n", "RScript", "Uml" }, factories);
    }
```

Add `using System.Linq;` and `using System.Reflection;` at the top of the file if they are not there.

- [ ] **Step 2: Run it**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphPresetTests"
```

Expected: PASS. Prove `TheShippedPresetsAreExactlyTheFourTheSpecNames` discriminates by temporarily
adding a fifth no-op factory to `GraphPresets.cs`, watching it fail, and removing it. Record it.

- [ ] **Step 3: Record the design calls in the spec**

Append to the spec's Risks section, as a new section before it:

```markdown
## Erratum — `Edges.Attachment`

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

Two further phase 4 decisions on top of section 4, both recorded in that plan:

- The RScript preset also sets `Interaction.CenterGripRadius = 8`. At the default 12 the disc claims
  two thirds of a 36-unit script card and leaves a drag margin of 2–6 screen pixels across the whole
  working zoom band, which would make positioning — compiled semantics on that canvas — unreachable.
- `GraphNode.Padding` now reaches a consumer-registered template when written per node, while the
  graph default still resolves to zero for one. This resolves the contradiction between this spec's
  findings table and its section-3 body in favour of the body, without letting any preset squeeze a
  consumer's content.
```

- [ ] **Step 4: Record what phase 4 did not take**

Append to this plan file:

```markdown
## What phase 4 deliberately does not do

- **No `Edges.Attachment`.** See the design call above and the spec erratum.
- **No `LabelPlacement.Right`.** The modder places labels below and to the right; the framework enum
  has three members. The narrowed adoption keeps the canvas's own labels, so the gap is still not
  reached, and closing it is still deferred to whenever the modder adopts framework labels.
- **No public padding opt-in for consumer template registration.** Task 4 made the per-NODE override
  reach a consumer template. `RegisterNodeType` still has no public `appliesPadding` flag, and a
  template that wants a blanket inset builds it into its own content the way every other Win32UI
  control does.
- **No investigation of `GraphMinimap.X`/`Y` always being local `(0, 0)`.** `GraphPanel.PerformLayout`
  arranges `Content` at its own origin, so `NodeGraphMinimapTests.MinimapDoesNotPaintEdges` may be
  passing coincidentally. Pre-existing, predates spec 5, and not user-visible — recorded here so it
  is not lost, not fixed here.
- **No framework test migration off the `[Obsolete]` forwarders.** Those tests exercise the
  forwarders on purpose. `samples/` is clear; `tests/` is meant not to be.
- **No band-width tuning for small shapes.** If Task 8's UML actor (40 × 70, interior core 12 units)
  felt unusable under `PerimeterHover`, that is recorded as a finding, not acted on: changing
  `PerimeterHoverBand`'s default would move every `PerimeterHover` consumer at once.
```

- [ ] **Step 5: Full framework suite and build**

```bash
cd /d/Repositories/Personal/darkraise-framework
dotnet build "Darkraise Framework.slnx"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
dotnet build "Darkraise Framework.slnx" 2>&1 | grep "CS0618" | grep -v "tests" | wc -l
dotnet build-server shutdown
```

Expected: zero errors; the suite at Task 0's count plus this phase's new tests, minus the four
replaced ones, with only the known load-sensitive failures; and **0** CS0618 outside `tests/`.

- [ ] **Step 6: Commit**

```bash
csharpier format tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs
git add tests/Darkraise.Tests/Win32UI/GraphPresetTests.cs
git add -f docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase4-presets-showcase-adoption.md
git commit -m "test(nodegraph): pin the shipped preset set"
```

---

## Phase exit criteria

- Each of the four preset factories returns the values its documented row names, asserted directly
  rather than through a default it happens to match, and the two gate tests that pinned "no preset
  sets these yet" are gone.
- `GraphOptions.RScript()` sets `ConnectMode.Center` and a grip radius that leaves more than half a
  36-unit card draggable, and sets nothing the script canvas owns — routing, chrome, placement and
  backdrop all still read as a fresh `GraphOptions` would.
- No preset sets edge attachment, and the spec records why.
- Four samples run: Workflow (n8n), Flowchart (draw.io), UML class diagram (UML), Script canvas
  (RScript), each looked at by hand and reported on.
- `View.NodeGraph(preset)` exists, and a fluent call after it refines the preset rather than being
  discarded by it.
- An outside caption is no longer culled with its footprint, and a left press on one selects its node
  without arming a move.
- An explicit `node.Padding` reaches a consumer-registered template; a graph-wide default still does
  not.
- `dotnet build "Darkraise Framework.slnx"` reports zero errors and **zero CS0618 outside `tests/`**.
- The modder builds with **zero warnings**, all four `MODDER_SCRIPT*TEST` suites report 0 FAIL, and
  the begin.svr captures before and after the preset are indistinguishable.
- The modder's `refused`, `identical`, `crossings` and `occlusions` are **identical** to the Task 0
  baseline at both Task 10 and Task 11. A shift was treated as a regression to investigate, not a
  number to re-pin.
- The script canvas's four-side ports are still present, still assigned per node, and still
  reassigned by `RouteEdges` after every command.
- Exactly two existing framework tests were modified, both named in Task 1.
- The full framework suite passes apart from the known load-sensitive failures.

## What phase 4 deliberately does not do

- **No `Edges.Attachment`.** See "The one genuinely open design call, settled" above, and the spec
  erratum Task 12 adds.
- **No `LabelPlacement.Right`.** The modder places labels below and to the right; the framework enum
  has three members. The narrowed adoption keeps the canvas's own labels, so the gap is still not
  reached, and closing it is still deferred to whenever the modder adopts framework labels.
- **No public padding opt-in for consumer template registration.** Task 4 makes the per-NODE override
  reach a consumer template. `RegisterNodeType` still has no public `appliesPadding` flag, and a
  template that wants a blanket inset builds it into its own content the way every other Win32UI
  control does.
- **No investigation of `GraphMinimap.X`/`Y` always being local `(0, 0)`.** `GraphPanel.PerformLayout`
  arranges `Content` at its own origin, so `NodeGraphMinimapTests.MinimapDoesNotPaintEdges` may be
  passing coincidentally. Pre-existing, predates spec 5, and not user-visible — recorded so it is not
  lost, not fixed here.
- **No framework test migration off the `[Obsolete]` forwarders.** Those tests exercise the
  forwarders on purpose. `samples/` is cleared; `tests/` is meant not to be.
- **No band-width tuning for small shapes.** If Task 8's UML actor (40 × 70, interior core 12 units)
  feels unusable under `PerimeterHover`, that is recorded as a finding, not acted on: changing
  `PerimeterHoverBand`'s default would move every `PerimeterHover` consumer at once.
- **One exception to "no new test seams."** `GraphMinimap.ContentInset` and `FitPadding` move from
  `private const` to `internal const` so `NodeGraphVisualBoundsTests` reads the values the minimap
  actually uses instead of mirroring them as a second local copy — a stale mirror is a test that
  silently stops testing the thing it names. Every other assertion in this phase still goes through
  a seam that already existed.
- **No kind-checking for `ReadDash` or the root `version` key.** `NodeGraph.Json.cs`'s `ReadDash`
  array reads (around lines 486-488) and the root `version` read (around line 304) bypass
  `TryReadOptional` entirely, so neither names the offending key when it refuses — a larger and
  differently-shaped gap than the `zIndex` one this phase closed, needing kind-check plumbing for
  arrays. Two reviewers judged leaving it out of scope defensible but said it must not be dropped.
- **No pointer-driven interaction verification.** There is no way to drive mouse input against a
  native custom-painted Win32 window in this environment, so hover-to-connect, mid-body drag,
  corner resize, Ctrl+click deselect and grid-snap were verified mechanically through test seams
  rather than by hand across the showcase tasks. Genuine feel remains an owner judgement.

Task 12, Step 4 revisits this section and folds in whatever Tasks 8 and 9 actually found by eye.
