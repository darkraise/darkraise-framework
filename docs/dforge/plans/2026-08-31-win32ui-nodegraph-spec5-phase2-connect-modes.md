# NodeGraph Spec 5, Phase 2 — Connect Modes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give `NodeGraph` two new ways to start a connection — a centre disc (`Center`) and a
hover band along the outline (`PerimeterHover`) — alongside today's fixed ports, selected per graph
through `Options.Interaction.ConnectMode`.

**Architecture:** Three new options land on the existing `GraphInteractionOptions` group (phase 1's
spine). A per-node *effective* mode resolves the graph mode against two suppression thresholds and
falls back to `Ports` on nodes too small to carry the affordance. Two new partial files own the new
hit-tests. The press path gains one arming state, `ConnectPressPending`, mirroring the existing
`PressPending` so a centre press selects immediately and only promotes to a connection once the
pointer leaves the click-tolerance rectangle. Drop-target resolution is brought onto host z-order,
and a connection whose end lands on a `Fixed` node resolves to that node's nearest real handle at
both ends so no dead edge can be committed.

**Tech Stack:** C# 13 / .NET 10 (`net10.0-windows`), `Darkraise.Win32UI`, xUnit
(`Darkraise.Tests`), csharpier (printWidth 130).

**Spec:** `docs/superpowers/specs/2026-08-30-win32ui-nodegraph-spec5-configurable-graph-design.md`
— section 2, "Connect modes". Read it alongside this plan.

**Predecessor:** `docs/superpowers/plans/2026-08-31-win32ui-nodegraph-spec5-phase1-options-spine.md`,
landed on `master` (commits `4d512d3b`..`aa3c5373`). `GraphOptions` and its five groups exist; every
public settable configuration property on `NodeGraph` is an `[Obsolete]` forwarder onto a group.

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
- **`git add` explicit paths, never a directory.** For the same reason: a directory-level add can
  sweep in files you did not intend to touch. Each task's commit step names its paths.
- **After any build or test session run `dotnet build-server shutdown`.** The .NET toolchain leaves
  VBCSCompiler, MSBuild workers and `testhost` processes behind otherwise.
- **File-scoped namespaces, nullable enabled, primary constructors, collection expressions.**
- **Comments explain WHY, never WHAT.** Match the density of the surrounding NodeGraph files, which
  is high and reason-giving. Never reference this plan, this phase, or a task number in a comment.
- **English only** in code, comments, tests and commit messages.
- **Commit format:** `<type>(<scope>): <subject>`, subject no longer than 50 characters, imperative,
  no trailing period. Scope is `nodegraph` throughout this phase.
- **New numeric constants AND field initialisers need `[ThemeExempt("...")]`** with a reason
  string, the way `HandleHitRadius` and `ResizeHandleHitRadius` already do. The `DRUI020` analyzer
  is enforced at error severity in this control, and it fires on a bare numeric default in an
  options group's backing field just as it does on a `const`.
- **Do not modify an existing test to accommodate this phase.** A pinned invalidation or paint
  counter that moves is a regression to investigate, not a number to update. The one deliberate
  exception is called out explicitly in Task 6, and it is a tie-break comparison, not a count.
- **Known-flaky baseline.** Under full-suite load these fail and pass in isolation:
  `StressLayoutTimingTests.CorpusSizedComponentLaysOutWithinBudget`,
  `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget`, and three `CalendarRangeFocusTests`
  (`RangeBand_MultiRow_OneFillPerRowRun_NoPerCellFills`, `HomeEnd_JumpToWeekFirstAndLast`,
  `RangePreview_BandToHoveredDay_WithBorderFocusOutline_TracksInstantly`). The three Calendar ones
  fail even in a small filtered run and are unrelated to NodeGraph. Verified on `master` at
  `aa3c5373` before this phase started: 11,692 passed, 8 failed, all in that set.
- **Test class convention.** NodeGraph test classes carry `[Collection("ThemeManager")]` and call
  `ThemeManager.Initialize()` in the constructor. A graph under test is constructed with
  `IsVisualNode = true` and arranged via `graph.ArrangeOverride(new Rectangle(0, 0, W, H))` before
  any hit-test, or screen-to-graph mapping is meaningless.
- **Reuse the test seams that exist; do not invent parallel ones.** `NodeGraph` already exposes
  `CurrentModeForTests` (returning `NodeGraph.InteractionMode`), `IsConnectingForTests`,
  `HostFor(GraphNode)`, `OnHostPressedForTests`, `OnMouseMoveForTests`, `OnMouseUpForTests`,
  `SetDragThresholdForTests(int, int)`, `ConnectionSnapTargetForTests`, `BeginConnectionForTests`,
  `CancelConnectionForTests`, `PaintOrderForTests`, and the paint counters. `UpdateHover(int, int)`,
  `HoveredNode`, `HoveredHandle` and `NodeCentre` are `internal` and callable from tests directly.
  Assert on interaction state through `CurrentModeForTests`, never through a new boolean seam.
- **Painting is asserted through `VisualTreeRenderer.Render(graph, ctx, W, H)` with a
  `RecordingDrawingContext`** — the recorder the Win32UI suite already uses (`ctx.Rects` entries
  carry `Op` and `Color`). There is no `NullDrawingContext`.
- **Pin the drag threshold** with `graph.SetDragThresholdForTests(2, 2)` in any helper whose tests
  promote a press, rather than inheriting the host machine's mouse settings.

---

## File Structure

**New production files**

| File | Responsibility |
| --- | --- |
| `src/Darkraise.Win32UI/Controls/NodeGraph/GraphConnectMode.cs` | The three-member public enum. |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ConnectMode.cs` | Per-node effective mode, the grip radius formula, the two suppression thresholds, and the shared "which affordance is under this point" entry point. |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CenterGrip.cs` | The centre-disc hit test, scoped to one node. |
| `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.PerimeterHover.cs` | The radial band containment test, scoped to one node. |

**Modified production files**

| File | Change |
| --- | --- |
| `Options/GraphInteractionOptions.cs` | `ConnectMode`, `CenterGripRadius`, `PerimeterHoverBand`. |
| `NodeGraph.Options.cs` | One `OnOptionChanged` arm for the three new names. |
| `NodeGraph.Viewport.cs` | A `SetZoomForTests` seam. |
| `NodeGraph.Interaction.cs` | The `ConnectPressPending` mode, its press branch in `PressHost`, its promotion in `OnMouseMove`, its release in `OnMouseUp`, and its `PruneGesture` entry. |
| `NodeGraph.Keyboard.cs` | `CancelActiveGesture` handles the new mode. |
| `NodeGraph.Connection.cs` | Whole-body drop targets when the effective mode is not `Ports`; nearest-real-handle resolution for `Fixed` nodes at both ends. |
| `NodeGraph.EdgeRendering.cs` | `HandleAt` iterates host z-order. |
| `NodeGraph.ZOrder.cs` | `TopmostFirst()`, the shared hit-test order. |
| `GraphNodeHost.cs` | Paints the centre ring; suppresses port handles on a `Center` node except during a drag. |
| `NodeGraph.Hover.cs` | Tracks the hovered connect affordance so the ring can highlight. |

**One divergence from the spec's file list.** The spec names `NodeGraph.Overlay.cs` among the files
to edit. The ring is painted in `GraphNodeHost.OnPaintForeground` instead, which is where every other
per-node affordance — connection handles, resize grips — already paints, in the host's own local
space with the zoom applied. `NodeGraph.Overlay.cs` owns pinned chrome panels (zoom controls, the
minimap), which is a different concern, and putting the ring there would mean recomputing per-node
geometry in canvas space for no gain.

**New test files**

| File | Covers |
| --- | --- |
| `tests/Darkraise.Tests/Win32UI/GraphConnectModeOptionsTests.cs` | Task 1. |
| `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs` | Tasks 2, 3, 4. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs` | Tasks 5, 7. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs` | Tasks 5, 10. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphConnectZOrderTests.cs` | Task 6. |
| `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs` | Tasks 8, 9. |

---

### Task 1: The connect-mode options

Three properties onto the interaction group, and the enum they select from. No behaviour yet:
`Ports` is the default and every code path still reads the old one.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphConnectMode.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphInteractionOptions.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphConnectModeOptionsTests.cs`

**Interfaces:**
- Consumes: `GraphOptionsGroup.Set<T>(ref T, T, string?)` — phase 1's protected notifier, which
  compares with `EqualityComparer<T>.Default` and invokes `Changed` with the caller member name.
