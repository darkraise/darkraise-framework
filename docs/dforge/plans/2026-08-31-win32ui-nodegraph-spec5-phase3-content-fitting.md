# NodeGraph Spec 5, Phase 3 — Content-Fitting Non-Box Nodes

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make a node's footprint follow its content. Padding moves off the built-in template and
onto the host, chrome becomes a paint-time decision that can be turned off without leaving a
card-sized hole, an outside label stops being a shape-only feature, and the rectangle the user can
see stops being confused with the rectangle layout reserves.

**Architecture:** Five new node options join phase 1's `Nodes` group — `Chrome`, `Padding`,
`MinSize`, `LabelPlacement` and `LabelInFootprint` — each with a nullable per-node override that
inherits when left null. `GraphNodeHost` insets its children by the resolved padding and the
measure adds the same inset back, so a built-in card ends up the size its content actually needs.
The inset applies only to templates that opt in: `RegisterNodeType` gains an internal
`appliesPadding` flag that the three built-in card types set and every consumer registration leaves
false. A caption placed `Below` or `Above` is painted by the host in its foreground pass, outside
the box, and the graph gains a **visual bounds** — footprint union caption — used by the six
consumers where the user can see the difference and by nothing else. `JsonSchemaVersion` goes to 4,
where an absent or null key means "inherit" rather than "the historical default".

**Tech Stack:** C# 13 / .NET 10 (`net10.0-windows`), `Darkraise.Win32UI`, xUnit
(`Darkraise.Tests`), csharpier (printWidth 130).

**Spec:** `docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md`
— section 3, "Content-fitting non-box nodes", plus the JSON compatibility rule in section 1. Read
it alongside this plan; its Risks section is a design constraint here, not a footnote.

**Predecessors:** phase 1 (`2026-08-31-win32ui-nodegraph-spec5-phase1-options-spine.md`) and phase 2
(`2026-08-31-win32ui-nodegraph-spec5-phase2-connect-modes.md`), both landed on `master` at
`55555183`. `GraphOptions` and its five groups exist; `GraphConnectMode`, `EffectiveConnectMode`
and the centre ring exist.

**Branch:** `feat/nodegraph-content-fitting`, cut from `master` at `55555183`.

---

## What the spike found, and how it changes the phase

Before this plan was written the padding move was prototyped on a scratch copy and the whole
NodeGraph test suite run against it. Two findings change what the tasks below must do, and both
contradict something the spec assumed.

**1. `Control.Padding` is paint-only. The built-in card never measured its own padding.**
`BuildLabelCard` builds `View.Label(name).Padding(Tokens.ContainerPadding)`, but `Label` is not a
container, and only container layouts consume `Padding` (`ContainerControl` hands it to the layout
manager). `Label.MeasureOverride` ignores it entirely. Measured on `master`, a default node labelled
"Hello" is **32 x 20 graph units** — the text plus two units — while its label paints its text inset
by 16 inside that 32 x 20 box, i.e. mostly clipped.

So the spec's "Box sizing is preserved exactly because of that coordinated strip" is wrong on its
premise. Stripping the template's padding and adding it on the host **does** change built-in card
sizes: the same node becomes 64 x 52. That is a fix, not a regression — today's card clips its own
name — but it must be stated as a size change rather than smuggled in as a no-op. Task 4 pins the
new arithmetic explicitly for that reason.

**2. The blast radius is one test.** With the padding moved, the full NodeGraph/Graph filter
(1,158 tests) produced exactly one real failure:
`NodeGraphHostTests.HostChildren_StayArrangedAtLogicalSizeUnderZoom`, which asserts a child is
arranged at the node's logical size. It is about zoom independence, not padding, and it adds a bare
`Panel` to a built-in-card host. Task 4 adapts its fixture — the node gets `Chrome = NodeChrome.None`
so padding is zero and the test keeps asserting exactly what it was written to assert. That, plus
the version string in `NodeGraphJsonV3Tests.WritesVersionThree` (Task 9), are the **only two**
existing tests this phase may touch.

---

## Design decisions this plan makes on top of the spec

The spec leaves four things underdetermined. Each is settled here, with the reasoning, so an
implementer does not have to re-derive it and a reviewer can disagree with the decision rather than
with the code.

**A. Only the three card templates opt into padding — `ShapeContent` does not.** The spec names
`ShapeContent` alongside `BuildLabelCard` as needing its "internal padding" stripped. `ShapeContent`
has no content padding to strip: its `MeasureOverride` returns the geometry's `DefaultSize`, and
what looks like padding is `IShapeGeometry.LabelRect`'s inset, which is per-shape and often
proportional (`w / 4` on a diamond) rather than a constant a host inset could reproduce. More to the
point, a shape's outline **is** its box: insetting the content would shrink the drawn shape while
edge anchoring kept using the full footprint. So shapes resolve padding to zero by the same rule
consumer templates do, and `NodeGraphShapeContentTests`'s pinned 100 x 90 measurement stands
unchanged. Risk 1's purpose — nothing is padded twice — is met by the opt-in itself.

**B. `Chrome` decides padding and the card box; `MinSize` defaults to nothing.** `NodeChrome.Box`
resolves padding to `Tokens.ContainerPadding`; `NodeChrome.None` resolves padding to zero and floors
`MinSize` at `0 x 0` whatever the graph default says. `Options.Nodes.MinSize` itself defaults to
`0 x 0`, so a graph that sets nothing gets exactly the measured size — the spec's "`None` resolves
to a `0 x 0` minimum" is honoured without inventing a non-zero `Box` minimum that would move every
existing node.

**C. `Chrome.None` paints like today's `ShowBackground = false`.** No surface, no resting border,
but the selection ring and the hover border stay: an icon-only node the user has selected must still
show that it is selected. `ShowBackground` remains what it is — a paint-only flag that changes no
size — and `Chrome` is the one that also drops the padding and the minimum.

**D. `LabelInFootprint` reserves a caption band inside the footprint; the box spans all of it.**
When it is on and the placement is outside, the measure adds the caption band's height and the host
arranges its children into the box minus that band. The card border therefore encloses the caption,
which is exactly what the modder's `ScriptCardMetrics` does by hand and what the spec cites it for.
Two consequences, recorded rather than hidden: on a **shape** node with `LabelInFootprint` on, edge
anchoring still uses the whole footprint including the band, so an edge meets the box a band-height
away from the outline; and a node with an explicit `Width`/`Height` is unaffected by any of this,
because an explicit size overrules measurement. Neither reaches a shipping preset — only RScript
sets `LabelInFootprint`, and its cards are explicitly sized.

**E. `edgeAttachment` is left out of the version-4 inherit rule.** The spec's version table names it
alongside `labelPlacement`, but `Edges.Attachment` — the graph default it would inherit from — does
not exist yet and is not in this phase's scope. With nothing to inherit, absent would mean `Fixed`
under both versions and the rule would be vacuous. The rule covers `labelPlacement` and the four
keys this phase introduces; `edgeAttachment` joins it when `Edges.Attachment` lands.

---

## Global Constraints

- **Zero third-party dependencies.** `Darkraise.Win32UI` uses the .NET BCL and the framework's own
  code only.
- **Build command:** `dotnet build "Darkraise Framework.slnx"`. **Test command:**
  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`.
- **Format only the files you touched:** `csharpier format <path> <path> ...`, naming them
  explicitly. Use the standalone global tool — **not** `dotnet csharpier`, which fails here: there
  is no tool manifest in this repo. **Never run `csharpier format .`**: the installed csharpier
  disagrees with how roughly 180 already-committed files are formatted, so a repo-wide run buries
  the task's diff in unrelated churn. That drift is pre-existing and is not yours to fix.
- **`git add` explicit paths, never a directory.** Each task's commit step names its paths.
- **After any build or test session run `dotnet build-server shutdown`.**
- **File-scoped namespaces, nullable enabled, primary constructors, collection expressions.**
- **Comments explain WHY, never WHAT.** Match the density of the surrounding NodeGraph files, which
  is high and reason-giving. Never reference this plan, this phase, or a task number in a comment.
- **English only** in code, comments, tests and commit messages.
- **Commit format:** `<type>(<scope>): <subject>`, subject no longer than **50 characters**
  including the `<type>(<scope>): ` prefix, imperative, no trailing period. Scope is `nodegraph`
  throughout this phase.
- **New numeric constants AND field initialisers need `[ThemeExempt("...")]`** with a reason string.
  `DRUI020` is enforced at error severity in this control and fires on a bare numeric default in an
  options group's backing field just as it does on a `const`. Prefer reusing the already-exempt
  `ShapeMath.LabelStripHeight` / `LabelStripGap` over introducing new caption metrics.
- **Do not modify an existing test to accommodate this phase**, with exactly two exceptions, both
  named in their tasks: `NodeGraphHostTests.HostChildren_StayArrangedAtLogicalSizeUnderZoom`
  (Task 4, a fixture change) and `NodeGraphJsonV3Tests.WritesVersionThree` (Task 9, a version
  string). A pinned invalidation or paint counter that moves is a regression to investigate.
- **Known-flaky baseline.** Under full-suite load these fail and pass in isolation:
  `StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`,
  `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, and three `CalendarRangeFocusTests`.
  The Calendar three fail even in a small filtered run and are unrelated to NodeGraph. Baseline on
  `master` at `55555183`: **11,763 passed / 3 failed / 1 skipped**.
- **Test class convention.** NodeGraph test classes carry `[Collection("ThemeManager")]` and call
  `ThemeManager.Initialize()` in the constructor. A graph under test is constructed with
  `IsVisualNode = true` and arranged via `graph.ArrangeOverride(new Rectangle(0, 0, W, H))` before
  any hit-test, or screen-to-graph mapping is meaningless.
- **Reuse the test seams that exist; do not invent parallel ones.** `NodeGraph` already exposes
  `CurrentModeForTests`, `IsConnectingForTests`, `HostFor(GraphNode)`, `OnHostPressedForTests`,
  `OnMouseMoveForTests`, `OnMouseUpForTests`, `SetDragThresholdForTests`, `HandleKeyForTests`,
  `PaintOrderForTests`, `TopmostFirstForTests`, `NodeAtForTests`, `EffectiveConnectModeForTests`,
  `SelectEdgeForTests` and the paint counters. `UpdateHover(int, int)`, `HoveredNode`,
  `HoveredHandle` and `NodeCentre` are `internal` and callable from tests directly.
  `NodeGraphCenterConnectTests.TwoCards/HostOf/PressAt` are `internal static` helpers other test
  classes already reuse.
- **Painting is asserted through `VisualTreeRenderer.Render(graph, ctx, W, H)` with a
  `RecordingDrawingContext`** (`ctx.Rects` carry `Op`/`Color`, `ctx.Texts` carry `Text`/`X`/`Y`).
  There is no `NullDrawingContext`.
- **Verify every test coordinate against the node's port hit circles before concluding a failing
  test found a production bug.** Ports sit on the node edge with a 6-unit hit radius and `HandleAt`
  runs before the body affordances. Phase 2 lost time to this three times.