- Produces:
  - `public enum GraphConnectMode { Ports, Center, PerimeterHover }`
  - `GraphInteractionOptions.ConnectMode` returning `GraphConnectMode`, default `Ports`
  - `GraphInteractionOptions.CenterGripRadius` returning `float`, default `12f`, throwing
    `ArgumentOutOfRangeException` for a non-finite or non-positive value
  - `GraphInteractionOptions.PerimeterHoverBand` returning `float`, default `8f`, same validation

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphConnectModeOptionsTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class GraphConnectModeOptionsTests
{
    [Fact]
    public void TheDefaultModeIsPortsSoNothingChangesUntilAConsumerAsks()
    {
        var options = new GraphOptions();

        Assert.Equal(GraphConnectMode.Ports, options.Interaction.ConnectMode);
        Assert.Equal(12f, options.Interaction.CenterGripRadius);
        Assert.Equal(8f, options.Interaction.PerimeterHoverBand);
    }

    [Fact]
    public void EachNewPropertyRaisesItsOwnNameSoTheControlCanRouteTheSideEffect()
    {
        var options = new GraphOptions();
        List<string> raised = [];
        options.Interaction.Changed = raised.Add;

        options.Interaction.ConnectMode = GraphConnectMode.Center;
        options.Interaction.CenterGripRadius = 20f;
        options.Interaction.PerimeterHoverBand = 5f;

        Assert.Equal(["ConnectMode", "CenterGripRadius", "PerimeterHoverBand"], raised);
    }

    [Fact]
    public void AWriteOfTheSameValueIsSilent()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Center;

        List<string> raised = [];
        options.Interaction.Changed = raised.Add;
        options.Interaction.ConnectMode = GraphConnectMode.Center;

        Assert.Empty(raised);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ARadiusThatCouldNotDrawADiscIsRejected(float value)
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Interaction.CenterGripRadius = value);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Interaction.PerimeterHoverBand = value);
    }
}
```

Note: `GraphOptionsGroup.Changed` is `internal`, and `Darkraise.Tests` already reaches internals of
`Darkraise.Win32UI` — the phase-1 tests set `Changed` the same way. If the assembly attribute is
missing, that is a bug to fix, not a reason to weaken the test.

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeOptionsTests"`

Expected: build failure — `GraphConnectMode` does not exist, `ConnectMode` is not a member of
`GraphInteractionOptions`.

- [ ] **Step 3: Add the enum**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/GraphConnectMode.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where on a node a connection drag may start. One mode is live at a time, per graph, so the press
/// path never has to decide between two competing affordances on the same pixel.
/// </summary>
public enum GraphConnectMode
{
    /// <summary>From a connection handle only: the fixed ports a node declares.</summary>
    Ports,

    /// <summary>From a disc at the node's centre; the rest of the body still drags the node.</summary>
    Center,

    /// <summary>From a band just inside the outline; the interior still drags the node.</summary>
    PerimeterHover,
}
```

- [ ] **Step 4: Add the three properties**

In `Options/GraphInteractionOptions.cs`, add `using System.Runtime.CompilerServices;` under the
namespace declaration, the backing fields alongside the existing ones, and the properties after
`Interactive`:

```csharp
    private GraphConnectMode _connectMode;
    private float _centerGripRadius = 12f;
    private float _perimeterHoverBand = 8f;
```

```csharp
    /// <summary>Where on a node a connection drag may start; see <see cref="GraphConnectMode"/>.</summary>
    public GraphConnectMode ConnectMode { get => _connectMode; set => Set(ref _connectMode, value); }

    /// <summary>
    /// The centre disc's radius in graph units, before it is capped against the node's own size.
    /// A disc wider than the node would leave no body to drag it by, so the cap, not this value,
    /// is what a small node actually gets.
    /// </summary>
    public float CenterGripRadius
    {
        get => _centerGripRadius;
        set
        {
            ThrowIfNotDrawable(value);
            Set(ref _centerGripRadius, value);
        }
    }

    /// <summary>How far inside the outline the connect band reaches, in graph units.</summary>
    public float PerimeterHoverBand
    {
        get => _perimeterHoverBand;
        set
        {
            ThrowIfNotDrawable(value);
            Set(ref _perimeterHoverBand, value);
        }
    }

    /// <summary>
    /// Validation lives here rather than on the control, so a consumer writing the group directly is
    /// held to the same contract. A zero or negative extent is not a smaller affordance, it is one
    /// that can never be hit — and a non-finite one poisons every distance test that reads it.
    /// </summary>
    private static void ThrowIfNotDrawable(float value, [CallerMemberName] string? name = null)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(name, value, "A connect affordance extent must be finite and positive.");
    }
```

- [ ] **Step 5: Route the change to a repaint**

In `NodeGraph.Options.cs`, inside `OnOptionChanged`, add an arm next to the existing
`GraphNodeOptions.HandleVisibility` case:

```csharp
            case nameof(GraphInteractionOptions.ConnectMode):
            case nameof(GraphInteractionOptions.CenterGripRadius):
            case nameof(GraphInteractionOptions.PerimeterHoverBand):
                // The affordance is painted, so a live change has to reach the screen. Left out of
                // ReconciledOptions on purpose: the Options setter already invalidates once at the
                // end, so replaying these would only repaint the same frame twice.
                Invalidate();
                break;
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeOptionsTests"`

Expected: PASS, 7 tests (3 facts plus 4 theory cases).

- [ ] **Step 7: Confirm the phase-1 gate still holds**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphOptionsGateTests|FullyQualifiedName~GraphOptionsWiringTests"`

Expected: PASS. `OptionNamesAreUniqueAcrossTheGroups` is the one that matters — none of the three
new names may collide with a member of another group.

- [ ] **Step 8: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): add the connect mode options"
```

---

### Task 2: The effective mode and its suppression thresholds

The graph picks a mode; each node either can carry it or cannot. A node too small for the affordance
falls back to `Ports` rather than becoming a node that can be dropped on but never connected from.

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ConnectMode.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphViewportOptions.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs`

**Interfaces:**
- Consumes: `GraphInteractionOptions.ConnectMode` / `.CenterGripRadius` / `.PerimeterHoverBand`
  (Task 1); `NodeGraph.NodeCentre(GraphNode)` and `GraphNode.EffectiveWidth` / `.EffectiveHeight`;
  the private `_viewport` field and `SetViewport(GraphViewport)` in `NodeGraph.Viewport.cs`.
- Produces:
  - `internal GraphConnectMode EffectiveConnectMode(GraphNode node)`
  - `internal float CenterGripRadiusFor(GraphNode node)`
  - `internal GraphConnectMode EffectiveConnectModeForTests(GraphNode node)`
  - `internal float CenterGripRadiusForTests(GraphNode node)`
  - `internal void NodeGraph.SetZoomForTests(float zoom)`
  - `internal void GraphViewportOptions.SetZoomRangeForTests(float min, float max)`
  - constants `CenterGripExtentFraction = 0.35f`, `MinConnectAffordance = 6f`,
    `MinConnectAffordanceScreen = 4f`

**Why two thresholds.** The radius is in graph units but hittability is a screen property. At the
modder's `MinZoom = 0.05`, a 36-unit node's grip projects to well under one pixel — invisible,
unhittable, and still a connect trap on the exact centre pixel. The graph-unit test alone would miss
that; the screen test alone would let the affordance flicker in and out on zoom for a node that is
simply too small to carry it.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphConnectModeResolutionTests
{
    public GraphConnectModeResolutionTests() => ThemeManager.Initialize();

    private static NodeGraph GraphWith(GraphConnectMode mode, float width, float height)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Options.Interaction.ConnectMode = mode;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = width,
                Height = height,
            }
        );
        return graph;
    }

    [Fact]
    public void PortsStaysPortsWhateverTheNodeSize()
    {
        var graph = GraphWith(GraphConnectMode.Ports, 4f, 4f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void ACardSizedNodeCarriesTheCentreDisc()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);

        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void TheDiscIsCappedSoATwentyUnitNodeKeepsADraggableMargin()
    {
        var graph = GraphWith(GraphConnectMode.Center, 20f, 20f);
        var node = graph.Nodes["a"]!;

        // 0.35 x 20 = 7, against a half-extent of 10: three units of body on every side stay
        // grabbable, which is the whole point of the cap.
        Assert.Equal(7f, graph.CenterGripRadiusForTests(node), 3);
        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(node));
    }

    [Fact]
    public void ANodeTooSmallInGraphUnitsFallsBackToPorts()
    {
        // 0.35 x 16 = 5.6, under the six-unit floor.
        var graph = GraphWith(GraphConnectMode.Center, 16f, 16f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void ANodeLargeEnoughInGraphUnitsButNotOnScreenFallsBackToPorts()
    {
        var graph = GraphWith(GraphConnectMode.Center, 40f, 40f);
        var node = graph.Nodes["a"]!;
        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(node));

        // 0.35 x 40 = 14 graph units, which at 0.05 zoom is 0.7 screen pixels: a connect trap on a
        // pixel the user can neither see nor aim at.
        graph.Options.Viewport.SetZoomRangeForTests(0.05f, 4f);
        graph.SetZoomForTests(0.05f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(node));
    }

    [Fact]
    public void ThePerimeterBandIsSuppressedByTheInteriorItLeavesBehindNotByItsOwnWidth()
    {
        // min(w, h) / 2 - band = 10 - 8 = 2, under the six-unit floor: on a node this small the band
        // would be nearly the whole node, leaving no interior to drag by.
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 20f, 20f);
        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));

        var roomy = GraphWith(GraphConnectMode.PerimeterHover, 100f, 50f);
        Assert.Equal(GraphConnectMode.PerimeterHover, roomy.EffectiveConnectModeForTests(roomy.Nodes["a"]!));
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: build failure — `EffectiveConnectModeForTests`, `CenterGripRadiusForTests`,
`SetZoomForTests` and `SetZoomRangeForTests` do not exist.

- [ ] **Step 3: Write the resolution**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ConnectMode.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("connect-affordance geometry, not themed chrome — the share of a node's short axis a centre disc may claim")]
    private const float CenterGripExtentFraction = 0.35f;

    [ThemeExempt("connect-affordance geometry, not themed chrome — the smallest affordance worth offering, in graph units")]
    private const float MinConnectAffordance = 6f;

    [ThemeExempt("connect-affordance geometry, not themed chrome — the same floor projected to screen pixels")]
    private const float MinConnectAffordanceScreen = 4f;

    internal GraphConnectMode EffectiveConnectModeForTests(GraphNode node) => EffectiveConnectMode(node);

    internal float CenterGripRadiusForTests(GraphNode node) => CenterGripRadiusFor(node);

    /// <summary>
    /// The mode this node can actually carry. A node whose affordance would be too small to see or
    /// to aim at falls back to <see cref="GraphConnectMode.Ports"/> — without that, it could be
    /// dropped on but never connected from, and the exact centre pixel would still be a trap.
    /// </summary>
    internal GraphConnectMode EffectiveConnectMode(GraphNode node)
    {
        var mode = Options.Interaction.ConnectMode;
        if (mode == GraphConnectMode.Ports)
            return GraphConnectMode.Ports;

        // Two different quantities, because the affordances shrink from opposite directions: the
        // disc is what the user aims at, while for the band it is the interior left over that has
        // to stay big enough — a band on a tiny node is most of the node.
        float extent = MathF.Min(node.EffectiveWidth, node.EffectiveHeight);
        float affordance =
            mode == GraphConnectMode.Center ? CenterGripRadiusFor(node) : extent / 2f - Options.Interaction.PerimeterHoverBand;

        // The graph-unit floor is about the node, the screen floor about the camera: a node big
        // enough on paper is still unhittable at a hundredth of its size.
        if (affordance < MinConnectAffordance || affordance * _viewport.Zoom < MinConnectAffordanceScreen)
            return GraphConnectMode.Ports;

        return mode;
    }

    /// <summary>
    /// The centre disc's radius on this node: the configured value, capped against the node's short
    /// axis so the body always keeps a margin to drag by.
    /// </summary>
    internal float CenterGripRadiusFor(GraphNode node) =>
        MathF.Min(
            Options.Interaction.CenterGripRadius,
            CenterGripExtentFraction * MathF.Min(node.EffectiveWidth, node.EffectiveHeight)
        );
}
```

- [ ] **Step 4: Add the two zoom test seams**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`, next to the existing test
seams:

```csharp
    /// <summary>Test seam: set the camera scale without going through a wheel event or a fit.</summary>
    internal void SetZoomForTests(float zoom) => SetViewport(_viewport with { Zoom = zoom });
```

In `Options/GraphViewportOptions.cs`, expose the existing coupled setter, which is where the pair is
validated together:

```csharp
    internal void SetZoomRangeForTests(float min, float max) => SetZoomRange(min, max);
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: PASS, 6 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): resolve the per node connect mode"
```

---

### Task 3: The centre-disc hit test

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CenterGrip.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs` (append)

**Interfaces:**
- Consumes: `EffectiveConnectMode`, `CenterGripRadiusFor` (Task 2); `ScreenToGraph(float, float)`
  (`NodeGraph.Viewport.cs:143`); `NodeCentre(GraphNode)` and
  `PerimeterGripFor(GraphNode, HandleKind)` (`NodeGraph.Perimeter.cs`).
- Produces:
  - `internal GraphHandle? CenterGripAt(GraphNode node, float screenX, float screenY)`
  - `internal GraphHandle? CenterGripAtForTests(GraphNode node, float screenX, float screenY)`

**Why it takes a node rather than scanning.** A global scan in the style of `HandleAt` would let a
large node's centre — lying underneath a small node stacked on top of it — steal a press aimed at
the small node. The press path always knows which host was pressed, so the node is an input, not a
search result.

**Why the synthetic source grip.** `PerimeterGripFor(node, HandleKind.Source)` returns the
`perimeter-out` handle the connection state machine already knows how to pin, and
`HandlePosition` maps a synthetic perimeter handle to the node centre
(`NodeGraph.EdgeRendering.cs:167-168`), so the pending line starts exactly where the user pressed.
On a `Fixed` node it would otherwise commit a dead edge; Task 7 resolves that at both ends.

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs`, inside the class:

```csharp
    [Fact]
    public void TheDiscAnswersAtTheCentreAndNotAtTheCorner()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;

        // The node spans (100,100)-(200,150) in graph units, and the identity viewport makes those
        // screen coordinates too.
        Assert.NotNull(graph.CenterGripAtForTests(node, 150f, 125f));
        Assert.Null(graph.CenterGripAtForTests(node, 105f, 105f));
    }

    [Fact]
    public void TheDiscEdgeIsInclusiveAndOneUnitFurtherIsNot()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;
        float radius = graph.CenterGripRadiusForTests(node);

        Assert.NotNull(graph.CenterGripAtForTests(node, 150f + radius, 125f));
        Assert.Null(graph.CenterGripAtForTests(node, 150f + radius + 1f, 125f));
    }

    [Fact]
    public void ASuppressedNodeOffersNoDiscAtAll()
    {
        var graph = GraphWith(GraphConnectMode.Center, 16f, 16f);
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.CenterGripAtForTests(node, node.X + 8f, node.Y + 8f));
    }

    [Fact]
    public void AnUnconnectableNodeOffersNoDisc()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;
        node.Connectable = false;

        Assert.Null(graph.CenterGripAtForTests(node, 150f, 125f));
    }

    [Fact]
    public void TheGripIsTheSyntheticSourceHandleSoTheStateMachineHasSomethingToPin()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;

        var grip = graph.CenterGripAtForTests(node, 150f, 125f);

        Assert.NotNull(grip);
        Assert.Equal("perimeter-out", grip.Id);
        Assert.Equal(HandleKind.Source, grip.Kind);
        Assert.Same(node, grip.Owner);
    }
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: build failure — `CenterGripAtForTests` does not exist.

- [ ] **Step 3: Write the hit test**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CenterGrip.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal GraphHandle? CenterGripAtForTests(GraphNode node, float screenX, float screenY) =>
        CenterGripAt(node, screenX, screenY);

    /// <summary>
    /// The centre grip of one node, if the point is inside its disc. Resolved against the node the
    /// press landed on rather than by scanning every node: a large node's centre lying under a small
    /// node stacked on it would otherwise steal a press aimed at the small one.
    /// </summary>
    internal GraphHandle? CenterGripAt(GraphNode node, float screenX, float screenY)
    {
        if (!node.Visible || !node.Connectable || EffectiveConnectMode(node) != GraphConnectMode.Center)
            return null;

        var p = ScreenToGraph(screenX, screenY);
        var centre = NodeCentre(node);
        float radius = CenterGripRadiusFor(node);
        float dx = p.X - centre.X;
        float dy = p.Y - centre.Y;

        return dx * dx + dy * dy <= radius * radius ? PerimeterGripFor(node, HandleKind.Source) : null;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: PASS, 11 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): hit test the centre grip"
```

---

### Task 4: The perimeter hover band

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.PerimeterHover.cs`
- Test: `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs` (append)

**Interfaces:**
- Consumes: `EffectiveConnectMode` (Task 2); `ScreenToGraph`; `NodeCentre`; `PerimeterGripFor`;
  `ShapeGeometryRegistry.For(GraphShape)` and `IShapeGeometry.PerimeterToward(float w, float h,
  GraphPoint target)` — the target is in the node's **local** space, origin at its top-left, and the
  returned point is local too (`Shapes/IShapeGeometry.cs`).
- Produces:
  - `internal bool InPerimeterBand(GraphNode node, GraphPoint p)`
  - `internal GraphHandle? PerimeterBandGripAt(GraphNode node, float screenX, float screenY)`
  - `internal bool InPerimeterBandForTests(GraphNode node, GraphPoint p)`

**The band test is radial, and that is a deliberate approximation.** `IShapeGeometry` offers
`Outline`, `PerimeterToward`, `LabelRect` and `DefaultSize` — there is no containment or
distance-to-outline query, and adding one is unscoped shape work. So a point is in-band when its
distance from the node centre lies within `[outlineDistance - band, outlineDistance]`, where
`outlineDistance` is the distance from the centre to the outline point along the same ray. That is
exact for star-convex shapes, which is nearly all of them, and an accepted approximation on concave
art shapes such as `Cloud` and `UmlActor`, where "N units inside the outline" has no single meaning.
Nodes cannot rotate — `GraphNode` has no rotation — so that case does not arise.

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Tests/Win32UI/GraphConnectModeResolutionTests.cs`, inside the class:

```csharp
    [Fact]
    public void TheBandHugsTheOutlineAndLeavesTheInteriorAlone()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        // The node spans (100,100)-(200,200); the band is the default eight units inside the edge.
        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(196f, 150f)));
        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(150f, 104f)));
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(150f, 150f)));
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));
    }

    [Fact]
    public void APointOutsideTheOutlineIsNotInTheBand()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(210f, 150f)));
    }

    [Fact]
    public void AWiderBandReachesFurtherIn()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));

        graph.Options.Interaction.PerimeterHoverBand = 25f;

        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));
    }

    [Fact]
    public void ABandPressOnASuppressedNodeYieldsNoGrip()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 20f, 20f);
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.PerimeterBandGripAtForTests(node, 118f, 110f));
    }

    [Fact]
    public void ABandPressYieldsTheSameSyntheticSourceGripTheDiscDoes()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        var grip = graph.PerimeterBandGripAtForTests(node, 196f, 150f);

        Assert.NotNull(grip);
        Assert.Equal("perimeter-out", grip.Id);
        Assert.Equal(HandleKind.Source, grip.Kind);
        Assert.Same(node, grip.Owner);
    }
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: build failure — `InPerimeterBandForTests` and `PerimeterBandGripAtForTests` do not exist.

- [ ] **Step 3: Write the band test**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.PerimeterHover.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    internal bool InPerimeterBandForTests(GraphNode node, GraphPoint p) => InPerimeterBand(node, p);

    internal GraphHandle? PerimeterBandGripAtForTests(GraphNode node, float screenX, float screenY) =>
        PerimeterBandGripAt(node, screenX, screenY);

    /// <summary>
    /// Whether a graph point lies in the connect band just inside the node's outline. The test is
    /// radial rather than a true distance-to-outline, because <see cref="IShapeGeometry"/> answers
    /// only "where does the outline sit along this ray" — exact for the star-convex shapes, which is
    /// nearly all of them, and an accepted approximation on concave art shapes where "N units inside
    /// the outline" has no single meaning anyway.
    /// </summary>
    internal bool InPerimeterBand(GraphNode node, GraphPoint p)
    {
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        var geometry = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle);
        var local = geometry.PerimeterToward(w, h, new GraphPoint(p.X - node.X, p.Y - node.Y));

        float outlineDistance = MathF.Sqrt(
            (local.X - w / 2f) * (local.X - w / 2f) + (local.Y - h / 2f) * (local.Y - h / 2f)
        );

        var centre = NodeCentre(node);
        float distance = MathF.Sqrt((p.X - centre.X) * (p.X - centre.X) + (p.Y - centre.Y) * (p.Y - centre.Y));

        return distance <= outlineDistance && distance >= outlineDistance - Options.Interaction.PerimeterHoverBand;
    }

    /// <summary>
    /// The connect grip for a band press on one node, scoped to that node for the same reason the
    /// centre disc is: the press path already knows which host it landed on.
    /// </summary>
    internal GraphHandle? PerimeterBandGripAt(GraphNode node, float screenX, float screenY)
    {
        if (!node.Visible || !node.Connectable || EffectiveConnectMode(node) != GraphConnectMode.PerimeterHover)
            return null;

        return InPerimeterBand(node, ScreenToGraph(screenX, screenY)) ? PerimeterGripFor(node, HandleKind.Source) : null;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~GraphConnectModeResolutionTests"`

Expected: PASS, 16 tests.

- [ ] **Step 5: Add the shared entry point the press path will call**

Append to `NodeGraph.ConnectMode.cs`:

```csharp
    /// <summary>
    /// The connect affordance under a point on one node, whichever mode that node effectively
    /// carries. One entry point so the press path, the hover path and the painter cannot drift on
    /// which affordance is live where.
    /// </summary>
    internal GraphHandle? ConnectAffordanceAt(GraphNode node, float screenX, float screenY) =>
        EffectiveConnectMode(node) switch
        {
            GraphConnectMode.Center => CenterGripAt(node, screenX, screenY),
            GraphConnectMode.PerimeterHover => PerimeterBandGripAt(node, screenX, screenY),
            _ => null,
        };
```

- [ ] **Step 6: Run the full NodeGraph suite to confirm nothing moved**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph|FullyQualifiedName~GraphConnect|FullyQualifiedName~GraphOptions"`

Expected: PASS. Nothing calls the new code yet, so any failure here is unrelated and must be
investigated before continuing.

- [ ] **Step 7: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): hit test the perimeter band"
```

---
### Task 5: Arming a connection from the body

The press branch, its new interaction mode, and every path that has to know about it. This is the
task that makes the two hit-tests reachable.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs`

**Interfaces:**
- Consumes: `ConnectAffordanceAt(GraphNode, float, float)` (Task 4); the connection state fields
  `_connectionSourceNode`, `_connectionSourceHandle`, `_connectionFreeEnd`
  (`NodeGraph.Connection.cs`); `UpdateConnection(int, int)`, `ResetConnectionState()`,
  `CancelConnection()`; `ExceedsDragThreshold(int, int)`, `SelectNode(GraphNode, bool)`,
  `CaptureMouse()`, `IsStillInGraph(GraphNode)`.
- Produces:
  - `InteractionMode.ConnectPressPending`
  - `InteractionMode.ConnectPressPending`, observable through the existing `CurrentModeForTests`
  - the press ordering below, pinned by tests

**Press ordering, in full.** The centre disc and the band sit between the waypoint grips and the
Ctrl toggle:

```
reconnect -> handles -> resize grips -> waypoint grips
           -> centre disc / hover band (unmodified presses only)
           -> Ctrl toggle -> body
```

Every one of those four ahead of it is load-bearing. All six resize grips sit on the perimeter
(`NodeGraph.Resize.cs:30-46`), i.e. inside the hover band, so a selected node must stay resizable. A
waypoint dragged over a node must stay grabbable, which the code already calls out as its own
invariant (`NodeGraph.Interaction.cs:327-333`). And the Ctrl toggle is tested after `HandleAt`
(`:337-341`), so a disc covering a third of the node would swallow Ctrl+click and break deselection.

Note the existing press-ordering comment's rationale does not transfer to `Center` — an edge
endpoint sits on the perimeter, never at the centre — but it does apply to `PerimeterHover`, where
band and endpoint genuinely coincide.