---

## File Structure

**New production files**

| File | Responsibility |
| --- | --- |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeChrome.cs` | The two-member public enum. |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs` | Resolution of chrome, padding, min size, label placement and label-in-footprint; the measured-size arithmetic; visual bounds. |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeLabel.cs` | The caption rectangle for template nodes. |

**Modified production files**

| File | Change |
| --- | --- |
| `Options/GraphNodeOptions.cs` | `Chrome`, `Padding`, `MinSize`, `LabelPlacement`, `LabelInFootprint`. |
| `NodeGraph.Options.cs` | An `OnOptionChanged` arm remeasuring on a metric change; `Chrome` added to `ReconciledOptions`. |
| `GraphNode.cs` | `Chrome?`, `Padding?`, `MinSize?`, `LabelInFootprint?` and their notification. |
| `GraphNodeStyle.cs` | `LabelPlacement` becomes `LabelPlacement?`. |
| `NodeTypeRegistry.cs` | `NodeTypeRegistration.AppliesPadding`. |
| `NodeGraph.cs` | `BuildLabelCard` loses its padding; measurement routes through the new arithmetic; the built-in registrations opt in; the built-in label hides when the caption moves out. |
| `GraphNodeHost.cs` | Children arranged into the padded content rect; `Chrome.None` box style; the caption painted in the foreground pass. |
| `ShapeContent.cs` | Reads the resolved placement instead of the raw style value. |
| `NodeGraph.LabelEdit.cs` | `LabelRectFor` returns the caption rect for an outside label on a template node. |
| `NodeGraph.Viewport.cs` | `FitView` bounds from visual bounds. |
| `GraphMinimap.cs` | Bounds and node rectangles from visual bounds. |
| `NodeGraph.Selection.cs` | Marquee hit from visual bounds. |
| `NodeGraph.Hover.cs` | `NodeAt` hit from visual bounds. |
| `NodeGraph.Overlay.cs` | `AnchorToNode` anchors off visual bounds. |
| `NodeGraph.Json.cs` | Schema 4, the nullable writes, the version-gated reads. |

**New test files**

| File | Covers |
| --- | --- |
| `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsOptionsTests.cs` | Task 1. |
| `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsResolutionTests.cs` | Task 2. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs` | Tasks 3, 4. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs` | Tasks 5, 6, 9. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs` | Task 7. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs` | Task 8. |

---
### Task 1: The node metric options

Five properties onto the `Nodes` group and the chrome enum they select from. No behaviour: nothing
reads any of them yet.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeChrome.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsOptionsTests.cs`

**Interfaces:**
- Consumes: `GraphOptionsGroup.Set<T>(ref T, T, string?)`, phase 1's protected notifier.
- Produces:
  - `public enum NodeChrome { Box, None }`
  - `GraphNodeOptions.Chrome` returning `NodeChrome`, default `Box`
  - `GraphNodeOptions.Padding` returning `float?`, default `null` ("take it from the chrome")
  - `GraphNodeOptions.MinSize` returning `GraphSize`, default `0 x 0`
  - `GraphNodeOptions.LabelPlacement` returning `LabelPlacement`, default `Inside`
  - `GraphNodeOptions.LabelInFootprint` returning `bool`, default `false`
  - `internal static GraphNodeOptions.RequirePadding(float?, string)` and `RequireMinSize(GraphSize?, string)`,
    shared with the per-node overrides Task 2 adds

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsOptionsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphNodeMetricsOptionsTests
{
    [Fact]
    public void TheDefaultsReproduceTodaysNodeSoNothingMovesUntilAConsumerAsks()
    {
        var options = new GraphOptions();

        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Null(options.Nodes.Padding);
        Assert.Equal(new GraphSize(0f, 0f), options.Nodes.MinSize);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
    }

    [Fact]
    public void EachNewPropertyRaisesItsOwnNameSoTheControlCanRouteTheSideEffect()
    {
        var options = new GraphOptions();
        List<string> raised = [];
        options.Nodes.Changed = raised.Add;

        options.Nodes.Chrome = NodeChrome.None;
        options.Nodes.Padding = 4f;
        options.Nodes.MinSize = new GraphSize(80f, 40f);
        options.Nodes.LabelPlacement = LabelPlacement.Below;
        options.Nodes.LabelInFootprint = true;

        Assert.Equal(["Chrome", "Padding", "MinSize", "LabelPlacement", "LabelInFootprint"], raised);
    }

    [Fact]
    public void AWriteOfTheSameValueIsSilent()
    {
        var options = new GraphOptions();
        options.Nodes.Chrome = NodeChrome.None;

        List<string> raised = [];
        options.Nodes.Changed = raised.Add;
        options.Nodes.Chrome = NodeChrome.None;
        options.Nodes.Padding = null;

        Assert.Empty(raised);
    }

    [Fact]
    public void ZeroPaddingIsAValueButANegativeOrNonFiniteOneIsNot()
    {
        var options = new GraphOptions();

        options.Nodes.Padding = 0f;
        Assert.Equal(0f, options.Nodes.Padding);

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = float.PositiveInfinity);
    }

    [Fact]
    public void AMinimumThatCouldNotBoundAMeasurementIsRejected()
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.MinSize = new GraphSize(-1f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.MinSize = new GraphSize(0f, float.NaN));
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphNodeMetricsOptionsTests"`

Expected: build failure — `NodeChrome` does not exist, `Chrome` is not a member of `GraphNodeOptions`.

- [ ] **Step 3: Add the enum**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeChrome.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// How much box a node carries around its content. Chrome is a paint-time decision that also
/// decides what the node reserves for it: dropping the box has to drop the padding and the minimum
/// too, or a node with no visible card would still occupy a card-sized hole in the layout.
/// </summary>
public enum NodeChrome
{
    /// <summary>A card: a surface, a border, and the theme's container padding around the content.</summary>
    Box,

    /// <summary>No card. Zero padding and no minimum, so the content alone decides the footprint.</summary>
    None,
}
```

Note the member order: `Box` must be the zero value, so the group's backing field needs no
initialiser and `DRUI020` has no numeric to complain about.

- [ ] **Step 4: Add the five properties**

Replace `Options/GraphNodeOptions.cs` with:

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Graph-wide node defaults. Each has a nullable per-node override that inherits from here.</summary>
public sealed class GraphNodeOptions : GraphOptionsGroup
{
    private GraphHandleVisibility _handleVisibility;

    private NodeChrome _chrome;

    private float? _padding;

    private GraphSize _minSize;

    private LabelPlacement _labelPlacement;

    private bool _labelInFootprint;

    public GraphHandleVisibility HandleVisibility { get => _handleVisibility; set => Set(ref _handleVisibility, value); }

    /// <summary>Whether a node carries a card by default; see <see cref="NodeChrome"/>.</summary>
    public NodeChrome Chrome { get => _chrome; set => Set(ref _chrome, value); }

    /// <summary>
    /// Space between a node's box and its content, in graph units. Null does not mean zero: it means
    /// "whatever the chrome implies", which is the theme's container padding for a box and nothing
    /// for a node without one. Left null a theme change moves the padding with it, which is why it
    /// is not simply defaulted to a number here.
    /// </summary>
    public float? Padding
    {
        get => _padding;
        set
        {
            RequirePadding(value, nameof(Padding));
            Set(ref _padding, value);
        }
    }

    /// <summary>
    /// A floor on the MEASURED footprint, in graph units — distinct from <see cref="GraphNode.MinWidth"/>
    /// and <see cref="GraphNode.MinHeight"/>, which bound the resize gesture and are unaffected by this.
    /// Zero by default so a graph that sets nothing gets exactly what its content measures.
    /// </summary>
    public GraphSize MinSize
    {
        get => _minSize;
        set
        {
            RequireMinSize(value, nameof(MinSize));
            Set(ref _minSize, value);
        }
    }

    /// <summary>Where a node's name is drawn relative to its box.</summary>
    public LabelPlacement LabelPlacement { get => _labelPlacement; set => Set(ref _labelPlacement, value); }

    /// <summary>
    /// Whether an outside caption is part of the footprint layout and routing see, rather than paint
    /// alone. Off by default: the tightest packing is the one that ignores a caption, and a consumer
    /// that wants the space reserved is doing so deliberately.
    /// </summary>
    public bool LabelInFootprint { get => _labelInFootprint; set => Set(ref _labelInFootprint, value); }

    /// <summary>
    /// Shared with the per-node override so a value is held to the same contract wherever it is
    /// written. A negative padding is not a smaller inset, it is content pushed outside its own box.
    /// </summary>
    internal static void RequirePadding(float? value, [CallerMemberName] string? name = null)
    {
        if (value is { } padding && (!float.IsFinite(padding) || padding < 0f))
            throw new ArgumentOutOfRangeException(name, padding, "Node padding must be finite and non-negative.");
    }

    /// <summary>Shared with the per-node override; see <see cref="RequirePadding"/>.</summary>
    internal static void RequireMinSize(GraphSize? value, [CallerMemberName] string? name = null)
    {
        if (value is not { } size)
            return;

        if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width < 0f || size.Height < 0f)
            throw new ArgumentOutOfRangeException(name, size, "A node minimum size must be finite and non-negative.");
    }
}
```

- [ ] **Step 5: Route the change**

In `NodeGraph.Options.cs`, add an arm beside the existing `GraphNodeOptions.HandleVisibility` case:

```csharp
            case nameof(GraphNodeOptions.Chrome):
            case nameof(GraphNodeOptions.Padding):
            case nameof(GraphNodeOptions.MinSize):
            case nameof(GraphNodeOptions.LabelPlacement):
            case nameof(GraphNodeOptions.LabelInFootprint):
                Invalidate();
                break;
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphNodeMetricsOptionsTests"`

Expected: PASS, 5 tests.

- [ ] **Step 7: Confirm the phase-1 gate still holds**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphOptionsGateTests|FullyQualifiedName~GraphOptionsWiringTests|FullyQualifiedName~GraphPresetTests"`

Expected: PASS. `OptionNamesAreUniqueAcrossTheGroups` is the one that matters — none of the five new
names may collide with a member of another group. Note `Chrome` is a property on `GraphNodeOptions`
and also the name of a *group* on `GraphOptions`; the gate only compares the five group types, so
there is no collision, but do not rename either — the spec names both.

- [ ] **Step 8: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeChrome.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/GraphNodeMetricsOptionsTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeChrome.cs src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphNodeOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/GraphNodeMetricsOptionsTests.cs
git commit -m "feat(nodegraph): add the node metric options"
```

---

### Task 2: Per-node overrides, resolution, and the padding opt-in

The nullable per-node properties, the resolution chain that turns them plus the graph defaults into
one answer, and the registry flag that keeps padding away from consumer templates. Still no
behaviour: nothing calls the resolution yet.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeStyle.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeTypeRegistry.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsResolutionTests.cs`

**Interfaces:**
- Produces:
  - `GraphNode.Chrome` (`NodeChrome?`), `GraphNode.Padding` (`float?`), `GraphNode.MinSize`
    (`GraphSize?`), `GraphNode.LabelInFootprint` (`bool?`), all null-inherits
  - `GraphNodeStyle.LabelPlacement` becomes `LabelPlacement?`
  - `NodeGraph.ResolvedChrome/ResolvedPadding/ResolvedMinSize/ResolvedLabelPlacement/ResolvedLabelInFootprint`,
    all `internal`
  - `NodeGraph.OnNodeMetricsChanged(GraphNode)`, `internal`
  - `NodeTypeRegistration.AppliesPadding`, and an internal `RegisterNodeType` overload carrying it

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphNodeMetricsResolutionTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphNodeMetricsResolutionTests
{
    public GraphNodeMetricsResolutionTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Card(NodeGraph graph, string id = "a")
    {
        var node = new GraphNode { Id = id, Label = "Hello" };
        graph.Nodes.Add(node);
        return node;
    }

    [Fact]
    public void ANullOverrideInheritsTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(NodeChrome.None, graph.ResolvedChrome(node));
        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(node));
        Assert.True(graph.ResolvedLabelInFootprint(node));
    }

    [Fact]
    public void APerNodeValueWinsOverTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        node.Chrome = NodeChrome.Box;
        node.Style.LabelPlacement = LabelPlacement.Above;

        Assert.Equal(NodeChrome.Box, graph.ResolvedChrome(node));
        Assert.Equal(LabelPlacement.Above, graph.ResolvedLabelPlacement(node));
    }

    [Fact]
    public void ABuiltInCardTakesTheThemesContainerPaddingWhenNothingOverridesIt()
    {
        var graph = Canvas();
        var node = Card(graph);

        Assert.Equal(ThemeManager.Current.ContainerPadding, graph.ResolvedPadding(node), 3);
    }

    [Fact]
    public void AConsumerRegisteredTemplateGetsNoPaddingWhateverTheGraphSays()
    {
        var graph = Canvas();
        graph.RegisterNodeType("custom", _ => new Panel { Width = 40, Height = 20, IsVisualNode = true });
        graph.Options.Nodes.Padding = 24f;

        var node = new GraphNode { Id = "c", Type = "custom" };
        graph.Nodes.Add(node);

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void AShapeGetsNoPaddingBecauseItsOutlineIsItsBox()
    {
        var graph = Canvas();
        graph.Options.Nodes.Padding = 24f;

        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
        };
        graph.Nodes.Add(node);

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void ChromeNoneZeroesBothThePaddingAndTheMinimum()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Padding = 24f;
        graph.Options.Nodes.MinSize = new GraphSize(120f, 60f);
        node.Chrome = NodeChrome.None;

        Assert.Equal(0f, graph.ResolvedPadding(node));
        Assert.Equal(new GraphSize(0f, 0f), graph.ResolvedMinSize(node));
    }

    [Fact]
    public void AnExplicitPaddingOfZeroIsHonouredRatherThanTreatedAsAbsent()
    {
        var graph = Canvas();
        var node = Card(graph);
        node.Padding = 0f;

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void APerNodeMetricWriteNotifiesTheGraphSoTheNodeCanBeReMeasured()
    {
        var graph = Canvas();
        var node = Card(graph);
        int before = graph.RestyleCountForTests;

        node.Chrome = NodeChrome.None;

        Assert.True(graph.RestyleCountForTests > before);
    }

    [Fact]
    public void ANodeMetricRejectsAValueThatCouldNotBeAnInset()
    {
        var graph = Canvas();
        var node = Card(graph);

        Assert.Throws<ArgumentOutOfRangeException>(() => node.Padding = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => node.MinSize = new GraphSize(float.NaN, 0f));
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphNodeMetricsResolutionTests"`

Expected: build failure — `GraphNode.Chrome` and `NodeGraph.ResolvedChrome` do not exist.

- [ ] **Step 3: Make the style's placement nullable**

In `GraphNodeStyle.cs`, change the field and property:

```csharp
    private LabelPlacement? _labelPlacement;

    /// <summary>
    /// Where this node's name is drawn, or null to inherit the graph's
    /// <see cref="GraphNodeOptions.LabelPlacement"/>. It stays on the style rather than moving to
    /// <see cref="GraphNode"/> because it already serialises inside the style object — splitting the
    /// concept across two objects would split it across two JSON locations too.
    /// </summary>
    public LabelPlacement? LabelPlacement
    {
        get => _labelPlacement;
        set => Set(ref _labelPlacement, value);
    }
```

- [ ] **Step 4: Add the per-node overrides**

In `GraphNode.cs`, add `using Darkraise.Win32UI.Layout.Graph;` if it is not already there (it is —
`GraphRect` comes from it), and add these after `EdgeAttachment`:

```csharp
    private NodeChrome? _chrome;

    /// <summary>
    /// This node's box, or null to inherit <see cref="GraphNodeOptions.Chrome"/>. Chrome decides
    /// padding and the measurement floor as well as what is painted, so a change re-derives the
    /// footprint rather than merely repainting.
    /// </summary>
    public NodeChrome? Chrome
    {
        get => _chrome;
        set
        {
            if (_chrome == value)
                return;
            _chrome = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private float? _padding;

    /// <summary>Space between this node's box and its content, or null to inherit. See
    /// <see cref="GraphNodeOptions.Padding"/> for why null is not zero.</summary>
    public float? Padding
    {
        get => _padding;
        set
        {
            GraphNodeOptions.RequirePadding(value, nameof(Padding));
            if (_padding == value)
                return;
            _padding = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private GraphSize? _minSize;

    /// <summary>
    /// A floor on this node's MEASURED footprint, or null to inherit. Unrelated to
    /// <see cref="MinWidth"/>/<see cref="MinHeight"/>, which bound the resize gesture and are
    /// deliberately left alone.
    /// </summary>
    public GraphSize? MinSize
    {
        get => _minSize;
        set
        {
            GraphNodeOptions.RequireMinSize(value, nameof(MinSize));
            if (_minSize == value)
                return;
            _minSize = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private bool? _labelInFootprint;

    /// <summary>Whether an outside caption is part of this node's footprint, or null to inherit.</summary>
    public bool? LabelInFootprint
    {
        get => _labelInFootprint;
        set
        {
            if (_labelInFootprint == value)
                return;
            _labelInFootprint = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }
```

- [ ] **Step 5: Carry the padding opt-in on the registration**

Replace `NodeTypeRegistry.cs` with:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A registered node template: the factory that builds its content, its default handles, and
/// whether the host insets that content by the node's resolved padding.
/// </summary>
internal readonly record struct NodeTypeRegistration(
    Func<GraphNode, Control> Factory,
    IReadOnlyList<GraphHandle>? DefaultHandles,
    bool AppliesPadding
);

/// <summary>Maps a node's <see cref="GraphNode.Type"/> to the template that renders it.</summary>
internal sealed class NodeTypeRegistry
{
    private readonly Dictionary<string, NodeTypeRegistration> _registrations = new(StringComparer.Ordinal);

    internal void Register(string type, Func<GraphNode, Control> factory, IReadOnlyList<GraphHandle>? defaultHandles, bool appliesPadding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(factory);
        _registrations[type] = new NodeTypeRegistration(factory, defaultHandles, appliesPadding);
    }

    internal bool TryGet(string type, out NodeTypeRegistration registration) =>
        _registrations.TryGetValue(type, out registration);
}
```

In `NodeGraph.cs`, split the public registration from the internal one that can opt in:

```csharp
    /// <summary>
    /// Register a template that builds the content control for nodes of the given type. Content is
    /// arranged to fill the node's box: a consumer template measures and lays itself out exactly as
    /// it does today, and the graph's node padding never reaches it — not through the graph default
    /// and not through <see cref="GraphNode.Padding"/> either, because content written to fill its
    /// own box is squeezed by an inset however that inset was configured. A template that wants the
    /// host to inset its content builds the inset into the content, the way every other Win32UI
    /// control does.
    /// </summary>
    public void RegisterNodeType(
        string type,
        Func<GraphNode, Control> contentFactory,
        IReadOnlyList<GraphHandle>? defaultHandles = null
    ) => _nodeTypes.Register(type, contentFactory, defaultHandles, appliesPadding: false);

    private void RegisterPaddedNodeType(string type, Func<GraphNode, Control> contentFactory, IReadOnlyList<GraphHandle>? defaultHandles) =>
        _nodeTypes.Register(type, contentFactory, defaultHandles, appliesPadding: true);
```

Then change the three card registrations in `RegisterBuiltInNodeTypes` from `RegisterNodeType` to
`RegisterPaddedNodeType` — `"default"`, `"input"` and `"output"`. Leave `"shape"` on
`RegisterNodeType`: a shape's outline is its box, so insetting it would shrink the drawn shape while
edge anchoring kept using the full footprint.

Because `RegisterPaddedNodeType` takes `defaultHandles` positionally rather than optionally, the
`"input"` and `"output"` registrations keep passing their arrays as they do now.

There is deliberately no public way for a consumer to opt in. The registration flag is the **only**
switch: `GraphNode.Padding` set on a node whose template did not opt in still resolves to zero,
because a per-node value squeezing content written to fill its box is the same regression the flag
exists to prevent, one node at a time. Adding a public flag is a spec change, not an implementer's
call.

- [ ] **Step 6: Add the resolution**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>This node's box: its own answer when it has one, otherwise the graph's.</summary>
    internal NodeChrome ResolvedChrome(GraphNode node) => node.Chrome ?? Options.Nodes.Chrome;

    /// <summary>
    /// The inset between this node's box and its content, in graph units. Zero for every template
    /// the graph did not register itself: a consumer's content is laid out to fill the box it is
    /// given, so insetting it would squeeze content that was never written to be squeezed — and it
    /// would do so the moment a graph-wide default changed, which is not a change any consumer asked
    /// for. Zero for a node with no chrome as well, since there is no box to be inside of.
    /// </summary>
    internal float ResolvedPadding(GraphNode node)
    {
        if (!_nodeTypes.TryGet(node.Type, out var registration) || !registration.AppliesPadding)
            return 0f;

        if (ResolvedChrome(node) == NodeChrome.None)
            return 0f;

        return node.Padding ?? Options.Nodes.Padding ?? Tokens.ContainerPadding;
    }

    /// <summary>
    /// The floor on this node's measured footprint. A node with no chrome has none whatever the graph
    /// says: the whole point of dropping the box is that the content alone decides the size.
    /// </summary>
    internal GraphSize ResolvedMinSize(GraphNode node) =>
        ResolvedChrome(node) == NodeChrome.None ? default : node.MinSize ?? Options.Nodes.MinSize;

    /// <summary>Where this node's name is drawn.</summary>
    internal LabelPlacement ResolvedLabelPlacement(GraphNode node) => node.Style.LabelPlacement ?? Options.Nodes.LabelPlacement;

    /// <summary>Whether an outside caption is part of what layout and routing see.</summary>
    internal bool ResolvedLabelInFootprint(GraphNode node) => node.LabelInFootprint ?? Options.Nodes.LabelInFootprint;

    /// <summary>
    /// A metric that decides how big the node is, rather than only how it looks. Re-derives the
    /// footprint before restyling: the host's box style is computed from a size the measurement has
    /// to have settled first.
    /// </summary>
    internal void OnNodeMetricsChanged(GraphNode node)
    {
        RemeasureContent(node);
        OnNodeRestyled(node);
    }
}
```

`Tokens` is `Control`'s protected `ThemeManager.Current`, so this compiles inside the partial and
follows a theme switch without caching.

- [ ] **Step 7: Fix the two production readers of the now-nullable placement**

`ShapeContent.PaintLabel` and `NodeGraph.LabelEdit.LabelRectFor` both read
`node.Style.LabelPlacement` and no longer compile. Point both at the resolution:

In `ShapeContent.cs`, inside `PaintLabel`:

```csharp
        // The node's owner is the only thing that can resolve an inherited placement; a shape built
        // for a node not yet in a graph falls back to its own value and then to Inside.
        var placement = _node.Owner?.ResolvedLabelPlacement(_node) ?? _node.Style.LabelPlacement ?? LabelPlacement.Inside;
        var rect = geometry.LabelRect(w, h, placement);
```

In `NodeGraph.LabelEdit.cs`, inside `LabelRectFor`:

```csharp
            var rect = ShapeGeometryRegistry.For(shape).LabelRect(node.EffectiveWidth, node.EffectiveHeight, ResolvedLabelPlacement(node));
```

- [ ] **Step 8: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphNodeMetricsResolutionTests"`

Expected: PASS, 9 tests.

- [ ] **Step 9: Confirm nothing moved**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI.NodeGraph|FullyQualifiedName~Win32UI.Graph"`

Expected: PASS apart from the known load-sensitive timing tests. No existing test may have been
touched to get here — the resolution is not wired to anything yet, so any failure is a real
regression in the nullability change.

- [ ] **Step 10: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeStyle.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeTypeRegistry.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs tests/Darkraise.Tests/Win32UI/GraphNodeMetricsResolutionTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeStyle.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeTypeRegistry.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/ShapeContent.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs tests/Darkraise.Tests/Win32UI/GraphNodeMetricsResolutionTests.cs
git commit -m "feat(nodegraph): resolve per-node metrics"
```

---
### Task 3: Host padding and the template strip

The one change risk 1 says must be atomic: the built-in card gives up its own padding in the same
commit the host starts applying it. Also where `MinSize` becomes a real floor.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`
- Modify (**deliberate exception**): `tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs`

**Interfaces:**
- Produces: `NodeGraph.ContentRect(GraphNode)` returning `GraphBounds` in node-local graph units;
  `NodeGraph.ApplyMeasuredSize(GraphNode, Size)`; `NodeGraph.RemeasureAllContent()`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPaddingTests
{
    public NodeGraphPaddingTests() => ThemeManager.Initialize();

    internal static NodeGraph Canvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    internal static (GraphNode Node, Control Content) Card(NodeGraph graph, string id = "a", string label = "Hello")
    {
        var node = new GraphNode { Id = id, Label = label };
        graph.Nodes.Add(node);
        return (node, graph.HostFor(node)!.Children[0]);
    }

    private static int Pad => ThemeManager.Current.ContainerPadding;

    [Fact]
    public void ABuiltInCardIsItsContentPlusThePaddingOnEverySide()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal((float)(measured.Width + Pad * 2), node.MeasuredWidth, 3);
        Assert.Equal((float)(measured.Height + Pad * 2), node.MeasuredHeight, 3);
    }

    [Fact]
    public void TheTemplateNoLongerCarriesItsOwnPaddingSoNothingIsInsetTwice()
    {
        var graph = Canvas();
        var (_, content) = Card(graph);

        Assert.Equal(Padding.Zero, content.Padding);
    }

    [Fact]
    public void TheContentIsArrangedInsideThePaddingRatherThanFillingTheBox()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);

        Assert.Equal(Pad, content.X);
        Assert.Equal(Pad, content.Y);
        Assert.Equal((int)MathF.Round(node.EffectiveWidth) - Pad * 2, content.Width);
        Assert.Equal((int)MathF.Round(node.EffectiveHeight) - Pad * 2, content.Height);
    }

    [Fact]
    public void AConsumerTemplateKeepsMeasuringExactlyAsItDoesToday()
    {
        var graph = Canvas();
        graph.RegisterNodeType("custom", _ => new Panel { Width = 140, Height = 70, IsVisualNode = true });
        var node = new GraphNode { Id = "c", Type = "custom" };
        graph.Nodes.Add(node);

        Assert.Equal(140f, node.MeasuredWidth, 3);
        Assert.Equal(70f, node.MeasuredHeight, 3);
        Assert.Equal(0, graph.HostFor(node)!.Children[0].X);
    }

    [Fact]
    public void AShapeKeepsItsGeometrysDefaultSize()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
        };
        graph.Nodes.Add(node);

        Assert.Equal(120f, node.MeasuredWidth, 3);
        Assert.Equal(60f, node.MeasuredHeight, 3);
    }

    [Fact]
    public void ChromeNoneShrinksTheNodeToExactlyItsContent()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        node.Chrome = NodeChrome.None;

        Assert.Equal((float)measured.Width, node.MeasuredWidth, 3);
        Assert.Equal((float)measured.Height, node.MeasuredHeight, 3);
    }

    [Fact]
    public void TheMinimumFloorsTheMeasurementWithoutTouchingTheResizeFloor()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);

        graph.Options.Nodes.MinSize = new GraphSize(200f, 100f);

        Assert.Equal(200f, node.MeasuredWidth, 3);
        Assert.Equal(100f, node.MeasuredHeight, 3);
        Assert.Equal(20f, node.MinWidth, 3);
        Assert.Equal(20f, node.MinHeight, 3);
    }

    [Fact]
    public void AGraphWidePaddingChangeReMeasuresEveryNodeRatherThanOnlyRepainting()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        graph.Options.Nodes.Padding = 4f;

        Assert.Equal((float)(measured.Width + 8), node.MeasuredWidth, 3);
    }

    [Fact]
    public void AnExplicitSizeStillOverrulesTheMeasurement()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "e",
            Label = "Hello",
            Width = 300f,
            Height = 120f,
        };
        graph.Nodes.Add(node);

        Assert.Equal(300f, node.EffectiveWidth, 3);
        Assert.Equal(120f, node.EffectiveHeight, 3);
        Assert.Equal(300 - Pad * 2, graph.HostFor(node)!.Children[0].Width);
    }

    [Fact]
    public void ALongerNameStillGrowsAnAutoSizedNode()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);
        float before = node.MeasuredWidth;

        node.Label = "A considerably longer name than before";

        Assert.True(node.MeasuredWidth > before, $"expected the node to grow, was {before} and is {node.MeasuredWidth}");
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests"`