**Press arms, it does not connect.** `BeginConnection` enters `Connecting` on press, and a release
with no snap target is a no-op. Left as is, clicking the middle of a card — the most natural place
to click — would never connect and, worse, would bypass the body-press path entirely, so the node
would neither select nor drag. So a centre press **selects immediately and arms**, exactly as
`PressHost` already does for a body press, and promotes to `Connecting` only once the pointer leaves
the click-tolerance rectangle. Selection is on **press**, not release.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCenterConnectTests
{
    public NodeGraphCenterConnectTests() => ThemeManager.Initialize();

    /// <summary>Two 100x50 cards, "a" at (100,100) and "b" at (400,100), under the centre-disc mode.</summary>
    internal static NodeGraph TwoCards(GraphConnectMode mode = GraphConnectMode.Center)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options.Interaction.ConnectMode = mode;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    /// <summary>The host of a node, so a press can be routed the way the input router routes it.</summary>
    internal static GraphNodeHost HostOf(NodeGraph graph, string id) => graph.HostFor(graph.Nodes[id]!)!;

    /// <summary>Press a graph-space point on a node, converting to the host-local coordinates the router uses.</summary>
    internal static void PressAt(NodeGraph graph, string id, float graphX, float graphY, bool control = false)
    {
        var host = HostOf(graph, id);
        graph.OnHostPressedForTests(host, MouseButton.Left, (int)graphX - host.X, (int)graphY - host.Y, control);
    }

    [Fact]
    public void ACentrePressSelectsImmediatelyAndArmsRatherThanConnecting()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);

        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void AClickInTheCentreConnectsNothing()
    {
        var graph = TwoCards();
        int edgesBefore = graph.Edges.Count;

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.Equal(edgesBefore, graph.Edges.Count);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void LeavingTheToleranceRectanglePromotesTheArmToAConnection()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(260, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void APressOffTheDiscStillDragsTheNode()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 108f, 105f);
        graph.OnMouseMove(160, 160);

        Assert.False(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void CtrlClickInTheCentreStillTogglesMembership()
    {
        var graph = TwoCards();
        graph.SelectNodeForTests(graph.Nodes["a"]!);

        PressAt(graph, "a", 150f, 125f, control: true);

        Assert.False(graph.Nodes["a"]!.Selected);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ARemovedNodeCancelsTheArmRatherThanConnectingFromNothing()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        graph.Nodes.Remove(graph.Nodes["a"]!);
        graph.OnMouseMove(260, 125);

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void EscapeCancelsAnArmedConnection()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        graph.CancelActiveGestureForTests();

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }
}
```

Create `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPerimeterHoverTests
{
    public NodeGraphPerimeterHoverTests() => ThemeManager.Initialize();

    [Fact]
    public void ABandPressArmsAConnectionAndTheInteriorStillDrags()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 197f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);

        graph.CancelActiveGestureForTests();

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ASelectedNodeStaysResizableBecauseGripsAreTestedFirst()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNodeForTests(node);

        // The bottom-right resize grip sits on the outline, which is inside the hover band.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 200f, 150f);

        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphPerimeterHoverTests"`

Expected: build failure — `InteractionMode.ConnectPressPending`, `SelectNodeForTests` and
`CancelActiveGestureForTests` do not exist.

- [ ] **Step 3: Add the missing test seams**

Interaction state is read through the existing `CurrentModeForTests`, and the host through the
existing `HostFor(GraphNode)` — do not add parallel boolean seams for either. Only two are genuinely
missing. In `NodeGraph.Interaction.cs`, next to the existing seams:

```csharp
    internal void CancelActiveGestureForTests() => CancelActiveGesture();
```

In the selection partial (grep for `private void SelectNode(`), next to it:

```csharp
    internal void SelectNodeForTests(GraphNode node, bool additive = false) => SelectNode(node, additive);
```

- [ ] **Step 4: Add the interaction mode**

In `NodeGraph.Interaction.cs`, extend the enum. Append it rather than inserting mid-list — nothing
serialises these values, but a stable order keeps a diff readable:

```csharp
        DrawingAnnotation,

        /// <summary>
        /// A connect affordance was pressed and the node selected, but the pointer has not yet left
        /// the click-tolerance rectangle. The mirror of <see cref="PressPending"/> for a connection:
        /// a plain click in the middle of a card must select it, not start and abandon an edge.
        /// </summary>
        ConnectPressPending,
```

- [ ] **Step 5: Add the press branch**

In `PressHost`, between the waypoint-grip branch and the Ctrl toggle:

```csharp
        // Between the waypoint grips and the Ctrl toggle on purpose. Ahead of it: the resize grips
        // sit on the perimeter and so inside the hover band, and a waypoint dragged over a node has
        // to stay grabbable. Behind it: Ctrl+click is about the selection, and a disc covering a
        // third of the node would otherwise swallow every deselection.
        if (!control && ConnectAffordanceAt(host.Node, screenX, screenY) is { } connectGrip)
        {
            if (!host.Node.Selected)
                SelectNode(host.Node);

            // Arm rather than connect, for the same reason the body press below arms rather than
            // drags: a plain click in the middle of a card must leave the node selected and the
            // graph unchanged, not start an edge that the release then silently throws away.
            _connectionSourceNode = host.Node;
            _connectionSourceHandle = connectGrip;
            _connectionSnap = null;
            _connectionFreeEnd = ScreenToGraph(screenX, screenY);
            _gestureButton = button;
            _pressX = screenX;
            _pressY = screenY;
            _mode = InteractionMode.ConnectPressPending;
            CaptureMouse();
            return;
        }
```

- [ ] **Step 6: Promote on the first move past the threshold**

In `OnMouseMove`, immediately after the `InteractionMode.PressPending` block:

```csharp
        if (_mode == InteractionMode.ConnectPressPending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;

            // The press only holds a reference: a SelectionChanged handler may have removed the node
            // in the meantime, the same hazard PromoteToNodeDrag guards against.
            if (_connectionSourceNode is not { } armed || !IsStillInGraph(armed))
            {
                ResetConnectionState();
                return;
            }

            _mode = InteractionMode.Connecting;

            // Apply this same move rather than waiting for the next one, so the pending line follows
            // the pointer from the very message that crossed the threshold.
            UpdateConnection(x, y);
            return;
        }
```

- [ ] **Step 7: End the arm on release**

In `OnMouseUp`, after the `InteractionMode.PressPending` block:

```csharp
        if (_mode == InteractionMode.ConnectPressPending)
        {
            if (button != _gestureButton)
                return;

            // Released inside the tolerance rectangle: a click, not a connection. The node was
            // already selected on the way down, so there is nothing further to report.
            ResetConnectionState();
            return;
        }
```

- [ ] **Step 8: Teach the prune and the cancel about the new mode**

In `PruneGesture`, add to the switch:

```csharp
            InteractionMode.ConnectPressPending => _connectionSourceNode is { } armed && !IsStillInGraph(armed),
```

In `NodeGraph.Keyboard.cs`, `CancelActiveGesture`, add the case alongside `Connecting`:

```csharp
            case InteractionMode.Connecting:
            case InteractionMode.ConnectPressPending:
                CancelConnection();
                break;
```

- [ ] **Step 9: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphPerimeterHoverTests"`

Expected: PASS, 9 tests.

- [ ] **Step 10: Confirm the existing interaction suite is untouched**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`

Expected: PASS, apart from `NodeGraphRoutingTimingTests.LargeGraphRoutesWithinBudget` if the machine
is loaded. Every graph in those tests is left at the default `Ports`, so the new branch never runs
for them — a failure here means the branch is reachable when it should not be.

- [ ] **Step 11: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): arm a connection from the body"
```

---

### Task 6: Drop-target resolution follows host z-order

Whole-body targets make stacking visible, and neither hit-test consults it today: `HandleAt`
iterates `Nodes` in reverse while `FindSnapTarget` iterates forward and returns the first container.
Neither reads `ZIndex`. Both move onto the order the renderer already uses.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.ZOrder.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectZOrderTests.cs`

**Interfaces:**
- Consumes: `ContainerControl.Children`, `GraphNodeHost.Node`, `ResortHosts()` — hosts are already
  physically reordered by `(ZIndex, depth, model order)`, so `Children` in reverse *is* topmost-first.
- Produces: `internal IEnumerable<GraphNode> TopmostFirst()`.

**The one deliberate comparison change, and where it does *not* apply.** `FindSnapTarget` keeps a
best-so-far and accepts a new candidate on `<=`, so with a forward walk the *last* equidistant handle
won. Once iteration is topmost-first, "first wins" is what preserves the intent, so that one test
becomes `<`. It is a tie-break, not a behaviour change: it decides only between two handles at
exactly equal distance, and it decides in favour of the one painted on top. If a pinned test moves
because of it, stop and report it rather than re-pinning.

`HandleAt` needs no such change. Its `<=` is a radius test and it returns on the first hit, so
reversing the walk order carries the whole fix there.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphConnectZOrderTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectZOrderTests
{
    public NodeGraphConnectZOrderTests() => ThemeManager.Initialize();

    /// <summary>A big node with a small one stacked over it, both perimeter-attached and overlapping.</summary>
    private static NodeGraph Stacked(int smallZIndex)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "big",
                X = 100f,
                Y = 100f,
                Width = 200f,
                Height = 200f,
                EdgeAttachment = EdgeAttachment.Perimeter,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "small",
                X = 150f,
                Y = 150f,
                Width = 60f,
                Height = 60f,
                EdgeAttachment = EdgeAttachment.Perimeter,
                ZIndex = smallZIndex,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "source",
                X = 500f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    private static string? DropTargetIdAt(NodeGraph graph, float x, float y)
    {
        var source = graph.Nodes["source"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 550, 125);
        graph.OnMouseMove((int)x, (int)y);
        string? id = graph.ConnectionSnapTargetForTests?.Node.Id;
        graph.CancelConnectionForTests();
        return id;
    }

    [Fact]
    public void TheNodeOnTopTakesTheDropWhenTwoOverlap()
    {
        var graph = Stacked(smallZIndex: 1);

        Assert.Equal("small", DropTargetIdAt(graph, 180f, 180f));
    }

    [Fact]
    public void LoweringTheSmallNodeGivesTheDropBackToTheOneBeneathIt()
    {
        var graph = Stacked(smallZIndex: -1);

        Assert.Equal("big", DropTargetIdAt(graph, 180f, 180f));
    }

    [Fact]
    public void TopmostFirstMatchesThePaintOrderReversed()
    {
        var graph = Stacked(smallZIndex: 1);

        Assert.Equal(graph.PaintOrderForTests.Reverse().Select(n => n.Id), graph.TopmostFirstForTests().Select(n => n.Id));
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectZOrderTests"`

Expected: build failure on `TopmostFirstForTests`, then
`LoweringTheSmallNodeGivesTheDropBackToTheOneBeneathIt` failing with `"small"` — `FindSnapTarget`
iterates the model list and returns the first container regardless of stacking.

- [ ] **Step 3: Add the shared order**

In `NodeGraph.ZOrder.cs`, next to `PaintOrderForTests`:

```csharp
    internal IReadOnlyList<GraphNode> TopmostFirstForTests() => TopmostFirst().ToArray();

    /// <summary>
    /// Nodes topmost-first, which is the order a hit-test has to walk to agree with what the user
    /// sees. Hosts are already physically reordered by (ZIndex, depth, model order), so walking the
    /// children backwards is the whole answer — reading the model list instead would ignore stacking
    /// entirely, which is invisible while only handles are targets and obvious once whole bodies are.
    /// </summary>
    internal IEnumerable<GraphNode> TopmostFirst()
    {
        for (int i = Children.Count - 1; i >= 0; i--)
            if (Children[i] is GraphNodeHost host)
                yield return host.Node;
    }
```

- [ ] **Step 4: Move `HandleAt` onto it**

In `NodeGraph.EdgeRendering.cs`, replace the `for (int i = Nodes.Count - 1; ...)` loop header of
`HandleAt` with `foreach (var node in TopmostFirst())` and delete the now-dead `var node = Nodes[i];`.
The radius comparison stays as it is:

```csharp
    internal (GraphNode Node, GraphHandle Handle)? HandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        // Topmost-first, so a handle on a node stacked over another wins the point the way it wins
        // the pixel. The first hit is returned outright, which is why the tie-break below is strict.
        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.Connectable)
                continue;

            foreach (var handle in node.EdgeAttachment == EdgeAttachment.Perimeter ? ActiveGrips(node) : node.Handles)
            {
                if (!handle.Connectable)
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= HandleHitRadius * HandleHitRadius)
                    return (node, handle);
            }
        }

        return null;
    }
```

The inner loop already returns on the first hit, so no comparison change is needed here — the order
change alone carries it.

- [ ] **Step 5: Move `FindSnapTarget` onto it**

In `NodeGraph.Connection.cs`, change the `foreach (var node in Nodes)` header to
`foreach (var node in TopmostFirst())` and tighten the nearest-handle tie-break from `<=` to `<`:

```csharp
        foreach (var node in TopmostFirst())
```

```csharp
                // Strictly nearer, not merely as near: iteration is topmost-first, so keeping the
                // first of two equidistant handles keeps the one painted on top.
                if (distanceSquared < bestDistanceSquared)
```

Add the reason above the loop:

```csharp
        // Topmost-first. A whole-body drop target makes stacking visible in a way four small handles
        // never did: two overlapping nodes both contain the point, and the one the user sees on top
        // has to be the one that takes the drop.
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectZOrderTests"`

Expected: PASS, 3 tests.

- [ ] **Step 7: Run the whole NodeGraph suite — this task can move a pinned expectation**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`

Expected: PASS. A failure here is a real finding: report which test, what it pinned, and whether the
order change or the tie-break caused it. Do not edit the test.

- [ ] **Step 8: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "fix(nodegraph): resolve drop targets by z order"
```

---

### Task 7: A connection to a `Fixed` node is live at both ends

`Normalise` nulls the handle id only for `Perimeter` nodes, so a synthetic grip pinned on a `Fixed`
node records `perimeter-in` / `perimeter-out`, handle resolution fails, and `EndpointFor` returns
null — a dead edge that renders as nothing. `Center` must not require every node to be `Perimeter`,
so both ends resolve to a real handle instead.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs` (append)

**Interfaces:**
- Consumes: `EffectiveConnectMode` (Task 2); `InsideNode(GraphNode, GraphPoint)` and
  `IsSyntheticPerimeterHandle(GraphHandle)` (`NodeGraph.Perimeter.cs`);
  `HandlePosition(GraphNode, GraphHandle)`; `NodeCentre(GraphNode)`.
- Produces: `private GraphHandle? NearestHandleToward(GraphNode node, GraphPoint aim, HandleKind kind)`.

**Two holes, one shape.** The *target* end: a body drop on a `Fixed` node has no handle to aim for,
so the snap resolves to that node's nearest real handle of the wanted kind. The *source* end: the
grip the press pinned is synthetic, so at commit it resolves the same way, toward the peer. Fixing
only the target — as an earlier spec draft did — leaves the identical hole at the other end.

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs`, inside the class:

```csharp
    private static GraphEdge? ConnectCentreToCentre(NodeGraph graph)
    {
        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(450, 125);
        graph.OnMouseUp(MouseButton.Left, 450, 125);
        return graph.Edges.Count == 0 ? null : graph.Edges[graph.Edges.Count - 1];
    }

    [Fact]
    public void ACentreDragBetweenTwoFixedNodesCommitsAnEdgeWithRealHandlesAtBothEnds()
    {
        var graph = TwoCards();

        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.NotNull(edge.SourceHandleId);
        Assert.NotNull(edge.TargetHandleId);
        Assert.DoesNotContain("perimeter", edge.SourceHandleId);
        Assert.DoesNotContain("perimeter", edge.TargetHandleId);
    }

    [Fact]
    public void ThatEdgeHasALiveGeometryAtBothEndsRatherThanRenderingAsNothing()
    {
        var graph = TwoCards();
        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.NotNull(graph.EndpointForTests(edge, atEnd: false));
        Assert.NotNull(graph.EndpointForTests(edge, atEnd: true));
    }

    [Fact]
    public void APerimeterNodeStillRecordsNoHandleAtAll()
    {
        var graph = TwoCards();
        graph.Nodes["b"]!.EdgeAttachment = EdgeAttachment.Perimeter;

        var edge = ConnectCentreToCentre(graph);

        Assert.NotNull(edge);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void ADropOnTheBodyOfAFixedNodeIsATargetUnderCentreMode()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(450, 125);

        Assert.Equal("b", graph.ConnectionSnapTargetForTests?.Node.Id);
    }

    [Fact]
    public void ADropOnTheBodyIsNotATargetUnderPortsMode()
    {
        var graph = TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);

        // The middle of "b", far from any of its handles.
        graph.OnMouseMove(450, 125);

        Assert.Null(graph.ConnectionSnapTargetForTests);
    }

    [Fact]
    public void AFixedNodeWithNoMatchingHandleCommitsNothingRatherThanADeadEdge()
    {
        var graph = TwoCards();
        var target = graph.Nodes["b"]!;
        foreach (var handle in target.Handles.Where(h => h.Kind == HandleKind.Target).ToList())
            target.Handles.Remove(handle);

        var edge = ConnectCentreToCentre(graph);

        Assert.Null(edge);
    }
```

Add the endpoint seam in `NodeGraph.Perimeter.cs`:

```csharp
    internal (GraphPoint Point, HandleSide Side)? EndpointForTests(GraphEdge edge, bool atEnd) => EndpointFor(edge, atEnd);
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCenterConnectTests"`

Expected: `ADropOnTheBodyOfAFixedNodeIsATargetUnderCentreMode` fails with a null snap —
`FindSnapTarget`'s whole-body branch is gated on `EdgeAttachment == Perimeter`.

- [ ] **Step 3: Extend the whole-body branch to any node under a body-connect mode**

In `NodeGraph.Connection.cs`, `FindSnapTarget`, replace the perimeter-only branch:

```csharp
            // A perimeter node is a drop target across its whole box: the edge will meet its outline
            // wherever the source lies, so there is no single handle to aim for. Under a body-connect
            // mode a fixed node is one too — the user aimed at the node, not at a port — but it does
            // have handles, so it resolves to the nearest one rather than to a synthetic grip.
            bool wholeBody = node.EdgeAttachment == EdgeAttachment.Perimeter || EffectiveConnectMode(node) != GraphConnectMode.Ports;
            if (wholeBody)
            {
                if (!InsideNode(node, p) || ReferenceEquals(node, _connectionSourceNode) || _connectionSourceHandle is not { } pinned)
                    continue;

                // Either kind of start can land here: the counter-handle takes the opposite kind so
                // Normalise orients the edge, exactly as a fixed counter-handle would.
                var wanted = pinned.Kind == HandleKind.Source ? HandleKind.Target : HandleKind.Source;
                if (node.EdgeAttachment == EdgeAttachment.Perimeter)
                    return (node, PerimeterGripFor(node, wanted));

                // A fixed node records a real handle id, so resolution at render time finds one.
                // Aim at the drag point rather than the node centre: the user is pointing somewhere.
                if (NearestHandleToward(node, p, wanted) is { } nearest)
                    return (node, nearest);

                continue;
            }
```

- [ ] **Step 4: Add the nearest-handle helper**

Also in `NodeGraph.Connection.cs`:

```csharp
    /// <summary>
    /// The node's connectable handle of the wanted kind closest to a point. A body-connect drop has
    /// no port to aim for, and a synthetic perimeter grip recorded against a fixed node resolves to
    /// nothing at render time — so both ends of such a connection resolve through here instead.
    /// </summary>
    private GraphHandle? NearestHandleToward(GraphNode node, GraphPoint aim, HandleKind kind)
    {
        GraphHandle? best = null;
        float bestDistanceSquared = float.PositiveInfinity;

        foreach (var handle in node.Handles)
        {
            if (!handle.Connectable || handle.Kind != kind)
                continue;

            var centre = HandlePosition(node, handle);
            float dx = aim.X - centre.X;
            float dy = aim.Y - centre.Y;
            float distanceSquared = dx * dx + dy * dy;
            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                best = handle;
            }
        }

        return best;
    }
```

- [ ] **Step 5: Resolve the source end at commit**

In `CompleteConnection`, after the null guard and before `Normalise`:

```csharp
        // The source end has the identical hole the target end does: the grip a body press pinned is
        // synthetic, and a synthetic grip recorded against a fixed node resolves to nothing at render
        // time. Resolve it toward the peer, and abandon the connection outright if the node offers no
        // handle of the right kind — a dead edge is worse than no edge.
        if (IsSyntheticPerimeterHandle(sourceHandle) && source.EdgeAttachment == EdgeAttachment.Fixed)
        {
            if (NearestHandleToward(source, NodeCentre(snap.Value.Node), sourceHandle.Kind) is not { } resolved)
                return;

            sourceHandle = resolved;
        }
```

`sourceHandle` is captured into a local at the top of `CompleteConnection`, so this reassignment is
local to the commit and leaves the reset state alone.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCenterConnectTests"`

Expected: PASS, 13 tests.

- [ ] **Step 7: Confirm `Ports` graphs are untouched**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`

Expected: PASS. `EffectiveConnectMode` returns `Ports` for every existing test graph, so `wholeBody`
reduces to the old perimeter-only condition.

- [ ] **Step 8: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "fix(nodegraph): resolve fixed node ends of a body link"
```

---

### Task 8: Painting the centre ring

An affordance the user cannot see is one they cannot use. The ring follows the same visibility rule
the handles do, and the ports it replaces stop painting on a node that no longer starts connections
from them — except while a drag is in flight, when they are drop targets and have to be aimable.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs`

**Interfaces:**
- Consumes: `EffectiveConnectMode`, `CenterGripRadiusFor` (Task 2); `NodeCentre`; the host's `_zoom`
  field and `Tokens.Primary.Base` / `Tokens.Border` / `Tokens.SurfaceRaised`;
  `IDrawingContext.FillEllipse` / `.DrawEllipse`, both of which take a bounding box, not a centre and
  radius.
- Produces: `internal int CenterGripPaintCountForTests` on `GraphNodeHost`.

**No band painting.** `PerimeterHover` leaves the existing handle and grip painting exactly as it is:
the band is the hit region and the node's own handles are the affordance. Painting a highlighted
strip along an arbitrary shape's outline is unscoped shape work of the kind the spec's radial
approximation exists to avoid.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectAffordancePaintTests
{
    public NodeGraphConnectAffordancePaintTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNodeHost Host) Painted(GraphConnectMode mode, bool selected)
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(mode);
        var node = graph.Nodes["a"]!;
        if (selected)
            graph.SelectNodeForTests(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        return (graph, host);
    }

    [Fact]
    public void ASelectedCentreModeNodePaintsItsRingAndNotItsPorts()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: true);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AnUnhoveredUnselectedNodePaintsNothingUnderOnHoverVisibility()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: false);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
    }

    [Fact]
    public void AlwaysVisibilityPaintsTheRingWithoutSelection()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
    }

    [Fact]
    public void PortsComeBackWhileAConnectionIsInFlightBecauseTheyAreTheDropTargets()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void ASuppressedNodePaintsNoRingAndKeepsItsPorts()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var node = graph.Nodes["a"]!;
        node.Width = 16f;
        node.Height = 16f;
        graph.SelectNodeForTests(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void PerimeterHoverLeavesTheHandlePaintingAlone()
    {
        var (_, host) = Painted(GraphConnectMode.PerimeterHover, selected: true);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }
}
```

`RecordingDrawingContext` is the recorder the Win32UI suite already uses; `NodeGraphHoverTests`
drives paint assertions through `VisualTreeRenderer.Render(graph, ctx, 800, 600)` the same way, which
is preferred over calling `OnPaintForeground` directly because it lays the host out and applies the
zoom exactly as a real frame does.

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectAffordancePaintTests"`

Expected: build failure — `CenterGripPaintCountForTests` does not exist.

- [ ] **Step 3: Paint the ring**

In `GraphNodeHost.OnPaintForeground`, add the counter next to the existing two, and rework the
handle-selection block:

```csharp
        HandlePaintCountForTests = 0;
        ResizeHandlePaintCountForTests = 0;
        CenterGripPaintCountForTests = 0;
```

```csharp
        bool active = Node.Selected || ReferenceEquals(graph.HoveredNode, Node);
        bool showGrips = Node.EdgeAttachment == EdgeAttachment.Perimeter && active;
        bool showHandles = graph.Options.Nodes.HandleVisibility == GraphHandleVisibility.Always || active || graph.IsConnecting;

        // On a node that connects from its centre the ports are no longer press targets, so painting
        // them would offer an affordance that does nothing. They come back for the length of a drag,
        // when they are the drop targets and a target nobody can see is one nobody can aim for.
        bool centreMode = graph.EffectiveConnectMode(Node) == GraphConnectMode.Center;
        IReadOnlyList<GraphHandle> handles =
            centreMode && !graph.IsConnecting ? []
            : Node.EdgeAttachment == EdgeAttachment.Perimeter ? (showGrips ? graph.ActiveGrips(Node) : [])
            : Node.Handles;
```

Then, after the handle loop and before the resize-grip block:

```csharp
        if (Node.Connectable && showHandles && centreMode)
        {
            var centre = graph.NodeCentre(Node);
            float ringRadius = graph.CenterGripRadiusFor(Node) * _zoom;
            float cx = (centre.X - Node.X) * _zoom;
            float cy = (centre.Y - Node.Y) * _zoom;

            // A ring rather than a filled disc: the node's own content sits under it, and a solid
            // patch in the middle of a card would read as damage rather than as an affordance.
            bool armed = graph.HoveredConnectNode is { } hovered && ReferenceEquals(hovered, Node);
            ctx.FillEllipse(cx - ringRadius, cy - ringRadius, ringRadius * 2f, ringRadius * 2f, Tokens.SurfaceRaised);
            ctx.DrawEllipse(
                cx - ringRadius,
                cy - ringRadius,
                ringRadius * 2f,
                ringRadius * 2f,
                armed ? Tokens.Primary.Base : Tokens.Border,
                armed ? 2f : 1f
            );
            CenterGripPaintCountForTests++;
        }
```

Add the counter property next to the existing two:

```csharp
    internal int CenterGripPaintCountForTests { get; private set; }
```

`HoveredConnectNode` arrives in Task 9. Until then, add it as a stub on `NodeGraph.Hover.cs`
returning `null` so this task builds and its tests pass:

```csharp
    internal GraphNode? HoveredConnectNode { get; private set; }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectAffordancePaintTests"`

Expected: PASS, 6 tests.

- [ ] **Step 5: Confirm no pinned paint count moved**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`

Expected: PASS. Every existing graph is `Ports`, so `centreMode` is false and the handle list is
computed exactly as before.

- [ ] **Step 6: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): paint the centre connect ring"
```

---

### Task 9: The affordance highlights under the pointer

Hover already resolves overlay chrome, then a handle, then an edge, then a node. A connect
affordance is a fifth thing the pointer can be over, and without it the ring never highlights and the
band gives no feedback at all.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Hover.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs` (append)

**Interfaces:**
- Consumes: `UpdateHover(int, int)`, `ClearHover()`, `HoverChanged`, `NodeAt(float, float)` and
  `HandleAt(float, float)` (`NodeGraph.Hover.cs`); `ConnectAffordanceAt` (Task 4).
- Produces: `internal GraphNode? HoveredConnectNode` — promoted from Task 8's stub to a real value.

**Out of scope: the cursor.** `NodeGraph` has no per-region cursor machinery today — it never assigns
`Cursor` anywhere — so adding one for the affordance would be a new seam rather than a change to an
existing one. Feedback here is the repaint, and only the repaint.

- [ ] **Step 1: Write the failing test**

Append to `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs`, inside the class:

```csharp
    [Fact]
    public void HoveringTheDiscMarksTheNodeAsTheHoveredAffordance()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(150, 125);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
    }

    [Fact]
    public void HoveringTheBodyAwayFromTheDiscDoesNot()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);

        graph.UpdateHover(108, 105);

        Assert.Null(graph.HoveredConnectNode);
        Assert.Same(graph.Nodes["a"], graph.HoveredNode);
    }

    [Fact]
    public void HoveringTheBandMarksTheNodeUnderPerimeterHover()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        graph.UpdateHover(197, 125);

        Assert.Same(graph.Nodes["a"], graph.HoveredConnectNode);
    }

    [Fact]
    public void MovingOffTheNodeClearsTheAffordance()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(150, 125);

        graph.UpdateHover(700, 500);

        Assert.Null(graph.HoveredConnectNode);
    }

    [Fact]
    public void TheAffordanceChangingRaisesHoverChangedExactlyOnce()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.UpdateHover(108, 105);

        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;
        graph.UpdateHover(150, 125);
        graph.UpdateHover(151, 125);

        Assert.Equal(1, raised);
    }
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectAffordancePaintTests"`