Expected: several failures — the card still measures its bare text, the content still fills the box,
`MinSize` does nothing.

- [ ] **Step 3: Add the arithmetic and the content rectangle**

Append to `NodeGraph.NodeMetrics.cs`:

```csharp
    /// <summary>
    /// Where a node's content sits inside its own box, in graph units relative to the node's
    /// top-left. The single source of truth for the inset: the host arranges its children here and
    /// the caption is positioned against the same rectangle, so the two cannot drift apart.
    /// </summary>
    internal GraphBounds ContentRect(GraphNode node)
    {
        float pad = ResolvedPadding(node);
        return new GraphBounds(
            pad,
            pad,
            MathF.Max(0f, node.EffectiveWidth - pad * 2f),
            MathF.Max(0f, node.EffectiveHeight - pad * 2f)
        );
    }

    /// <summary>
    /// Turn a content measurement into the node's footprint. The padding the host insets by has to
    /// come back out here, or the box would be exactly the size of its content and the inset would
    /// clip it — which is what the built-in card did while its padding lived on the label, where
    /// nothing measured it.
    /// </summary>
    private void ApplyMeasuredSize(GraphNode node, Size content)
    {
        float pad = ResolvedPadding(node);
        var min = ResolvedMinSize(node);
        node.MeasuredWidth = MathF.Max(content.Width + pad * 2f, min.Width);
        node.MeasuredHeight = MathF.Max(content.Height + pad * 2f, min.Height);
    }

    /// <summary>
    /// Re-derive every node's footprint. A graph-wide metric change moves the arithmetic behind all
    /// of them at once, and a repaint alone would leave each drawn at a size nothing measures any
    /// more.
    /// </summary>
    private void RemeasureAllContent()
    {
        foreach (var node in Nodes)
            RemeasureContent(node);
        Invalidate();
    }
```

- [ ] **Step 4: Route both measurement sites through it, and strip the template**

In `NodeGraph.cs`:

`BuildLabelCard` loses the padding call and gains the reason:

```csharp
    private Control BuildLabelCard(GraphNode node)
    {
        // No padding of its own: the host insets this control by the node's resolved padding, and a
        // second inset here would draw the name a container-padding further in than the box the
        // measurement reserved for it.
        var label = View.Label(node.Label ?? node.Id).Build();
        label.IsHitTestVisible = false;
```

`RemeasureContent`:

```csharp
        var measured = host.Children[0].Measure(new Size(int.MaxValue, int.MaxValue));
        ApplyMeasuredSize(node, measured);
        host.SyncBounds(this);
```

`MaterialiseContent`:

```csharp
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));
        ApplyMeasuredSize(node, measured);

        host.Add(content);
```

- [ ] **Step 5: Inset the host's children**

In `GraphNodeHost.cs`, replace `PerformLayout`:

```csharp
    /// <summary>
    /// Children occupy the node's logical content box — the logical box less its padding — never the
    /// scaled one; the child render transform does the scaling at paint time. A host with no graph
    /// parent has no padding to ask about, so it falls back to the whole box.
    /// </summary>
    public override void PerformLayout()
    {
        var content =
            Parent is NodeGraph graph
                ? graph.ContentRect(Node)
                : new GraphBounds(0f, 0f, _logicalWidth, _logicalHeight);

        int x = (int)MathF.Round(content.X);
        int y = (int)MathF.Round(content.Y);
        int w = (int)MathF.Round(content.Width);
        int h = (int)MathF.Round(content.Height);
        foreach (var child in Children)
            child.ArrangeOverride(new Rectangle(x, y, w, h));
    }
```

Note this reads `Node.EffectiveWidth` through `ContentRect` rather than the host's `_logicalWidth`.
The two agree after `SyncBounds`; before it — during `host.Add(content)` in `MaterialiseContent`,
where `_logicalWidth` is still zero but the measurement has already been applied — reading the node
is the more correct of the two, and the guard in `SyncBounds` that re-lays-out on a logical size
change still fires.

- [ ] **Step 6: Make a graph-wide metric change remeasure**

In `NodeGraph.Options.cs`, change the arm Task 1 added:

```csharp
            case nameof(GraphNodeOptions.Chrome):
            case nameof(GraphNodeOptions.Padding):
            case nameof(GraphNodeOptions.MinSize):
            case nameof(GraphNodeOptions.LabelPlacement):
            case nameof(GraphNodeOptions.LabelInFootprint):
                // These decide how big a node is, not only how it looks, so a repaint is not enough.
                RemeasureAllContent();
                break;
```

and add `nameof(GraphNodeOptions.Chrome)` to `ReconciledOptions`, after
`nameof(GraphNodeOptions.HandleVisibility)` — one name stands for the whole arm, per that array's
own convention, so a preset assignment reconciles the sizes it implies.

- [ ] **Step 7: Adapt the one existing test this phase may touch**

`NodeGraphHostTests.HostChildren_StayArrangedAtLogicalSizeUnderZoom` asserts that a child of a host
is arranged at the node's logical size. It is about zoom independence and says nothing about padding,
but its node is a built-in card, so the child is now inset. Keep the assertion and take the padding
out of the fixture — add `Chrome = NodeChrome.None` to the node initialiser:

```csharp
        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
            Chrome = NodeChrome.None,
        };
```

Nothing else in that test changes. **This is one of only two existing tests this phase may modify**;
if any other test fails after this step, investigate it as a regression.

- [ ] **Step 8: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests|FullyQualifiedName~NodeGraphHostTests"`

Expected: PASS, 10 new plus the existing host tests.

- [ ] **Step 9: Run the whole graph area**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI.NodeGraph|FullyQualifiedName~Win32UI.Graph"`

Expected: PASS apart from `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, which is
load-sensitive. Anything else is a regression: the prototype of this exact change produced no other
failure across 1,158 tests.

- [ ] **Step 10: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs
git commit -m "feat(nodegraph): move node padding to the host"
```

---

### Task 4: Chrome that can actually be turned off

`NodeChrome.None` stops the host painting a card. Paint only — the size already followed in Task 3.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs` (append)

**Interfaces:**
- Consumes: `NodeGraph.ResolvedChrome`.
- Produces: no new API. `GraphNodeHost.ComputeBoxStyle` gains one condition.

- [ ] **Step 1: Write the failing test**

Append to `NodeGraphPaddingTests.cs`, inside the class:

```csharp
    [Fact]
    public void ABoxNodePaintsItsCard()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);

        Assert.Equal(ThemeManager.Current.SurfaceRaised, graph.HostFor(node)!.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AChromelessNodePaintsNoSurfaceAndNoRestingBorder()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);
        node.Chrome = NodeChrome.None;

        var style = graph.HostFor(node)!.CurrentBoxStyle;
        Assert.Null(style.Background);
        Assert.Null(style.BorderColor);
    }

    [Fact]
    public void AChromelessNodeStillShowsThatItIsSelected()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);
        node.Chrome = NodeChrome.None;
        graph.SelectNode(node);

        Assert.Equal(ThemeManager.Current.Primary.Base, graph.HostFor(node)!.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ChromeIsGraphWideAsWellAsPerNode()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);
        graph.Options.Nodes.Chrome = NodeChrome.None;

        Assert.Null(graph.HostFor(node)!.CurrentBoxStyle.Background);
    }
```

`BoxStyle.Background` and `BorderColor` are `Color?`; the existing `!ShowBackground` branch already
leaves both null on an unselected, unhovered node, so these assertions describe the branch being
reused rather than a new one.

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests"`

Expected: the three chromeless tests fail — a `Chrome.None` node still paints `SurfaceRaised`.

- [ ] **Step 3: Honour the chrome**

In `GraphNodeHost.ComputeBoxStyle`, replace the `if (!Node.ShowBackground)` guard:

```csharp
        bool hovered = Parent is NodeGraph graph && ReferenceEquals(graph.HoveredNode, Node);

        // Two different jobs, deliberately not merged. ShowBackground is paint-only and leaves the
        // node exactly the size it was; Chrome also drops the padding and the measurement floor, so
        // a node without it occupies only its content. Either one alone means "no card", and the
        // selection ring survives both — a node the user selected has to look selected even when
        // there is no box to draw it on.
        bool boxless = !Node.ShowBackground || (Parent as NodeGraph)?.ResolvedChrome(Node) == NodeChrome.None;
        if (boxless)
            return new()
            {
                BorderColor =
                    Node.Selected ? Tokens.Primary.Base
                    : hovered ? Tokens.BorderHover
                    : null,
                BorderWidth = Node.Selected ? 2f : 1f,
                Radius = new CornerRadius(Tokens.RadiusMd),
                ClipChildren = true,
            };
```

The `bool hovered` line moves up from below the guard; delete the old one.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPaddingTests"`

Expected: PASS, 14 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphPaddingTests.cs
git commit -m "feat(nodegraph): let a node drop its card chrome"
```

---

### Task 5: Outside labels for template nodes

Today only a shape has a graph-side label path. A card template gets one here: the host paints the
caption outside its box, the built-in label inside stops being drawn, and the label editor follows
the name to where it now is.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeLabel.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs`

**Interfaces:**
- Produces:
  - `NodeGraph.HasOutsideLabel(GraphNode)` and `NodeGraph.CaptionRect(GraphNode)` (node-local graph
    units), both `internal`
  - `GraphNodeHost.CaptionPaintCountForTests`

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphOutsideLabelTests
{
    public NodeGraphOutsideLabelTests() => ThemeManager.Initialize();

    internal static (NodeGraph Graph, GraphNode Node) BelowCard(string label = "Fetch rows")
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Label = label,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Painted(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void TheCaptionSitsBelowTheBoxAndOutsideTheFootprint()
    {
        var (graph, node) = BelowCard();
        var rect = graph.CaptionRect(node);

        Assert.True(graph.HasOutsideLabel(node));
        Assert.True(rect.Y >= node.EffectiveHeight, $"caption top {rect.Y} should clear the box height {node.EffectiveHeight}");
    }

    [Fact]
    public void AnAboveCaptionSitsOverTheBox()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;

        Assert.True(graph.CaptionRect(node).Bottom <= 0f);
    }

    [Fact]
    public void TheHostPaintsTheCaptionOnceAndTheCardDrawsNoNameOfItsOwn()
    {
        var (graph, node) = BelowCard();
        var host = graph.HostFor(node)!;
        var ctx = Painted(graph);

        Assert.Equal(1, host.CaptionPaintCountForTests);
        Assert.Single(ctx.Texts, t => t.Text == "Fetch rows");
    }

    [Fact]
    public void TheDisplacedNameLeavesNothingBehindToMeasure()
    {
        var (graph, node) = BelowCard();
        var content = graph.HostFor(node)!.Children[0];

        Assert.False(content.Visible);
        Assert.Equal((float)(ThemeManager.Current.ContainerPadding * 2), node.MeasuredWidth, 3);
    }

    [Fact]
    public void MovingTheNameBackInsideRestoresTheCard()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Inside;
        var content = graph.HostFor(node)!.Children[0];

        Assert.True(content.Visible);
        Assert.True(node.MeasuredWidth > ThemeManager.Current.ContainerPadding * 2);
    }

    [Fact]
    public void AShapeKeepsPaintingItsOwnCaptionRatherThanGettingASecond()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
            Label = "Decide",
        };
        graph.Nodes.Add(node);

        var ctx = Painted(graph);

        Assert.Equal(0, graph.HostFor(node)!.CaptionPaintCountForTests);
        Assert.Single(ctx.Texts, t => t.Text == "Decide");
    }

    [Fact]
    public void TheLabelEditorOpensOverTheCaptionRatherThanOverTheEmptyBox()
    {
        var (graph, node) = BelowCard();
        node.LabelEditable = true;

        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        var caption = graph.CaptionRect(node);
        var topLeft = graph.GraphToScreen(node.X + caption.X, node.Y + caption.Y);

        Assert.Equal((int)MathF.Round(topLeft.X), editor.X);
        Assert.Equal((int)MathF.Round(topLeft.Y), editor.Y);
        graph.CancelLabelEdit();
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOutsideLabelTests"`

Expected: build failure — `CaptionRect`, `HasOutsideLabel` and `CaptionPaintCountForTests` do not
exist.

- [ ] **Step 3: Add the caption geometry**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeLabel.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>Whether this node's name is drawn outside its box rather than within its content.</summary>
    internal bool HasOutsideLabel(GraphNode node) => ResolvedLabelPlacement(node) != LabelPlacement.Inside;

    /// <summary>
    /// Where a node's name is drawn, in graph units relative to the node's top-left. A shape asks its
    /// own geometry, which knows that a diamond's caption cannot sit where a rectangle's does; every
    /// other template gets the same strip the shapes use for an outside caption, so a name reads the
    /// same whatever the node is made of. Measured against the CONTENT rectangle rather than the
    /// whole box, so padding moves the caption with the content it belongs to.
    /// </summary>
    internal GraphBounds CaptionRect(GraphNode node)
    {
        var placement = ResolvedLabelPlacement(node);
        var content = ContentRect(node);
        var rect = node.Shape is { } shape
            ? ShapeGeometryRegistry.For(shape).LabelRect(content.Width, content.Height, placement)
            : ShapeMath.LabelStrip(content.Width, content.Height, placement);

        return new GraphBounds(content.X + rect.X, content.Y + rect.Y, rect.Width, rect.Height);
    }
}
```

`ShapeMath.LabelStrip` returns the `Above` strip at a negative Y and the `Below` one past the box's
bottom, and both are already `[ThemeExempt]`, so no new geometry constant is introduced.

- [ ] **Step 4: Stop the built-in card drawing a name it no longer owns**

In `NodeGraph.cs`, add the measurement helper next to `_builtInLabels`:

```csharp
    /// <summary>
    /// What a node's content measures to. A built-in card whose caption has moved outside the box has
    /// nothing left in it — the label IS the content — so leaving it measured would reserve room for
    /// a name drawn somewhere else, and leaving it visible would draw that name twice. Only labels
    /// this graph's own template made are touched: a custom template's Label may well be showing
    /// something that is not the node's name.
    /// </summary>
    private Size MeasureNodeContent(GraphNode node, Control content)
    {
        if (!_builtInLabels.TryGetValue(node.Id, out var label) || !ReferenceEquals(label, content))
            return content.Measure(new Size(int.MaxValue, int.MaxValue));

        bool outside = HasOutsideLabel(node);
        label.Visible = !outside;
        return outside ? new Size(0, 0) : content.Measure(new Size(int.MaxValue, int.MaxValue));
    }
```

Then use it at both measurement sites, replacing the two `Measure(new Size(int.MaxValue, int.MaxValue))`
calls Task 3 left:

```csharp
        // RemeasureContent
        ApplyMeasuredSize(node, MeasureNodeContent(node, host.Children[0]));
```

```csharp
        // MaterialiseContent
        ApplyMeasuredSize(node, MeasureNodeContent(node, content));
```

- [ ] **Step 5: Paint the caption**

In `GraphNodeHost.cs`, add the counter beside the others:

```csharp
    internal int CaptionPaintCountForTests { get; private set; }
```

reset it with the others at the top of `OnPaintForeground`, and add the paint immediately after that
reset block, before the handle loop — the caption is content, not an affordance, so it belongs under
anything the user can grab:

```csharp
        // A shape paints its own caption from inside its content control. A card template has no
        // graph-side label path at all, so the host draws it here: the foreground pass is not clipped
        // to the host's bounds, which is what lets a Below caption sit outside the box the same way
        // the connection handles overhang it.
        if (Node.Shape is null && graph.HasOutsideLabel(Node) && Node.Label is { Length: > 0 } caption)
        {
            var rect = graph.CaptionRect(Node);
            float fontSize = (Node.Style.FontSize ?? Tokens.FontSizeBody) * _zoom;
            var (textWidth, textHeight) = ctx.MeasureText(caption, Tokens.FontFamily, fontSize, 0);
            float tx = rect.X * _zoom + (rect.Width * _zoom - textWidth) / 2f;
            float ty = rect.Y * _zoom + (rect.Height * _zoom - textHeight) / 2f;

            // Measured and drawn at the same size through the same context: the two text APIs in this
            // framework disagree about weight, and mixing them clips the tail of a string.
            ctx.DrawText(
                caption,
                Tokens.FontFamily,
                fontSize,
                0,
                Node.Style.TextColor ?? Tokens.Foreground,
                tx,
                ty,
                textWidth + 1f,
                textHeight + 1f
            );
            CaptionPaintCountForTests++;
        }
```

- [ ] **Step 6: Point the label editor at the caption**

In `NodeGraph.LabelEdit.cs`, replace the body of `LabelRectFor`:

```csharp
    internal GraphBounds LabelRectFor(GraphNode node)
    {
        // A shape has always had a caption rectangle of its own; a template node has one now too, as
        // soon as its name is outside the box. Anything else edits over the whole node, which is
        // where the built-in card draws its name and the only honest answer for custom content.
        if (node.Shape is not null || HasOutsideLabel(node))
        {
            var rect = CaptionRect(node);
            return new GraphBounds(node.X + rect.X, node.Y + rect.Y, rect.Width, rect.Height);
        }

        return new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);
    }
```

The doc comment above the method stays; update its wording only if it now says something false.

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOutsideLabelTests|FullyQualifiedName~NodeGraphLabelEditTests|FullyQualifiedName~NodeGraphShapeContentTests"`

Expected: PASS, 7 new plus the existing label-edit and shape-content tests unchanged.

- [ ] **Step 8: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeLabel.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeLabel.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git commit -m "feat(nodegraph): draw outside labels on templates"
```

---
### Task 6: `LabelInFootprint`

Opting an outside caption back into the space layout reserves. The footprint grows by the caption
band and the content is arranged into what is left, so the card border encloses the caption — which
is what a consumer reserving caption space by hand already does.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs` (append)

**Interfaces:**
- Produces: `NodeGraph.ReservedCaptionBand(GraphNode)`, `internal`.

- [ ] **Step 1: Write the failing test**

Append to `NodeGraphOutsideLabelTests.cs`, inside the class:

```csharp
    [Fact]
    public void ReservingTheCaptionGrowsTheFootprintByTheBand()
    {
        var (graph, node) = BelowCard();
        float without = node.EffectiveHeight;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(without + graph.ReservedCaptionBand(node), node.EffectiveHeight, 3);
        Assert.True(graph.ReservedCaptionBand(node) > 0f);
    }

    [Fact]
    public void TheReservedCaptionSitsInsideTheFootprintRatherThanBeyondIt()
    {
        var (graph, node) = BelowCard();
        graph.Options.Nodes.LabelInFootprint = true;

        Assert.True(graph.CaptionRect(node).Bottom <= node.EffectiveHeight + 0.01f);
    }

    [Fact]
    public void TheContentGivesUpTheBandItReserved()
    {
        var (graph, node) = BelowCard();
        var host = graph.HostFor(node)!;
        int before = host.Children[0].Height;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(before, host.Children[0].Height);
        Assert.Equal(
            (int)MathF.Round(node.EffectiveHeight - graph.ReservedCaptionBand(node)) - ThemeManager.Current.ContainerPadding * 2,
            host.Children[0].Height
        );
    }

    [Fact]
    public void AnAboveCaptionPushesTheContentDownRatherThanShorteningItTwice()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;
        graph.Options.Nodes.LabelInFootprint = true;

        var content = graph.HostFor(node)!.Children[0];

        Assert.Equal(
            (int)MathF.Round(ThemeManager.Current.ContainerPadding + graph.ReservedCaptionBand(node)),
            content.Y
        );
    }

    [Fact]
    public void ReservingNothingHappensWhenTheNameIsInsideAnyway()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelInFootprint = true;
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        Assert.Equal(0f, graph.ReservedCaptionBand(node));
    }

    [Fact]
    public void AnExplicitlySizedNodeIsUnmovedByAnyOfThis()
    {
        var (graph, node) = BelowCard();
        node.Width = 200f;
        node.Height = 90f;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(200f, node.EffectiveWidth, 3);
        Assert.Equal(90f, node.EffectiveHeight, 3);
    }
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOutsideLabelTests"`

Expected: build failure — `ReservedCaptionBand` does not exist.

- [ ] **Step 3: Reserve the band**

In `NodeGraph.NodeMetrics.cs`, add:

```csharp
    /// <summary>
    /// The vertical space a node sets aside inside its own footprint for a caption drawn outside its
    /// content. Zero unless the caption is both outside and opted in: reserving space for something
    /// paint already places beyond the box would leave a gap nothing draws in.
    /// </summary>
    internal float ReservedCaptionBand(GraphNode node) =>
        ResolvedLabelInFootprint(node) && HasOutsideLabel(node) ? ShapeMath.LabelStripHeight + ShapeMath.LabelStripGap : 0f;
```

and fold it into the two places that describe a node's box:

```csharp
    internal GraphBounds ContentRect(GraphNode node)
    {
        float pad = ResolvedPadding(node);
        float band = ReservedCaptionBand(node);
        float top = pad + (ResolvedLabelPlacement(node) == LabelPlacement.Above ? band : 0f);

        return new GraphBounds(
            pad,
            top,
            MathF.Max(0f, node.EffectiveWidth - pad * 2f),
            MathF.Max(0f, node.EffectiveHeight - pad * 2f - band)
        );
    }
```

```csharp
    private void ApplyMeasuredSize(GraphNode node, Size content)
    {
        float pad = ResolvedPadding(node);
        var min = ResolvedMinSize(node);
        node.MeasuredWidth = MathF.Max(content.Width + pad * 2f, min.Width);
        node.MeasuredHeight = MathF.Max(content.Height + pad * 2f + ReservedCaptionBand(node), min.Height);
    }
```

Two consequences to leave as they are rather than to fix here. On a **shape** with the band
reserved, edge anchoring still uses the whole footprint, so an edge meets the box a band away from
the drawn outline — shapes and reserved captions do not meet in any shipping preset, and narrowing
edge anchoring to the content rectangle is a change the spec does not ask for. And a node with an
explicit size keeps that size: measurement is what the band grows, and an explicit size overrules
measurement, which is exactly why the RScript preset can set `LabelInFootprint` without moving
anything.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOutsideLabelTests|FullyQualifiedName~NodeGraphPaddingTests"`

Expected: PASS, 13 outside-label plus 14 padding tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git commit -m "feat(nodegraph): reserve caption space on demand"
```

---

### Task 7: Visual bounds, and its six consumers

An outside caption is invisible to layout by design. Making it invisible to everything breaks five
things the user can see and one they can grab. This task introduces the second rectangle and wires
it to exactly the consumers the spec names — no more.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs`

**Interfaces:**
- Produces: `NodeGraph.VisualBounds(GraphNode)` returning `GraphBounds` in graph space, `internal`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphVisualBoundsTests
{
    public NodeGraphVisualBoundsTests() => ThemeManager.Initialize();

    [Fact]
    public void ACaptionIsOutsideTheFootprintAndInsideTheVisualBounds()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var visual = graph.VisualBounds(node);
        var caption = graph.CaptionRect(node);

        Assert.True(caption.Y > node.EffectiveHeight);
        Assert.True(visual.Bottom >= node.Y + caption.Y + caption.Height - 0.01f);
        Assert.True(visual.Height > node.EffectiveHeight);
    }

    [Fact]
    public void AReservedCaptionAddsNothingBecauseTheFootprintAlreadyHoldsIt()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.Options.Nodes.LabelInFootprint = true;

        var visual = graph.VisualBounds(node);

        Assert.Equal(node.EffectiveHeight, visual.Height, 3);
        Assert.Equal(node.EffectiveWidth, visual.Width, 3);
    }

    [Fact]
    public void ANodeWithItsNameInsideHasNoSecondRectangleAtAll()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);
        var visual = graph.VisualBounds(node);

        Assert.Equal(node.X, visual.X, 3);
        Assert.Equal(node.Y, visual.Y, 3);
        Assert.Equal(node.EffectiveWidth, visual.Width, 3);
        Assert.Equal(node.EffectiveHeight, visual.Height, 3);
    }

    [Fact]
    public void FitViewFramesTheCaptionRatherThanClippingIt()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.FitView();

        var visual = graph.VisualBounds(node);
        var bottom = graph.GraphToScreen(visual.X, visual.Bottom);

        Assert.True(bottom.Y <= graph.Height, $"caption bottom at {bottom.Y} should be on screen in a {graph.Height}-high canvas");
    }

    [Fact]
    public void HoverAndTheContextMenuFindANodeByItsCaption()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var caption = graph.CaptionRect(node);
        var point = graph.GraphToScreen(node.X + caption.X + caption.Width / 2f, node.Y + caption.Y + caption.Height / 2f);

        Assert.Same(node, graph.NodeAtForTests(point.X, point.Y));
    }

    [Fact]
    public void AMarqueeThatOnlyTouchesTheCaptionStillSelectsTheNode()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var caption = graph.CaptionRect(node);
        float y = node.Y + caption.Y + caption.Height / 2f;

        graph.SelectInRect(new GraphBounds(node.X - 10f, y - 2f, node.EffectiveWidth + 20f, 4f));

        Assert.Contains(node, graph.SelectedNodes);
    }

    [Fact]
    public void TheMinimapDrawsTheCaptionedNodeAtItsVisibleSize()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.Options.Chrome.ShowMinimap = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var top = graph.MinimapForTests!.GraphToMinimap(new GraphPoint(node.X, node.Y));
        var bottom = graph.MinimapForTests.GraphToMinimap(new GraphPoint(node.X, graph.VisualBounds(node).Bottom));

        Assert.True(bottom.Y > top.Y);
    }

    [Fact]
    public void ANodeToolbarClearsAnAboveCaptionInsteadOfLandingOnIt()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;
        node.Toolbar = [new MenuItem { Text = "Open" }];
        graph.SelectNode(node);

        var toolbar = graph.ToolbarForTests(node)!;
        var captionTop = graph.GraphToScreen(node.X, node.Y + graph.CaptionRect(node).Y);

        Assert.True(toolbar.Y + toolbar.Height <= captionTop.Y, $"toolbar bottom {toolbar.Y + toolbar.Height} should clear the caption top {captionTop.Y}");
    }
}
```

Two seams this test needs — check whether they exist before adding anything. `NodeGraph.SelectInRect`
and `NodeGraph.MinimapForTests` may not. If `SelectInRect` does not exist, drive the marquee through
the existing gesture seams instead of adding a public API; if `MinimapForTests` does not exist, add
it beside the other `*ForTests` members as `internal GraphMinimap? MinimapForTests => _minimap;` —
that is a read of existing state, not a new behaviour seam. **Do not add a public API for a test.**

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphVisualBoundsTests"`