Expected: every `HoveredConnectNode` assertion fails — Task 8 left it a stub that is always null.

- [ ] **Step 3: Resolve the affordance in the hover pass**

In `NodeGraph.Hover.cs`, replace the stub with a settable backing field and fold it into
`UpdateHover`:

```csharp
    private GraphNode? _hoveredConnectNode;

    /// <summary>
    /// The node whose connect affordance the pointer is inside, if any. Distinct from the hovered
    /// node: the pointer is over the node either way, and only the affordance changes what a press
    /// there would do.
    /// </summary>
    internal GraphNode? HoveredConnectNode => _hoveredConnectNode;

```

In `UpdateHover`, after `node` is resolved and before `changed` is computed:

```csharp
        // Resolved from the node the pointer is already over rather than by its own scan, for the
        // same reason the press path scopes it: a large node's disc under a small node stacked on it
        // must not claim the pointer.
        var connect = node is not null && overlayChild is null && handle is null && ConnectAffordanceAt(node, x, y) is not null ? node : null;
```

Extend the change test and the assignment:

```csharp
        bool changed =
            !ReferenceEquals(overlayChild, HoveredOverlayControl)
            || !ReferenceEquals(node, _hoveredNode)
            || !ReferenceEquals(edge, _hoveredEdge)
            || !ReferenceEquals(handle?.Handle, _hoveredHandle?.Handle)
            || !ReferenceEquals(connect, _hoveredConnectNode);
```