Expected: build failure — `VisualBounds` does not exist.

- [ ] **Step 3: Add the second rectangle**

In `NodeGraph.NodeMetrics.cs`:

```csharp
    /// <summary>
    /// The rectangle the USER sees: the footprint, plus an outside caption the footprint deliberately
    /// ignores. Its consumers are exactly view fitting, the minimap, marquee selection, hover and
    /// context hit-testing, label editing and toolbar anchoring — everywhere the difference is
    /// visible or grabbable. Layout, routing, collision, edge anchoring, alignment guides, z-order,
    /// annotations and serialisation all keep using the footprint. Adding a consumer to this list is
    /// a design change, not a judgement call: the two-rectangle model was rejected for layout and is
    /// reintroduced only where leaving it out is something the user would notice.
    /// </summary>
    internal GraphBounds VisualBounds(GraphNode node)
    {
        var footprint = new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);

        // A reserved caption is already inside the footprint, so the union would be the footprint.
        if (!HasOutsideLabel(node) || ResolvedLabelInFootprint(node))
            return footprint;

        var caption = CaptionRect(node);
        float left = MathF.Min(footprint.X, node.X + caption.X);
        float top = MathF.Min(footprint.Y, node.Y + caption.Y);
        float right = MathF.Max(footprint.Right, node.X + caption.X + caption.Width);
        float bottom = MathF.Max(footprint.Bottom, node.Y + caption.Y + caption.Height);
        return new GraphBounds(left, top, right - left, bottom - top);
    }
```

- [ ] **Step 4: Wire the six consumers**

`NodeGraph.Viewport.cs`, inside `FitView`'s node loop:

```csharp
            var bounds = VisualBounds(node);
            minX = Math.Min(minX, bounds.X);
            minY = Math.Min(minY, bounds.Y);
            maxX = Math.Max(maxX, bounds.Right);
            maxY = Math.Max(maxY, bounds.Bottom);
```

`GraphMinimap.cs`, the same substitution inside `RecomputeScale`, and in `OnPaintContent`:

```csharp
            var bounds = _graph.VisualBounds(node);
            var topLeft = MapToMinimap(new GraphPoint(bounds.X, bounds.Y));
            ctx.FillRectangle(
                topLeft.X,
                topLeft.Y,
                bounds.Width * _scale,
                bounds.Height * _scale,
                node.Selected ? Tokens.Primary.Base : Tokens.Border
            );
```

`NodeGraph.Selection.cs`, the marquee intersection:

```csharp
            var bounds = VisualBounds(node);
            bool intersects = bounds.X < bottomRight.X && bounds.Right > topLeft.X && bounds.Y < bottomRight.Y && bounds.Bottom > topLeft.Y;
```

`NodeGraph.Hover.cs`, inside `NodeAt`:

```csharp
            var bounds = VisualBounds(node);
            if (p.X >= bounds.X && p.X <= bounds.Right && p.Y >= bounds.Y && p.Y <= bounds.Bottom)
                return node;
```

`NodeGraph.Overlay.cs`, `AnchorToNode`:

```csharp
    internal void AnchorToNode(Control chrome, GraphNode node, int gap)
    {
        // The visible rectangle, not the footprint: an Above caption sits between the box and where
        // the toolbar would otherwise land, and the two would overlap.
        var bounds = VisualBounds(node);
        var topLeft = GraphToScreen(bounds.X, bounds.Y);
        float screenWidth = bounds.Width * Viewport.Zoom;
        chrome.X = (int)MathF.Round(topLeft.X + (screenWidth - chrome.Width) / 2f);
        chrome.Y = (int)MathF.Round(topLeft.Y) - chrome.Height - gap;
    }
```

Update the `NodeAt` doc comment's first line only if it now states something false; its explanation
of why hosts are walked in reverse child order is still exactly right and must stay.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphVisualBoundsTests"`

Expected: PASS, 8 tests.

- [ ] **Step 6: Confirm the footprint consumers did not move**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI.NodeGraph|FullyQualifiedName~Win32UI.Graph"`

Expected: PASS apart from the known timing test. `NodeGraphMinimapTests`, `NodeGraphMarqueeTests`,
`NodeGraphHoverTests` and `NodeGraphOverlayTests` all exercise nodes whose names are inside, where
the visual bounds equal the footprint exactly — so none of them may move. One that does is a sign
`VisualBounds` is not returning the footprint in the common case.

- [ ] **Step 7: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphMinimap.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs tests/Darkraise.Tests/Win32UI/NodeGraphVisualBoundsTests.cs
git commit -m "feat(nodegraph): add visual bounds for the view"
```

---

### Task 8: JSON schema 4

An absent or null key stops meaning "the historical default" and starts meaning "inherit" — but only
from version 4 on, so an old document keeps its exact meaning and a new one round-trips without
turning an inherited value into a pinned one.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs`
- Modify (**deliberate exception**): `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs`

**Interfaces:**
- Produces: `NodeGraph.JsonSchemaVersion == 4`; node keys `chrome`, `padding`, `minSize`,
  `labelInFootprint`; `labelPlacement` becomes omit-when-inherited rather than omit-when-`Inside`.
- Out of scope: `edgeAttachment`. See design decision E — the graph default it would inherit from
  does not exist yet, so the rule would be vacuous and the change would be untestable.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphJsonV4Tests
{
    public NodeGraphJsonV4Tests() => ThemeManager.Initialize();

    private const string VersionThreeNoStyle = """
        {"version":3,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    private const string VersionThreeExplicitBelow = """
        {"version":3,"nodes":[{"id":"a","type":"default","x":0,"y":0,"style":{"labelPlacement":"Below"}}],"edges":[]}
        """;

    private const string VersionFourNoStyle = """
        {"version":4,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    private const string VersionFourExplicitNull = """
        {"version":4,"nodes":[{"id":"a","type":"default","x":0,"y":0,"style":{"labelPlacement":null}}],"edges":[]}
        """;

    private static NodeGraph Inheriting(LabelPlacement placement)
    {
        var graph = new NodeGraph();
        graph.Options.Nodes.LabelPlacement = placement;
        return graph;
    }

    [Fact]
    public void TheWriterAnnouncesVersionFour()
    {
        Assert.Contains("\"version\":4", new NodeGraph().ToJson());
    }

    [Fact]
    public void AVersionThreeDocumentStillMeansInsideEvenWhereItSaidNothing()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionThreeNoStyle);

        Assert.Equal(LabelPlacement.Inside, graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AVersionThreeDocumentKeepsAnExplicitPlacement()
    {
        var graph = Inheriting(LabelPlacement.Above);
        graph.LoadJson(VersionThreeExplicitBelow);

        Assert.Equal(LabelPlacement.Below, graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AVersionFourDocumentThatSaysNothingInherits()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionFourNoStyle);

        Assert.Null(graph.Nodes["a"]!.Style.LabelPlacement);
        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(graph.Nodes["a"]!));
    }

    [Fact]
    public void AnExplicitNullReadsTheSameWayAnAbsentKeyDoes()
    {
        var graph = Inheriting(LabelPlacement.Below);
        graph.LoadJson(VersionFourExplicitNull);

        Assert.Null(graph.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void AnInheritedValueSurvivesAWriteThenReadStillInherited()
    {
        var source = Inheriting(LabelPlacement.Below);
        source.Nodes.Add(new GraphNode { Id = "a" });

        var loaded = Inheriting(LabelPlacement.Below);
        loaded.LoadJson(source.ToJson());

        Assert.Null(loaded.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void APinnedValueEqualToTheHistoricalDefaultStaysPinned()
    {
        var source = Inheriting(LabelPlacement.Below);
        var node = new GraphNode { Id = "a" };
        node.Style.LabelPlacement = LabelPlacement.Inside;
        source.Nodes.Add(node);

        var loaded = Inheriting(LabelPlacement.Below);
        loaded.LoadJson(source.ToJson());

        Assert.Equal(LabelPlacement.Inside, loaded.Nodes["a"]!.Style.LabelPlacement);
    }

    [Fact]
    public void TheNewNodeKeysRoundTrip()
    {
        var source = new NodeGraph();
        source.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Chrome = NodeChrome.None,
                Padding = 7f,
                MinSize = new GraphSize(90f, 45f),
                LabelInFootprint = true,
            }
        );

        var loaded = new NodeGraph();
        loaded.LoadJson(source.ToJson());
        var back = loaded.Nodes["a"]!;

        Assert.Equal(NodeChrome.None, back.Chrome);
        Assert.Equal(7f, back.Padding);
        Assert.Equal(new GraphSize(90f, 45f), back.MinSize);
        Assert.True(back.LabelInFootprint);
    }

    [Fact]
    public void AnUnsetNodeKeyIsOmittedRatherThanWrittenAsItsResolvedValue()
    {
        var graph = new NodeGraph();
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.Padding = 7f;
        graph.Nodes.Add(new GraphNode { Id = "a" });

        string json = graph.ToJson();

        Assert.DoesNotContain("\"chrome\"", json);
        Assert.DoesNotContain("\"padding\"", json);
        Assert.DoesNotContain("\"minSize\"", json);
        Assert.DoesNotContain("\"labelInFootprint\"", json);
    }

    [Fact]
    public void ADocumentFromTheFutureIsStillRefused()
    {
        var graph = new NodeGraph();
        Assert.Throws<ArgumentException>(() => graph.LoadJson("""{ "version": 99, "nodes": [], "edges": [] }"""));
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphJsonV4Tests"`

Expected: failures on the version string and every new key.

- [ ] **Step 3: Bump the version and record what changed**

In `NodeGraph.Json.cs`, set `public const int JsonSchemaVersion = 4;` and extend the existing
version-history comment with one sentence:

```
/// Version 4 changed what an absent or null per-node key MEANS: in a version-4 document it is an
/// inherited value rather than the historical default, so <c>labelPlacement</c> and the new
/// <c>chrome</c>, <c>padding</c>, <c>minSize</c> and <c>labelInFootprint</c> keys round-trip an
/// inherited value as still inherited. Documents at version 3 and below keep the old reading, which
/// is why the reader takes the version rather than applying one rule to both.
```

- [ ] **Step 4: Write the nullable keys**

In `WriteNode`, after the `labelEditable` block and before `WriteStyle`:

```csharp
        // Omitted when null, never written as a resolved value: a node that inherits its chrome is a
        // different node from one pinned to whatever the graph happened to resolve at save time, and
        // writing the resolved value would silently stop a later preset change from reaching it.
        if (node.Chrome is { } chrome)
            writer.WriteString("chrome", chrome.ToString());
        if (node.Padding is { } padding)
            writer.WriteNumber("padding", padding);
        if (node.MinSize is { } minSize)
        {
            writer.WriteStartObject("minSize");
            writer.WriteNumber("width", minSize.Width);
            writer.WriteNumber("height", minSize.Height);
            writer.WriteEndObject();
        }
        if (node.LabelInFootprint is { } labelInFootprint)
            writer.WriteBoolean("labelInFootprint", labelInFootprint);
```

In `IsDefault`, change the last clause to `&& s.LabelPlacement is null`. In `WriteStyle`, change the
placement write to:

```csharp
        if (style.LabelPlacement is { } placement)
            writer.WriteString("labelPlacement", placement.ToString());
```

- [ ] **Step 5: Read them, version-gated**

Thread the version through: `ReadNodes(root)` becomes `ReadNodes(root, version)` and
`ReadStyle(style, node.Style)` becomes `ReadStyle(style, node.Style, version)`. Update the call in
`LoadJson`.

In `ReadNodes`, after the existing `shape`/`edgeAttachment` lines:

```csharp
            node.Chrome = OptionalString(element, "chrome") is { } chromeName ? ParseEnum(chromeName, NodeChrome.Box) : null;
            node.Padding = OptionalSingle(element, "padding");
            node.MinSize = ReadMinSize(element);
            node.LabelInFootprint = OptionalBoolean(element, "labelInFootprint");
            if (element.TryGetProperty("style", out var style) && style.ValueKind == JsonValueKind.Object)
                ReadStyle(style, node.Style, version);

            // Outside ReadStyle on purpose: a version-3 document meant Inside whenever it said
            // nothing, INCLUDING when it carried no style object at all — the case ReadStyle never
            // sees. Pinning it here is what keeps an old document meaning what it meant.
            if (version <= 3 && node.Style.LabelPlacement is null)
                node.Style.LabelPlacement = LabelPlacement.Inside;
```

In `ReadStyle`:

```csharp
        style.LabelPlacement = OptionalString(element, "labelPlacement") is { } placementName
            ? ParseEnum(placementName, LabelPlacement.Inside)
            : version <= 3 ? LabelPlacement.Inside
            : null;
```

And the small reader beside the other `Optional*` helpers:

```csharp
    /// <summary>A minimum travels as an object so the two axes cannot be confused with the resize
    /// floor's flat <c>minWidth</c>/<c>minHeight</c>, which are a different bound entirely.</summary>
    private static GraphSize? ReadMinSize(JsonElement element)
    {
        if (!element.TryGetProperty("minSize", out var value) || value.ValueKind != JsonValueKind.Object)
            return null;

        return new GraphSize(OptionalSingle(value, "width") ?? 0f, OptionalSingle(value, "height") ?? 0f);
    }
```

Add `using Darkraise.Win32UI.Layout.Graph;` to the file if `GraphSize` does not already resolve.

- [ ] **Step 6: Update the one existing version assertion**

In `NodeGraphJsonV3Tests`, rename `WritesVersionThree` to `WritesVersionFour` and change its
assertion to `"version":4`. **This is the second and last existing test this phase may modify.**
Leave `OlderDocumentsStillLoad` and the round-trip tests exactly as they are — they must pass
unchanged, which is what proves the version gate works.

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Json"`

Expected: PASS, including `NodeGraphJsonTests`, `NodeGraphJsonV3Tests` and
`NodeGraphAnnotationJsonTests` unchanged.

- [ ] **Step 8: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV3Tests.cs
git commit -m "feat(nodegraph): read and write schema 4"
```

---

### Task 9: The phase gate

The behaviours the spec names as the ones that matter, asserted end to end, plus the clean-run
evidence the phase exits on.

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs` (append)

**Interfaces:**
- Consumes: everything Tasks 1 through 8 produced. Adds no production code. If a test here needs
  production code to pass, that is a gap in an earlier task — fix it there, in its own commit.

- [ ] **Step 1: Write the gate tests**

Append to `NodeGraphOutsideLabelTests.cs`, inside the class:

```csharp
    [Fact]
    public void AnIconOnlyNodeIsExactlyItsIconWithNoChrome()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType("icon", _ => new Panel { Width = 24, Height = 24, IsVisualNode = true });
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Chrome = NodeChrome.None,
        };
        graph.Nodes.Add(node);

        Assert.Equal(24f, node.EffectiveWidth, 3);
        Assert.Equal(24f, node.EffectiveHeight, 3);
        Assert.Null(graph.HostFor(node)!.CurrentBoxStyle.Background);
    }

    [Fact]
    public void TheN8nShapeIsAnIconBoxWithTheNameBeneathIt()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType("icon", _ => new Panel { Width = 24, Height = 24, IsVisualNode = true });
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Label = "HTTP Request",
        };
        graph.Nodes.Add(node);

        // The box is the icon; the name lives under it and only the visual bounds know about it.
        Assert.Equal(24f, node.EffectiveHeight, 3);
        Assert.True(graph.VisualBounds(node).Height > node.EffectiveHeight);
    }

    [Fact]
    public void ChangingTheGraphDefaultRestylesEveryNodeWithoutRebuildingTheGraph()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (first, _) = NodeGraphPaddingTests.Card(graph, "a");
        var (second, _) = NodeGraphPaddingTests.Card(graph, "b", "Something else");
        float beforeFirst = first.EffectiveWidth;
        float beforeSecond = second.EffectiveWidth;

        graph.Options.Nodes.Chrome = NodeChrome.None;

        Assert.True(first.EffectiveWidth < beforeFirst);
        Assert.True(second.EffectiveWidth < beforeSecond);
    }

    [Fact]
    public void APerNodeOverrideSurvivesAPresetAssignment()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);
        node.Chrome = NodeChrome.None;

        graph.Options = GraphOptions.DrawIo();

        Assert.Equal(NodeChrome.None, graph.ResolvedChrome(node));
    }

    [Fact]
    public void ThePresetsStillLeaveTheNodeMetricsAtTheirDefaultsUntilPhaseFourSetsThem()
    {
        foreach (var options in new[] { GraphOptions.N8n(), GraphOptions.DrawIo(), GraphOptions.Uml(), GraphOptions.RScript() })
        {
            Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
            Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
            Assert.False(options.Nodes.LabelInFootprint);
        }
    }
```

If `GraphOptions.RScript()` does not exist, drop it from the array rather than adding it — the
preset factories are phase 4's.

- [ ] **Step 2: Run the gate tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphOutsideLabelTests"`

Expected: PASS, 18 tests.

- [ ] **Step 3: Build the whole solution and confirm no new warnings**

Run: `dotnet build "Darkraise Framework.slnx"`

Expected: `0 Error(s)`, and no `CS0618` anywhere under `src/Darkraise.Win32UI` — none of the new code
may read a phase-1 forwarder. Confirm with:

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj --no-incremental -v n | grep -c CS0618`

Expected: `0`.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`

Expected: every test passes except the known load-sensitive set named in Global Constraints. Compare
against the recorded baseline of 11,763 passed / 3 failed / 1 skipped at `55555183`; the pass count
should rise by the number of tests this phase added and the failure set should be a subset of the
known one. Any new name in the failure list is a regression — investigate it, do not attribute it to
load without an A/B against a stashed baseline at the same load.

- [ ] **Step 5: Shut the build servers down**

Run: `dotnet build-server shutdown`

- [ ] **Step 6: Format and commit**

```bash
csharpier format tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git add tests/Darkraise.Tests/Win32UI/NodeGraphOutsideLabelTests.cs
git commit -m "test(nodegraph): gate the content-fitting phase"
```

---

## Phase exit criteria

- A built-in card measures its content plus the resolved padding on every side, and its label is
  arranged inside that padding rather than clipped by a box measured without it.
- A consumer-registered template and a `"shape"` node measure exactly what they measured before this
  phase — `NodeGraphRegistryTests` and `NodeGraphShapeContentTests` pass untouched.
- `Chrome = None` produces a node the size of its content with no surface and no resting border, and
  still shows a selection ring.
- `MinSize` floors the measured footprint and leaves `MinWidth`/`MinHeight` — the resize floor —
  alone.
- A `Below` or `Above` name on a template node is painted once, outside the box, by the host; the
  built-in label inside stops being drawn and stops being measured; and a double-click opens the
  editor over the caption.
- `LabelInFootprint` grows the footprint by the caption band and the content gives that band up.
- `VisualBounds` differs from the footprint only for an unreserved outside caption, and exactly six
  consumers read it: fit view, minimap, marquee, `NodeAt`, label edit and toolbar anchoring.
- A version-3 document's absent `labelPlacement` still loads as `Inside`; a version-4 document
  round-trips an inherited value as still inherited and a pinned `Inside` as still pinned.
- `dotnet build "Darkraise Framework.slnx"` reports zero errors and zero `CS0618` inside
  `Darkraise.Win32UI`.
- The full suite passes apart from the known load-sensitive failures, and exactly two existing tests
  were modified: `NodeGraphHostTests.HostChildren_StayArrangedAtLogicalSizeUnderZoom` (a fixture) and
  `NodeGraphJsonV3Tests.WritesVersionThree` (a version string, renamed).

## What phase 3 deliberately does not do

- **No preset changes.** The spec's preset table assigns `Chrome`, `LabelPlacement` and
  `LabelInFootprint` per preset; that lands in phase 4 with the samples that show it and the modder
  adoption that consumes it. Task 9 pins that the factories still leave them at their defaults.
- **No `Edges.Attachment`.** It is a new option the spec puts in the `Edges` group as a default for
  new nodes. Without it there is nothing for `edgeAttachment` to inherit, which is why design
  decision E keeps that key out of the version-4 rule.
- **No `LabelPlacement.Right`.** The modder places labels below and to the right; the framework enum
  has three members and closing that gap is deferred until the modder actually adopts framework
  labels, which the narrowed phase 4 does not do.
- **No public padding opt-in for consumer templates.** The registration flag is internal on purpose:
  a template that wants an inset builds it into its own content, the way every other Win32UI control
  does. Adding a public flag is a spec change.
- **No edge-anchoring change.** Edges keep meeting the footprint, including the reserved caption band
  on a node that has one. Narrowing anchoring to the content rectangle would move every routed edge
  on every shape node, which is the kind of baseline move risk 2 says is a regression signal.
- **No modder work.** The script canvas keeps its explicit sizes and its own labels, so nothing here
  should reach it. If `refused`, `identical`, `crossings` or `occlusions` move when the modder is
  next run against this branch, that is a regression to investigate, not a re-pin.