Assign `_hoveredConnectNode = connect;` alongside the other assignments in the same block, and clear
it in `ClearHover` next to `_hoveredNode`. `ClearHover`'s early-out condition must also learn about
it, or a pointer leaving the canvas while only the affordance was hovered would leave it set:

```csharp
        if (_hoveredNode is null && _hoveredEdge is null && _hoveredHandle is null && _hoveredConnectNode is null && HoveredOverlayControl is null)
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectAffordancePaintTests"`

Expected: PASS, 11 tests.

- [ ] **Step 5: Confirm hover counts elsewhere did not move**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraph"`

Expected: PASS. `ConnectAffordanceAt` returns null on every `Ports` graph, so `connect` is always
null there and the extra clause in `changed` can never fire.

- [ ] **Step 6: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "feat(nodegraph): track the hovered connect affordance"
```

---

### Task 10: The phase gate

The behaviours the spec names as the ones that matter, asserted end to end, plus the clean-run
evidence the phase exits on.

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs` (append)

**Interfaces:**
- Consumes: everything produced by Tasks 1 through 9. Adds no production code. If a test here needs
  production code to pass, that is a gap in an earlier task — fix it there, in its own commit.

- [ ] **Step 1: Write the gate tests**

Append to `tests/Darkraise.Tests/Win32UI/NodeGraphPerimeterHoverTests.cs`, inside the class:

```csharp
    [Fact]
    public void AWaypointOverANodeCentreStaysGrabbable()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        var target = graph.Nodes["b"]!;
        var edge = new GraphEdge { SourceId = source.Id, TargetId = target.Id };

        // A waypoint parked on the far node's centre, exactly where its disc is.
        edge.Waypoints.Add(new GraphPoint(450f, 125f));
        graph.Edges.Add(edge);
        graph.SelectEdgeForTests(edge);

        NodeGraphCenterConnectTests.PressAt(graph, "b", 450f, 125f);

        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ModeIsPerNodeSoOneSuppressedNodeDoesNotDisarmTheRest()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var small = graph.Nodes["b"]!;
        small.Width = 16f;
        small.Height = 16f;

        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(small));
    }

    [Fact]
    public void SwitchingModeAtRuntimeChangesWhatAPressDoesWithoutRebuildingTheGraph()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        graph.CancelActiveGestureForTests();

        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void AssigningAPresetLeavesTheModeAtItsDefaultUntilPhaseFourSetsIt()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Ports);

        graph.Options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.Ports, graph.Options.Interaction.ConnectMode);
    }
```

Waypoint state is read through the existing `CurrentModeForTests`. One seam is missing; add it next
to `SelectNodeForTests` in the selection partial:

```csharp
    internal void SelectEdgeForTests(GraphEdge edge, bool additive = false) => SelectEdge(edge, additive);
```

- [ ] **Step 2: Run the gate tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPerimeterHoverTests"`

Expected: PASS, 6 tests.

- [ ] **Step 3: Build the whole solution and confirm no new warnings**

Run: `dotnet build "Darkraise Framework.slnx"`

Expected: `0 Error(s)`, and no `CS0618` anywhere under `src/Darkraise.Win32UI` — none of the new code
may read a phase-1 forwarder. Confirm with:

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj --no-incremental -v n | grep -c CS0618`

Expected: `0`.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`

Expected: every test passes except the known load-sensitive set named in Global Constraints. Compare
against the recorded baseline of 11,692 passed / 8 failed at `aa3c5373`; the pass count should rise
by the number of tests this phase added and the failure set should be identical. Any new name in the
failure list is a regression — investigate it, do not attribute it to load without an A/B against a
stashed baseline at the same load.

- [ ] **Step 5: Shut the build servers down**

Run: `dotnet build-server shutdown`

- [ ] **Step 6: Format and commit**

```bash
csharpier format <the files you changed>
git add <the files you changed>
git commit -m "test(nodegraph): gate the connect modes phase"
```

---

## Phase exit criteria

- `Options.Interaction.ConnectMode` selects between three modes, and `Ports` — the default — behaves
  exactly as it did before this phase: no existing test was modified, and no pinned invalidation or
  paint counter moved. The one exception is Task 6: drop-target and handle resolution among
  overlapping nodes now follows host z-order rather than model list order, for every mode including
  `Ports` — see the note under "What phase 2 deliberately does not do" below.
- A centre press selects on press and arms; it connects only once the pointer leaves the
  click-tolerance rectangle, and a plain click creates no edge.
- Suppression fires on both the graph-unit and the screen-projected threshold, and a 20-unit node
  keeps a draggable margin.
- An edge created from a centre or band press between two `Fixed` nodes is live at **both** ends —
  `EndpointFor` returns a point for each — and a node with no handle of the needed kind commits
  nothing rather than a dead edge.
- Two overlapping nodes resolve the drop by z-order, not by model list position.
- A selected node stays resizable under `PerimeterHover`, Ctrl+click still toggles membership inside
  the centre disc, and a waypoint over a node centre stays grabbable.
- `dotnet build "Darkraise Framework.slnx"` reports zero errors and zero `CS0618` inside
  `Darkraise.Win32UI`.
- The full suite passes apart from the known load-sensitive failures, with the failure set unchanged
  from the `aa3c5373` baseline.

## What phase 2 deliberately does not do

- **No preset changes.** The spec's preset table assigns `ConnectMode` per preset — draw.io and UML
  to `PerimeterHover`, RScript to `Center` — but that lands in phase 4 together with the samples
  that show it and the modder adoption that consumes it. Setting it here would change four presets'
  behaviour before anything demonstrates or exercises them.
- **No content-fitting.** `Chrome`, `Padding`, `MinSize` and `LabelInFootprint` arrive in phase 3.
  The centre-disc cap reads `EffectiveWidth` / `EffectiveHeight`, so it will follow node sizes
  wherever phase 3 moves them without further change.
- **No JSON change.** `ConnectMode` is graph configuration, and `NodeGraph.Json` serialises viewport,
  nodes, edges and annotations — never the options. Schema stays at 3; the version-4 inherit rule
  lands in phase 3 with the first nullable per-node property.
- **No band painting and no cursor change.** `PerimeterHover` leaves handle painting exactly as it
  is, and `NodeGraph` gains no per-region cursor machinery; both are noted in Tasks 8 and 9 with
  their reasons.
- **No self-connections.** `IsStructurallyValid` still refuses them, so a future draw.io preset will
  refuse self-loops the real tool accepts. Out of scope, per the spec.
- **The z-order fix is not confined to the new modes.** Task 6 moves `HandleAt` and
  `FindSnapTarget` from model list order to host z-order so a stacked node's drop and press target
  matches what is visibly on top. Neither method reads `ConnectMode`, so the change reaches
  `Ports` exactly as it reaches `Center` and `PerimeterHover` — the one place `Ports` is not fully
  behaviour-frozen by this phase.
