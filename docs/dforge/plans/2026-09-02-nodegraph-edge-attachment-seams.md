# NodeGraph Edge Attachment Seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the five framework seams the modder's script canvas needs to run in `Ports` connect mode with four `Both` handles per node: a per-edge attachment override, `HandleKind.Both`, a body drop in Ports mode that lands on the port facing the source, a zoom-aware handle hit radius, and no handle painting below the detail floor.

**Architecture:** `GraphEdge` gains `SourceAttachment` / `TargetAttachment` (`EdgeAttachmentOverride`, default `Inherit`) and `AnchorsOnPerimeter` gains an `(edge, atEnd)` overload that consults the override first and falls back to the existing node-level rule (node attachment, else the configured centre-connect mode); `EndpointFor` and `AimPointFor` read the overload, the JSON document carries the two keys as optional strings. The connection state machine records which end of the edge the pinned handle stands for (`_connectionPinnedRole`) so a `Both` handle can start, end, or be the pinned end of a reconnect without flipping the edge, and every counter-kind search goes through one `Serves(handle, wanted)` predicate. `FindSnapTarget` gets a second, body pass that runs only after the handle-radius search finds nothing. `HandleAt` floors its radius in device pixels the way the waypoint grips already do, and `GraphNodeHost` gates port painting on the `IsDetailVisible` decision it already stores.

**Tech Stack:** .NET 10 (`net10.0-windows`), C# with nullable and file-scoped namespaces, Darkraise.Win32UI (`NodeGraph` partial class under `Controls/NodeGraph/`), `System.Text.Json` (`Utf8JsonWriter` / `JsonElement`), xUnit 2.9 tests with the `RecordingDrawingContext` fake, csharpier (global tool).

**Spec:** `D:\Repositories\Personal\darkraise-framework\docs\superpowers\specs\2026-09-02-win32ui-nodegraph-edge-attachment-seams-design.md` — all five changes and the whole Tests section. The consumer half lives in `darkraise-modder/docs/superpowers/specs/2026-09-02-script-canvas-edge-attachment-and-standard-card-design.md` and is out of scope here.

## Global Constraints

- Branch: `feat/nodegraph-edge-attachment-seams` off local `master` in `D:\Repositories\Personal\darkraise-framework` (`git switch -c feat/nodegraph-edge-attachment-seams master`). Do not merge or push.
- `public enum EdgeAttachmentOverride { Inherit, Fixed, Perimeter }` in namespace `Darkraise.Win32UI.Controls`, file `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachmentOverride.cs`. `GraphEdge.SourceAttachment` and `GraphEdge.TargetAttachment` are `public EdgeAttachmentOverride { get; set; }`, default `Inherit`, equality-guarded, and notify through `Owner?.OnEdgeChanged(this)` (a route change, never `OnEdgeRestyled`).
- `internal bool NodeGraph.AnchorsOnPerimeter(GraphEdge edge, bool atEnd)`: the end's override when not `Inherit` (`Fixed` → false, `Perimeter` → true, and an explicit override also beats the centre-mode clause), else the existing `AnchorsOnPerimeter(GraphNode node)` = `node.EdgeAttachment == EdgeAttachment.Perimeter || Options.Interaction.ConnectMode == GraphConnectMode.Center`. The node-level overload stays (the corridor-routing callers in `NodeGraph.CorridorRouting.cs` keep using it); the centre clause reads the CONFIGURED mode, never `EffectiveConnectMode`.
- JSON: edge keys `sourceAttachment` and `targetAttachment`, enum names as strings, written only when not `Inherit`, read with `ParseEnum(OptionalString(...), EdgeAttachmentOverride.Inherit)` so an absent key is `Inherit` and an unknown name throws `ArgumentException` naming `EdgeAttachmentOverride`. No `JsonSchemaVersion` bump (the keys are optional).
- `HandleKind.Both` is appended after `Target`. `Serves(GraphHandle handle, HandleKind wanted) => handle.Kind == HandleKind.Both || handle.Kind == wanted` is the one predicate every kind search uses (`IsStructurallyValid`, `NearestHandleToward`, `ResolveSourceHandle`/`ResolveTargetHandle` null-id fallback, `CandidatePorts`). A drag started on a `Both` handle is a Source start; the pinned end's role is `_connectionPinnedRole` (`HandleKind.Source` or `HandleKind.Target`, never `Both`), set by `BeginConnection` (from the handle's kind) and `BeginReconnect` (from which end was grabbed), and `Normalise` takes it as a parameter.
- Body drop (Ports mode) runs only after the handle-radius search returns nothing, topmost-first, over nodes that are visible, connectable, not the source node, with `EdgeAttachment == Fixed` and `EffectiveConnectMode(node) == GraphConnectMode.Ports`, whose body contains the point (`InsideNode`); it resolves to `NearestHandleToward(node, HandlePosition(_connectionSourceNode, _connectionSourceHandle), wanted)` and falls through to the node beneath when no handle serves the wanted kind. `ConnectionRadius = 20f` is unchanged.
- `internal const float NodeGraph.MinHandleHitDevicePixels = 6f` (with `[ThemeExempt("...")]`, next to `HandleHitRadius`); `HandleAt` tests against `MathF.Max(HandleHitRadius, MinHandleHitDevicePixels / Viewport.Zoom)`. `WithinHandleRadius` (the reconnect end grab) and `ConnectAffordanceLostToZoom` are unchanged.
- `GraphNodeHost.OnPaintForeground` paints no connection handles (ports or perimeter grips) while `IsDetailVisible` is false; the centre ring and resize grips are untouched; hit-testing is untouched.
- Do NOT change `GraphOptions.RScript()` (`src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphPresets.cs:102`, `ConnectMode = Center`); the modder switches presets on its side.
- Analyzer DRUI020 (hardcoded theme literal) is an **error** in `Controls/**`: numeric constants in the NodeGraph folder carry `[ThemeExempt("...")]` (`using Darkraise.Win32UI.Theming;`), exactly as `HandleHitRadius` does at `NodeGraph.EdgeRendering.cs:17-18`.
- Repo rules: file-scoped namespaces, nullable enabled, comments only where the WHY is non-obvious, English only, commit subjects `<type>(<scope>): <subject>` ≤ 50 chars imperative with NO trailer lines of any kind (no `Claude-Session`, no `Co-Authored-By`), format with the global `csharpier format .` (never `dotnet csharpier`), and run `dotnet build-server shutdown` after every build or test invocation so no compiler servers linger.

---

## Test harness

Run from `D:\Repositories\Personal\darkraise-framework`. The test project builds `Darkraise.Win32UI` itself, so a separate solution build is not needed per task; run the solution build once at the end of the plan.

```powershell
# One test class (fast, ~1-2 min including the incremental build). Always follow with the shutdown.
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeAttachmentTests"; dotnet build-server shutdown

# Several classes at once
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphReconnectTests"; dotnet build-server shutdown

# Full solution build + full suite (end of plan)
dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown

# Format before every commit
csharpier format .
```

Give each `dotnet test` invocation a 10-minute timeout in the tool call. The `ThemeManager` xUnit collection serializes the Win32UI tests; new test classes must carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in their constructor, as every neighbouring class does.

Conventions the tests rely on (all verified 2026-09-02):

- A headless graph is `new NodeGraph { Width = 800, Height = 600, IsVisualNode = true }` followed by `graph.ArrangeOverride(new Rectangle(0, 0, 800, 600))` (`Rectangle` is `Darkraise.Win32UI.Layout`). At the default viewport screen and graph coordinates coincide.
- A `GraphNode` of the default type gets two handles injected when it joins a graph with none of its own: `"in"` (`Target`, `Left`) and `"out"` (`Source`, `Right`), both at mid-height. Adding handles to `node.Handles` BEFORE `graph.Nodes.Add(node)` suppresses the injection (`NodeGraph.cs:205`), which is how a test builds a node with custom handles.
- A connection drag is `graph.BeginConnectionForTests(node, handle, screenX, screenY)`, then `graph.OnMouseMove(x, y)` (or `graph.OnMouseMoveForTests`), then `graph.OnMouseUp(MouseButton.Left, x, y)`. During the drag `graph.ConnectionSnapTargetForTests` is the `(GraphNode Node, GraphHandle Handle)?` a drop would land on, `graph.ConnectionSnapIsValidForTests` is the `IsValidConnection` verdict, and `graph.ConnectionFreeEndForTests` is the pending line's free end.
- A reconnect drag is `graph.SelectEdge(edge)`, then `graph.OnMouseDownForTests(MouseButton.Left, x, y)` on the endpoint, `graph.OnMouseMove`, `graph.OnMouseUp`.
- `graph.EndpointForTests(edge, atEnd)` returns `(GraphPoint Point, HandleSide Side)?`; `graph.PathFor(edge)` builds (and caches) the route and increments `graph.EdgeGeometryRebuildCountForTests`; `graph.ResolveSourceHandle(edge)` / `ResolveTargetHandle` are internal and visible to the test assembly (`InternalsVisibleTo("Darkraise.Tests")`), as are `HandleAt`, `HandlePosition`, `HostFor` and `GraphNodeHost`.
- `graph.SetViewport(new GraphViewport(x, y, zoom))` and the `graph.Viewport` setter clamp zoom to `[Options.Viewport.MinZoom, MaxZoom]` = `[0.25, 4]` by default; set `MinZoom` first to test below a quarter. Screen = graph × zoom + pan.
- Painting is `VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600)` (`VisualTreeRenderer` is `Darkraise.Win32UI.Graphics`); afterwards `graph.HostFor(node)!.HandlePaintCountForTests` is the number of port/grip dots the host painted in that pass, and `host.IsDetailVisible` is the stored detail decision (`GraphNodeHost.cs:45`, `height >= Options.Viewport.DetailFloor`, default floor `20f`).
- A default 100×50 card sits at zoom 1 with a 50-pixel height, comfortably above the 20-pixel detail floor; only tests that shrink a node under 20 pixels or zoom below 0.4 cross it.

---

### Task 1: Per-edge attachment override (spec change 1, model and geometry)

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachmentOverride.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs:101-103` (two properties inserted after `TargetHandleId`, before `_routing`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs:18-78` (`AnchorsOnPerimeter` overload, `EndpointFor`, `AimPointFor`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeAttachmentTests.cs` (new)

**Interfaces:**
- Consumes: `NodeGraph.OnEdgeChanged(GraphEdge)` (`NodeGraph.cs:365`, evicts the edge's route and rendered path), `AnchorsOnPerimeter(GraphNode)` (`NodeGraph.Perimeter.cs:29`), `Nodes[string]` indexer returning `GraphNode?`.
- Produces: `public enum EdgeAttachmentOverride { Inherit, Fixed, Perimeter }`; `public EdgeAttachmentOverride GraphEdge.SourceAttachment { get; set; }`; `public EdgeAttachmentOverride GraphEdge.TargetAttachment { get; set; }`; `internal bool NodeGraph.AnchorsOnPerimeter(GraphEdge edge, bool atEnd)`. Task 2 serializes the two properties; the modder plan sets them per edge (Straight edges → `Perimeter` both ends, Step edges → `Inherit`).

- [ ] **Step 1: Create the branch**

```powershell
git switch -c feat/nodegraph-edge-attachment-seams master
```

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeAttachmentTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Attachment used to be a property of the node, so two edges on one card could not anchor
/// differently. The override lets one edge meet the outline while its neighbour keeps its port.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphEdgeAttachmentTests
{
    public NodeGraphEdgeAttachmentTests() => ThemeManager.Initialize();

    private static GraphNode Card(string id, float x, float y, EdgeAttachment attachment) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 50f,
            EdgeAttachment = attachment,
        };

    /// <summary>
    /// "a" at (100,100): centre (150,125), "in" port (100,125), "out" port (200,125).
    /// "b" at (120,400): centre (170,425), "in" port (120,425), "out" port (220,425).
    /// Stacked almost vertically so an outline point and a port are far apart on both cards.
    /// </summary>
    private static NodeGraph StackedPair(
        EdgeAttachment sourceNode = EdgeAttachment.Fixed,
        EdgeAttachment targetNode = EdgeAttachment.Fixed
    )
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(Card("a", 100f, 100f, sourceNode));
        graph.Nodes.Add(Card("b", 120f, 400f, targetNode));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void BothEndsDefaultToInherit()
    {
        var edge = StackedPair().Edges["e"]!;

        Assert.Equal(EdgeAttachmentOverride.Inherit, edge.SourceAttachment);
        Assert.Equal(EdgeAttachmentOverride.Inherit, edge.TargetAttachment);
    }

    [Fact]
    public void ATargetOverrideOfPerimeterEndsOnTheOutlineOfAFixedNode()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        Assert.Equal(new GraphPoint(120f, 425f), graph.EndpointForTests(edge, atEnd: true)!.Value.Point);

        edge.TargetAttachment = EdgeAttachmentOverride.Perimeter;

        var end = graph.EndpointForTests(edge, atEnd: true)!.Value;
        // The ray from b's centre (170,425) toward a's "out" port (200,125) leaves b through its top
        // side at x = 170 + 50 * 25/300.
        Assert.Equal(400f, end.Point.Y, 2);
        Assert.Equal(172.5f, end.Point.X, 2);
        Assert.Equal(HandleSide.Top, end.Side);
    }

    [Fact]
    public void ASourceOverrideOfFixedEndsAtTheHandleOfAPerimeterNode()
    {
        var graph = StackedPair(sourceNode: EdgeAttachment.Perimeter);
        var edge = graph.Edges["e"]!;

        edge.SourceAttachment = EdgeAttachmentOverride.Fixed;

        var start = graph.EndpointForTests(edge, atEnd: false)!.Value;
        Assert.Equal(new GraphPoint(200f, 125f), start.Point);
        Assert.Equal(HandleSide.Right, start.Side);
    }

    [Fact]
    public void AnInheritedEndFollowsItsNode()
    {
        var graph = StackedPair(sourceNode: EdgeAttachment.Perimeter);
        var edge = graph.Edges["e"]!;

        var start = graph.EndpointForTests(edge, atEnd: false)!.Value;
        var end = graph.EndpointForTests(edge, atEnd: true)!.Value;

        // a is a perimeter node: its end leaves through the bottom side toward b's "in" port
        // (120,425), at x = 150 - 50 * 25/300. b is fixed: its end is the port itself.
        Assert.Equal(150f, start.Point.Y, 2);
        Assert.Equal(147.5f, start.Point.X, 2);
        Assert.Equal(HandleSide.Bottom, start.Side);
        Assert.Equal(new GraphPoint(120f, 425f), end.Point);
    }

    /// <summary>
    /// The centre-connect clause makes every Inherit end anchor on the outline; an explicit
    /// override is the consumer saying otherwise for this one edge, so it wins.
    /// </summary>
    [Fact]
    public void AnExplicitFixedOverrideBeatsTheCentreModeClause()
    {
        var graph = StackedPair();
        graph.Options.Interaction.ConnectMode = GraphConnectMode.Center;
        var edge = graph.Edges["e"]!;
        Assert.NotEqual(200f, graph.EndpointForTests(edge, atEnd: false)!.Value.Point.X);

        edge.SourceAttachment = EdgeAttachmentOverride.Fixed;

        Assert.Equal(new GraphPoint(200f, 125f), graph.EndpointForTests(edge, atEnd: false)!.Value.Point);
    }

    [Fact]
    public void ChangingAnOverrideRebuildsTheEdgePath()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.TargetAttachment = EdgeAttachmentOverride.Perimeter;
        graph.PathFor(edge);

        Assert.True(graph.EdgeGeometryRebuildCountForTests > before);
    }

    [Fact]
    public void SettingTheSameOverrideRebuildsNothing()
    {
        var graph = StackedPair();
        var edge = graph.Edges["e"]!;
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        edge.TargetAttachment = EdgeAttachmentOverride.Inherit;
        graph.PathFor(edge);

        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeAttachmentTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0246: The type or namespace name 'EdgeAttachmentOverride' could not be found` and `CS1061: 'GraphEdge' does not contain a definition for 'TargetAttachment'`.

- [ ] **Step 4: Add the enum and the two edge properties**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachmentOverride.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where one end of an edge meets its node, for that edge alone. <see cref="Inherit"/> defers to the
/// node's <see cref="EdgeAttachment"/> (and to the graph's connect mode); <see cref="Fixed"/> and
/// <see cref="Perimeter"/> mean what they mean there, so two edges on one node can anchor
/// differently — a step edge at a port, a straight edge anywhere on the outline.
/// </summary>
public enum EdgeAttachmentOverride
{
    Inherit,
    Fixed,
    Perimeter,
}
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, directly after the `TargetHandleId` property's closing brace (line 101) and before `private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;`, insert:

```csharp
    private EdgeAttachmentOverride _sourceAttachment;
    private EdgeAttachmentOverride _targetAttachment;

    /// <summary>
    /// How this edge meets its source node, overriding <see cref="GraphNode.EdgeAttachment"/> for
    /// this edge alone; <see cref="EdgeAttachmentOverride.Inherit"/> follows the node. Moves the
    /// endpoint, so it reroutes rather than restyles.
    /// </summary>
    public EdgeAttachmentOverride SourceAttachment
    {
        get => _sourceAttachment;
        set
        {
            if (_sourceAttachment == value)
                return;
            _sourceAttachment = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>How this edge meets its target node. See <see cref="SourceAttachment"/>.</summary>
    public EdgeAttachmentOverride TargetAttachment
    {
        get => _targetAttachment;
        set
        {
            if (_targetAttachment == value)
                return;
            _targetAttachment = value;
            Owner?.OnEdgeChanged(this);
        }
    }
```

- [ ] **Step 5: Add the edge-aware overload and read it from the endpoint code**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs`, directly after the existing `AnchorsOnPerimeter(GraphNode node)` member (lines 29-30, which stay exactly as they are), insert:

```csharp
    /// <summary>
    /// Whether one end of an edge meets its node's outline. The edge's own override for that end
    /// wins outright — over the node and over the centre-mode clause, so one edge can be pinned to a
    /// port on a canvas whose nodes otherwise anchor anywhere — and only an Inherit end asks the node.
    /// </summary>
    internal bool AnchorsOnPerimeter(GraphEdge edge, bool atEnd)
    {
        var node = Nodes[atEnd ? edge.TargetId : edge.SourceId];
        if (node is null)
            return false;

        return (atEnd ? edge.TargetAttachment : edge.SourceAttachment) switch
        {
            EdgeAttachmentOverride.Fixed => false,
            EdgeAttachmentOverride.Perimeter => true,
            _ => AnchorsOnPerimeter(node),
        };
    }
```

In `EndpointFor` (line 45) replace

```csharp
        if (!AnchorsOnPerimeter(node))
```

with

```csharp
        if (!AnchorsOnPerimeter(edge, atEnd))
```

In `AimPointFor` (line 70) replace

```csharp
        if (!AnchorsOnPerimeter(other))
```

with

```csharp
        if (!AnchorsOnPerimeter(edge, !atEnd))
```

(`other` is the node at the opposite end, so the opposite end's override is the one that decides whether a mixed edge aims at a handle or a centre.)

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeAttachmentTests|FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphCorridorRoutingTests"; dotnet build-server shutdown`
Expected: PASS. `NodeGraphPerimeterTests.ACentreConnectGraphAnchorsOnTheOutlineEvenWithFixedAttachment` and `CentreConnectAnchoringSurvivesAZoomThatSuppressesTheDisc` still pass because an `Inherit` end falls through to the node-level rule with its centre clause.

- [ ] **Step 7: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/EdgeAttachmentOverride.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Perimeter.cs tests/Darkraise.Tests/Win32UI/NodeGraphEdgeAttachmentTests.cs
git commit -m "feat(nodegraph): add per-edge attachment override"
```

---

### Task 2: JSON round trip for the overrides (spec change 1, document)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs:27-30` (schema doc comment), `:239-242` (`WriteEdge`), `:645-646` (`ReadEdges` initializer)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs`

**Interfaces:**
- Consumes: Task 1's `GraphEdge.SourceAttachment` / `TargetAttachment` and `EdgeAttachmentOverride`; the file's own helpers `OptionalString(JsonElement, string)` and `ParseEnum<TEnum>(string?, TEnum fallback)` (throws `ArgumentException("'{value}' is not a valid EdgeAttachmentOverride.")` on an unknown name); the test file's `TwoNodeEdgeDocument(string edgeExtra)` helper.
- Produces: edge keys `sourceAttachment` / `targetAttachment` in the version-4 document, both optional.

- [ ] **Step 1: Write the failing tests**

Add inside the `NodeGraphJsonV4Tests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs`, directly before the `TwoNodeEdgeDocument` helper:

```csharp
    [Fact]
    public void TheEdgeAttachmentOverridesRoundTrip()
    {
        var source = new NodeGraph();
        source.Nodes.Add(new GraphNode { Id = "a" });
        source.Nodes.Add(new GraphNode { Id = "b", X = 200f });
        source.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                SourceAttachment = EdgeAttachmentOverride.Perimeter,
                TargetAttachment = EdgeAttachmentOverride.Fixed,
            }
        );

        var loaded = new NodeGraph();
        loaded.LoadJson(source.ToJson());

        Assert.Equal(EdgeAttachmentOverride.Perimeter, loaded.Edges["e"]!.SourceAttachment);
        Assert.Equal(EdgeAttachmentOverride.Fixed, loaded.Edges["e"]!.TargetAttachment);
    }

    [Fact]
    public void AnInheritedAttachmentIsOmittedFromTheDocument()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 200f });
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
            }
        );

        string json = graph.ToJson();

        Assert.DoesNotContain("\"sourceAttachment\"", json);
        Assert.DoesNotContain("\"targetAttachment\"", json);
    }

    /// <summary>A document written before the keys existed carries no override, at any version.</summary>
    [Fact]
    public void AnEdgeWithoutAttachmentKeysLoadsAsInherit()
    {
        var graph = new NodeGraph();

        graph.LoadJson(TwoNodeEdgeDocument(string.Empty).Replace("\"version\": 4", "\"version\": 3"));

        Assert.Equal(EdgeAttachmentOverride.Inherit, graph.Edges["e"]!.SourceAttachment);
        Assert.Equal(EdgeAttachmentOverride.Inherit, graph.Edges["e"]!.TargetAttachment);
    }

    [Fact]
    public void AnUnknownAttachmentNameIsRefusedByType()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            new NodeGraph().LoadJson(TwoNodeEdgeDocument(", \"targetAttachment\": \"Anywhere\""))
        );

        Assert.Contains("EdgeAttachmentOverride", error.Message, StringComparison.Ordinal);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphJsonV4Tests"; dotnet build-server shutdown`
Expected: `TheEdgeAttachmentOverridesRoundTrip` FAILS (`Assert.Equal() Failure: Expected Perimeter, Actual Inherit`) and `AnUnknownAttachmentNameIsRefusedByType` FAILS (no exception thrown); the other two pass already.

- [ ] **Step 3: Write and read the two keys**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs`, inside `WriteEdge`, directly after

```csharp
        if (edge.TargetHandleId is { } targetHandle)
            writer.WriteString("targetHandle", targetHandle);
```

insert

```csharp
        if (edge.SourceAttachment != EdgeAttachmentOverride.Inherit)
            writer.WriteString("sourceAttachment", edge.SourceAttachment.ToString());
        if (edge.TargetAttachment != EdgeAttachmentOverride.Inherit)
            writer.WriteString("targetAttachment", edge.TargetAttachment.ToString());
```

Inside `ReadEdges`, in the `new GraphEdge { ... }` initializer, directly after

```csharp
                TargetHandleId = OptionalString(element, "targetHandle"),
```

insert

```csharp
                SourceAttachment = ParseEnum(OptionalString(element, "sourceAttachment"), EdgeAttachmentOverride.Inherit),
                TargetAttachment = ParseEnum(OptionalString(element, "targetAttachment"), EdgeAttachmentOverride.Inherit),
```

In the doc comment above `JsonSchemaVersion`, after the sentence ending `not a retrofit of 4.` (line 30) and before `/// </summary>`, add:

```csharp
    /// The edge keys <c>sourceAttachment</c> and <c>targetAttachment</c> are optional and read as
    /// <c>Inherit</c> when absent, so they too arrived without a bump.
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphJsonV4Tests|FullyQualifiedName~NodeGraphJsonTests|FullyQualifiedName~NodeGraphJsonV3Tests|FullyQualifiedName~NodeGraphAnnotationJsonTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Json.cs tests/Darkraise.Tests/Win32UI/NodeGraphJsonV4Tests.cs
git commit -m "feat(nodegraph): serialize attachment overrides"
```

---

### Task 3: `HandleKind.Both` (spec change 2)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/HandleKind.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs:20` (new field and helpers), `:49-52` (`BeginConnection`), `:96` (`UserHookAccepts`), `:105-108` (`ResolvePinnedHandle`), `:110-132` (`Normalise`), `:156-165` (`FindSnapTarget` whole-body branch), `:204-212` (`NearestHandleToward`), `:229-236` (`IsStructurallyValid`), `:238-253` (`CompleteConnection`), `:282-291` (`ResetConnectionState`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs:68-81` (`BeginReconnect`), `:89-112` (`CompleteReconnect`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs:196-215` (`ResolveSourceHandle`, `ResolveTargetHandle`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs:123` (`CandidatePorts` handle filter)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`, `tests/Darkraise.Tests/Win32UI/NodeGraphReconnectTests.cs`

**Interfaces:**
- Consumes: `GraphHandle.Kind` (`init`-only), `PerimeterGripFor(GraphNode, HandleKind)` (synthetic grips are always `Source` or `Target`), `CenterGripAt` / `PerimeterBandGripAt` (hand out `Source` grips), `GraphConnection(string SourceId, string? SourceHandleId, string TargetId, string? TargetHandleId)`.
- Produces: `HandleKind.Both`; `private HandleKind NodeGraph._connectionPinnedRole` (`Source`/`Target`); `private HandleKind NodeGraph.WantedCounterKind { get; }`; `private static bool NodeGraph.Serves(GraphHandle handle, HandleKind wanted)`; `private static GraphConnection NodeGraph.Normalise(GraphNode grabbed, GraphHandle grabbedHandle, HandleKind grabbedRole, GraphNode other, GraphHandle otherHandle)`. Task 4's `FindSnapTarget` uses `WantedCounterKind` and `Serves` (via `NearestHandleToward`). The modder declares one `Both` handle per side (`left`/`top`/`right`/`bottom`).

- [ ] **Step 1: Write the failing connection tests**

Add inside the `NodeGraphConnectionTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`, after `RemovingTheConnectionSourceMidGesture_CreatesNoDanglingEdge` (before the class's closing brace):

```csharp
    // ── HandleKind.Both ──

    /// <summary>A 100x50 card with one Both handle per side: n (top), e (right), s (bottom), w (left).</summary>
    private static GraphNode FourWayCard(string id, float x, float y)
    {
        var node = new GraphNode
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 50f,
        };
        foreach (var (handleId, side) in new[] { ("n", HandleSide.Top), ("e", HandleSide.Right), ("s", HandleSide.Bottom), ("w", HandleSide.Left) })
            node.Handles.Add(
                new GraphHandle
                {
                    Id = handleId,
                    Kind = HandleKind.Both,
                    Side = side,
                }
            );
        return node;
    }

    /// <summary>
    /// "a" at (100,100) and "b" at (400,100), each with four Both handles. a's are n (150,100),
    /// e (200,125), s (150,150), w (100,125); b's are n (450,100), e (500,125), s (450,150), w (400,125).
    /// </summary>
    private static NodeGraph TwoFourWayCards()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(FourWayCard("a", 100f, 100f));
        graph.Nodes.Add(FourWayCard("b", 400f, 100f));
        return graph;
    }

    private static GraphHandle HandleOf(NodeGraph graph, string nodeId, string handleId) =>
        graph.Nodes[nodeId]!.Handles.First(h => h.Id == handleId);

    [Fact]
    public void ADragFromABothHandleCanEndOnABothHandleOfAnotherNode()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Left, 400, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("e", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    /// <summary>Neither handle says which end it is, so the handle the drag began on is the source.</summary>
    [Fact]
    public void AnEdgeBetweenBothHandlesRunsInDragOrder()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["b"]!, HandleOf(graph, "b", "w"), 400, 125);
        graph.OnMouseMove(200, 125);
        graph.OnMouseUp(MouseButton.Left, 200, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("b", edge.SourceId);
        Assert.Equal("w", edge.SourceHandleId);
        Assert.Equal("a", edge.TargetId);
        Assert.Equal("e", edge.TargetHandleId);
    }

    [Fact]
    public void ABothHandleAcceptsADragStartedFromAPlainSourceHandle()
    {
        var graph = TwoNodes();
        graph.Nodes.Remove(graph.Nodes["b"]!);
        graph.Nodes.Add(FourWayCard("b", 400f, 100f));

        Connect(graph, 400, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("out", edge.SourceHandleId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    [Fact]
    public void ADragFromABothHandleStillRefusesAPlainSourceHandle()
    {
        var graph = TwoNodes();
        graph.Nodes.Remove(graph.Nodes["a"]!);
        graph.Nodes.Add(FourWayCard("a", 100f, 100f));

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // b's "out" (Source) handle at (500,125): a Both start is a source, and a source cannot end on a source.
        graph.OnMouseMove(500, 125);

        Assert.Null(graph.ConnectionSnapTargetForTests);
    }

    [Fact]
    public void AnEdgeWithNoHandleIdsResolvesToABothHandle()
    {
        var graph = TwoFourWayCards();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        var edge = graph.Edges["e"]!;

        Assert.NotNull(graph.PathFor(edge));
        Assert.Equal("n", graph.ResolveSourceHandle(edge)!.Id);
        Assert.Equal("n", graph.ResolveTargetHandle(edge)!.Id);
    }
```

- [ ] **Step 2: Write the failing reconnect test**

Add inside the `NodeGraphReconnectTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphReconnectTests.cs`, directly after the `EmptyGraph()` helper:

```csharp
    /// <summary>A 100x50 card with one Both handle per side: n (top), e (right), s (bottom), w (left).</summary>
    private static GraphNode FourWayCard(string id, float x, float y)
    {
        var node = new GraphNode
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 50f,
        };
        foreach (var (handleId, side) in new[] { ("n", HandleSide.Top), ("e", HandleSide.Right), ("s", HandleSide.Bottom), ("w", HandleSide.Left) })
            node.Handles.Add(
                new GraphHandle
                {
                    Id = handleId,
                    Kind = HandleKind.Both,
                    Side = side,
                }
            );
        return node;
    }

    /// <summary>
    /// A Both handle does not say which end of the edge it is, so a reconnect has to remember which
    /// end it pinned. Read off the handle instead, the pinned target of a Both-to-Both edge counted
    /// as a source, and dragging the SOURCE end elsewhere flipped the edge to run out of its target.
    /// </summary>
    [Fact]
    public void ReconnectingTheSourceEndOfABothToBothEdgeKeepsItsDirection()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(FourWayCard("a", 0f, 0f));
        graph.Nodes.Add(FourWayCard("b", 200f, 0f));
        graph.Nodes.Add(FourWayCard("c", 400f, 0f));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            SourceHandleId = "e",
            TargetId = "b",
            TargetHandleId = "w",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);

        // Grab the source end on a's "e" (100,25) and drop it on c's "w" (400,25).
        graph.OnMouseDownForTests(MouseButton.Left, 100, 25);
        graph.OnMouseMove(400, 25);
        graph.OnMouseUp(MouseButton.Left, 400, 25);

        Assert.Equal("c", edge.SourceId);
        Assert.Equal("w", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphReconnectTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0117: 'HandleKind' does not contain a definition for 'Both'`.

- [ ] **Step 4: Add the enum member**

Replace the body of `src/Darkraise.Win32UI/Controls/NodeGraph/HandleKind.cs` with:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Which end of a connection a handle can serve.</summary>
public enum HandleKind
{
    Source,
    Target,

    /// <summary>
    /// Either end: a drag may start here (the edge then runs out of it) or finish here. One such
    /// handle per side replaces a Source/Target pair sitting on the same point, and paints as one dot.
    /// </summary>
    Both,
}
```

- [ ] **Step 5: Record the pinned role and route every kind test through `Serves`**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`:

(a) Directly after `private bool _connectionSnapIsValid;` (line 20), insert:

```csharp
    /// <summary>
    /// Which end of the edge the pinned handle stands for. A Source or Target handle says so itself,
    /// a <see cref="HandleKind.Both"/> handle does not, and a reconnect pins whichever end the drag
    /// did not grab — so the role is fixed when the gesture starts rather than read off the handle,
    /// or reconnecting the source end of a Both-to-Both edge would flip the edge round.
    /// </summary>
    private HandleKind _connectionPinnedRole = HandleKind.Source;

    private HandleKind WantedCounterKind => _connectionPinnedRole == HandleKind.Target ? HandleKind.Source : HandleKind.Target;

    /// <summary>A Both handle stands in for either kind wherever a search wants one.</summary>
    private static bool Serves(GraphHandle handle, HandleKind wanted) => handle.Kind == HandleKind.Both || handle.Kind == wanted;
```

(b) In `BeginConnection`, directly after `_connectionSourceHandle = handle;`, insert:

```csharp
        _connectionPinnedRole = handle.Kind == HandleKind.Target ? HandleKind.Target : HandleKind.Source;
```

(c) In `UserHookAccepts`, replace the final `return` with:

```csharp
        return predicate(Normalise(_connectionSourceNode, sourceHandle, _connectionPinnedRole, candidate.Node, candidate.Handle));
```

(d) Replace `ResolvePinnedHandle` with:

```csharp
    private GraphHandle? ResolvePinnedHandle(GraphNode node, GraphHandle handle, GraphNode peer) =>
        IsSyntheticPerimeterHandle(handle) && node.EdgeAttachment == EdgeAttachment.Fixed
            ? NearestHandleToward(node, NodeCentre(peer), _connectionPinnedRole)
            : handle;
```

(e) Replace `Normalise` (signature and body; keep its two comments) with:

```csharp
    /// <summary>An edge always runs source -> target regardless of which end the drag started from.</summary>
    private static GraphConnection Normalise(
        GraphNode grabbed,
        GraphHandle grabbedHandle,
        HandleKind grabbedRole,
        GraphNode other,
        GraphHandle otherHandle
    )
    {
        var (fromNode, fromHandle, toNode, toHandle) =
            grabbedRole == HandleKind.Source
                ? (grabbed, grabbedHandle, other, otherHandle)
                : (other, otherHandle, grabbed, grabbedHandle);

        // A perimeter end has no handle to record: its grips and synthetic handles are not in the
        // node's collection, and the endpoint is recomputed from the outline on every route. Done
        // here so the validation hook, a new connection and a reconnect all see the same shape.
        return new GraphConnection(
            fromNode.Id,
            fromNode.EdgeAttachment == EdgeAttachment.Perimeter ? null : fromHandle.Id,
            toNode.Id,
            toNode.EdgeAttachment == EdgeAttachment.Perimeter ? null : toHandle.Id
        );
    }
```

(f) In `FindSnapTarget`'s whole-body branch, replace

```csharp
                if (
                    !InsideNode(node, p)
                    || ReferenceEquals(node, _connectionSourceNode)
                    || _connectionSourceHandle is not { } pinned
                )
                    continue;

                // Either kind of start can land here: the counter-handle takes the opposite kind so
                // Normalise orients the edge, exactly as a fixed counter-handle would.
                var wanted = pinned.Kind == HandleKind.Source ? HandleKind.Target : HandleKind.Source;
```

with

```csharp
                if (!InsideNode(node, p) || ReferenceEquals(node, _connectionSourceNode) || _connectionSourceHandle is null)
                    continue;

                // Either kind of start can land here: the counter-handle takes the opposite kind so
                // Normalise orients the edge, exactly as a fixed counter-handle would.
                var wanted = WantedCounterKind;
```

(g) In `NearestHandleToward`, replace `if (!handle.Connectable || handle.Kind != kind)` with:

```csharp
            if (!handle.Connectable || !Serves(handle, kind))
```

(h) In `IsStructurallyValid`, replace `return candidateHandle.Kind != _connectionSourceHandle.Kind;` with:

```csharp
        return Serves(candidateHandle, WantedCounterKind);
```

and change its summary to `/// <summary>Strict mode: an end must serve the kind opposite the pinned end's role, and never sit on the same node.</summary>`.

(i) In `CompleteConnection`, capture the role before the state is reset and pass it on: replace

```csharp
        var snap = _connectionSnap;
        ResetConnectionState();
```

with

```csharp
        var snap = _connectionSnap;
        var role = _connectionPinnedRole;
        ResetConnectionState();
```

and replace

```csharp
        var connection = Normalise(source, resolvedSource, snap.Value.Node, snap.Value.Handle);
```

with

```csharp
        var connection = Normalise(source, resolvedSource, role, snap.Value.Node, snap.Value.Handle);
```

(j) In `ResetConnectionState`, directly after `_connectionSourceHandle = null;`, insert:

```csharp
        _connectionPinnedRole = HandleKind.Source;
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs`:

(k) In `BeginReconnect`, directly after the `_connectionSourceHandle = ... ?? PerimeterGripFor(...)` statement, insert:

```csharp
        _connectionPinnedRole = atEnd ? HandleKind.Source : HandleKind.Target;
```

(l) In `CompleteReconnect`, replace

```csharp
        var snap = _connectionSnap;
        _reconnectingEdge = null;
        ResetConnectionState();
```

with

```csharp
        var snap = _connectionSnap;
        var role = _connectionPinnedRole;
        _reconnectingEdge = null;
        ResetConnectionState();
```

and replace

```csharp
        var proposed = Normalise(pinnedNode, pinnedHandle, snap.Value.Node, snap.Value.Handle);
```

with

```csharp
        var proposed = Normalise(pinnedNode, pinnedHandle, role, snap.Value.Node, snap.Value.Handle);
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`:

(m) In `ResolveSourceHandle`, replace `: node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Source);` with:

```csharp
            : node.Handles.FirstOrDefault(h => Serves(h, HandleKind.Source));
```

(n) In `ResolveTargetHandle`, replace `: node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Target);` with:

```csharp
            : node.Handles.FirstOrDefault(h => Serves(h, HandleKind.Target));
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`:

(o) In `CandidatePorts`, replace `var handle = node.Handles.FirstOrDefault(h => h.Kind == kind && h.Side == side);` with:

```csharp
            var handle = node.Handles.FirstOrDefault(h => Serves(h, kind) && h.Side == side);
```

(This is the graph's port enumeration handed to the corridor router, not the router itself; without it a four-way `Both` card offers the router no facing sides at all.)

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphReconnectTests|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphPerimeterHoverTests|FullyQualifiedName~NodeGraphCorridorRoutingTests|FullyQualifiedName~NodeGraphUnifiedRoutingConflictTests"; dotnet build-server shutdown`
Expected: PASS. Every pre-existing test drives Source/Target handles, for which `Serves` and the recorded role reduce to the old comparisons.

- [ ] **Step 7: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/HandleKind.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Reconnect.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphReconnectTests.cs
git commit -m "feat(nodegraph): add HandleKind.Both"
```

---

### Task 4: Body drop in Ports mode (spec change 3)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs` (`FindSnapTarget`, whole method, plus a new `WholeBodyTarget` helper directly after it)
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs:241-252` (`ADropOnTheBodyIsNotATargetUnderPortsMode` pins the behaviour this task removes; it is rewritten)
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphHandleVisibilityTests.cs:89-90` (stale comment)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`

**Interfaces:**
- Consumes: Task 3's `WantedCounterKind`, `Serves` (through `NearestHandleToward`), `_connectionPinnedRole`; `InsideNode(GraphNode, GraphPoint)` (`NodeGraph.Perimeter.cs:184`), `HandlePosition(GraphNode, GraphHandle)` (returns the node centre for a synthetic perimeter handle and the outline point for a compass grip), `TopmostFirst()`, `EffectiveConnectMode(GraphNode)`, `PerimeterGripFor`.
- Produces: `private bool NodeGraph.WholeBodyTarget(GraphNode node)`; the body-drop behaviour the modder's canvas relies on (drop anywhere on a card, edge enters from the side facing the source). The pending-line tint and `ConnectionSnapNode` highlighting follow the snap result unchanged.

- [ ] **Step 1: Write the failing tests**

Add inside the `NodeGraphConnectionTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`, after `AnEdgeWithNoHandleIdsResolvesToABothHandle` (before the class's closing brace); `TwoFourWayCards`, `FourWayCard` and `HandleOf` are the Task 3 helpers in the same class:

```csharp
    // ── Body drop in Ports mode ──

    [Fact]
    public void ADropOnANodeBodyUnderPortsModeSnapsToTheHandleFacingTheSource()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // Inside b, nearer its "e" (500,125) and "s" (450,150) than its "w" (400,125), and outside the
        // 20-unit snap radius of all three — so only the body can take this.
        graph.OnMouseMove(480, 140);

        var snap = graph.ConnectionSnapTargetForTests;
        Assert.NotNull(snap);
        Assert.Equal("b", snap.Value.Node.Id);
        Assert.Equal("w", snap.Value.Handle.Id);
        Assert.Equal(new GraphPoint(400f, 125f), graph.ConnectionFreeEndForTests);

        graph.OnMouseUp(MouseButton.Left, 480, 140);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("e", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("w", edge.TargetHandleId);
    }

    [Fact]
    public void APortInReachStillWinsOverTheBodyUnderIt()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // Ten units from b's "e" (500,125), inside b: the port wins even though "w" faces the source.
        graph.OnMouseMove(490, 125);

        Assert.Equal("e", graph.ConnectionSnapTargetForTests!.Value.Handle.Id);
    }

    [Fact]
    public void ADropOnTheSourceNodesOwnBodyIsRefused()
    {
        var graph = TwoFourWayCards();

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        // a's centre: 25 units from its "n" and "s", 50 from "e" and "w" — inside a, near no port.
        graph.OnMouseMove(150, 125);

        Assert.Null(graph.ConnectionSnapTargetForTests);

        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ABodyDropHonoursIsValidConnection()
    {
        var graph = TwoFourWayCards();
        GraphConnection? seen = null;
        graph.Options.Interaction.IsValidConnection = c =>
        {
            seen = c;
            return false;
        };

        graph.BeginConnectionForTests(graph.Nodes["a"]!, HandleOf(graph, "a", "e"), 200, 125);
        graph.OnMouseMove(480, 140);

        Assert.Equal(new GraphConnection("a", "e", "b", "w"), seen);
        Assert.NotNull(graph.ConnectionSnapTargetForTests);
        Assert.False(graph.ConnectionSnapIsValidForTests);

        graph.OnMouseUp(MouseButton.Left, 480, 140);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ABodyDropOnADefaultCardLandsOnItsInPort()
    {
        var graph = TwoNodes();

        // The middle of b, 50 units from either of its ports.
        Connect(graph, 450, 125);

        var edge = Assert.Single(graph.Edges);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in", edge.TargetHandleId);
    }
```

In `tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs`, replace the whole `ADropOnTheBodyIsNotATargetUnderPortsMode` test (lines 241-252) with:

```csharp
    /// <summary>
    /// Ports mode used to take a drop only within reach of a port. A body drop now resolves to the
    /// port facing the pinned end, so the contrast with Center mode is WHICH handle the drop names,
    /// not whether the body is a target.
    /// </summary>
    [Fact]
    public void ADropOnTheBodyUnderPortsModeSnapsToThePortFacingTheSource()
    {
        var graph = TwoCards(GraphConnectMode.Ports);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 200, 125);

        // The middle of "b", 50 units from either of its ports — past the snap radius.
        graph.OnMouseMove(450, 125);

        var snap = graph.ConnectionSnapTargetForTests;
        Assert.NotNull(snap);
        Assert.Equal("b", snap.Value.Node.Id);
        Assert.Equal("in", snap.Value.Handle.Id);
    }
```

In `tests/Darkraise.Tests/Win32UI/NodeGraphHandleVisibilityTests.cs`, replace the two comment lines

```csharp
        // Onto b's left port. Under Ports mode a drop resolves to a HANDLE, not to the body, so the
        // node centre is not a drop target here.
```

with

```csharp
        // Onto b's left port.
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphCenterConnectTests"; dotnet build-server shutdown`
Expected: `ADropOnANodeBodyUnderPortsModeSnapsToTheHandleFacingTheSource`, `ABodyDropHonoursIsValidConnection`, `ABodyDropOnADefaultCardLandsOnItsInPort` and `ADropOnTheBodyUnderPortsModeSnapsToThePortFacingTheSource` FAIL (`Assert.NotNull() Failure` / `Assert.Single() Failure: The collection was empty`); `APortInReachStillWinsOverTheBodyUnderIt` and `ADropOnTheSourceNodesOwnBodyIsRefused` pass already.

- [ ] **Step 3: Add the body pass to `FindSnapTarget`**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`, replace the whole `FindSnapTarget` method (summary included) with the following, and add `WholeBodyTarget` directly after it:

```csharp
    /// <summary>
    /// The nearest valid counter-handle within the connection radius. Failing that, under
    /// <see cref="GraphConnectMode.Ports"/>, the node under the pointer takes the drop on the handle
    /// facing the pinned end: a user releasing in the middle of a card is pointing at the card, and
    /// the edge should enter it from the side it arrives on rather than the side nearest the pointer.
    /// </summary>
    private (GraphNode Node, GraphHandle Handle)? FindSnapTarget(GraphPoint p)
    {
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return null;

        var wanted = WantedCounterKind;
        (GraphNode Node, GraphHandle Handle)? best = null;
        float bestDistanceSquared = ConnectionRadius * ConnectionRadius;

        // Topmost-first. A whole-body drop target makes stacking visible in a way four small handles
        // never did: two overlapping nodes both contain the point, and the one the user sees on top
        // has to be the one that takes the drop.
        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.Connectable)
                continue;

            // A perimeter node is a drop target across its whole box: the edge will meet its outline
            // wherever the source lies, so there is no single handle to aim for. Under a body-connect
            // mode a fixed node is one too — the user aimed at the node, not at a port — but it does
            // have handles, so it resolves to the nearest one rather than to a synthetic grip.
            if (WholeBodyTarget(node))
            {
                if (!InsideNode(node, p) || ReferenceEquals(node, _connectionSourceNode))
                    continue;

                // Either kind of start can land here: the counter-handle takes the opposite kind so
                // Normalise orients the edge, exactly as a fixed counter-handle would.
                if (node.EdgeAttachment == EdgeAttachment.Perimeter)
                    return (node, PerimeterGripFor(node, wanted));

                // A fixed node records a real handle id, so resolution at render time finds one.
                // Aim at the drag point rather than the node centre: the user is pointing somewhere.
                if (NearestHandleToward(node, p, wanted) is { } nearest)
                    return (node, nearest);

                continue;
            }

            foreach (var handle in node.Handles)
            {
                if (!handle.Connectable || !IsStructurallyValid(node, handle))
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                float distanceSquared = dx * dx + dy * dy;
                // Strictly nearer, not merely as near: iteration is topmost-first, so keeping the
                // first of two equidistant handles keeps the one painted on top.
                if (distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    best = (node, handle);
                }
            }
        }

        if (best is not null)
            return best;

        // No port in reach. A Ports-mode body still takes the drop, on the handle nearest the PINNED
        // end rather than the pointer, so the edge enters the side facing where it came from.
        // Topmost-first again, for the reason above; a node with no handle of the wanted kind lets
        // the drop fall through to whatever lies under it, as the whole-body branch does.
        var origin = HandlePosition(_connectionSourceNode, _connectionSourceHandle);
        foreach (var node in TopmostFirst())
        {
            if (!node.Visible || !node.Connectable || WholeBodyTarget(node))
                continue;
            if (ReferenceEquals(node, _connectionSourceNode) || !InsideNode(node, p))
                continue;
            if (NearestHandleToward(node, origin, wanted) is { } facing)
                return (node, facing);
        }

        return null;
    }

    private bool WholeBodyTarget(GraphNode node) =>
        node.EdgeAttachment == EdgeAttachment.Perimeter || EffectiveConnectMode(node) != GraphConnectMode.Ports;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphReconnectTests|FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphHandleVisibilityTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests|FullyQualifiedName~NodeGraphConnectZOrderTests"; dotnet build-server shutdown`
Expected: PASS. `NodeGraphConnectionTests.ReleasingBeyondTheRadiusCreatesNothing` still passes because its release point (300,125) lies between the cards, on no body.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphCenterConnectTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphHandleVisibilityTests.cs
git commit -m "feat(nodegraph): take body drops in Ports mode"
```

---

### Task 5: Zoom-aware handle hit radius (spec change 4)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs:17-18` (new constant after `HandleHitRadius`) and `:911-939` (`HandleAt`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs`

**Interfaces:**
- Consumes: `HandleHitRadius = 6f` (graph units), `Viewport.Zoom`, `ScreenToGraph(float, float)` (`NodeGraph.Viewport.cs:29`), `GraphViewportOptions.MinZoom` (setter validates against `MaxZoom`).
- Produces: `internal const float NodeGraph.MinHandleHitDevicePixels = 6f`. `WithinHandleRadius` (`NodeGraph.Reconnect.cs:55`) keeps the plain graph-unit radius by design.

- [ ] **Step 1: Write the failing test**

Add inside the `NodeGraphHandleTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs`, directly after `TheHitRadiusStaysConstantInGraphUnitsWhenZoomed`:

```csharp
    /// <summary>
    /// Six graph units at a tenth zoom is well under a pixel, so ports vanished as press targets
    /// exactly when the canvas was zoomed out enough to need them; the radius floors at six device
    /// pixels, the same shape the waypoint grips already use.
    /// </summary>
    [Fact]
    public void ZoomedFarOutAPortIsStillFoundWithinSixDevicePixels()
    {
        var graph = OneNode();
        graph.Options.Viewport.MinZoom = 0.1f;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.1f));

        // The right handle (200,125) sits at screen (20, 12.5); five device pixels is fifty graph
        // units, seven is seventy.
        Assert.NotNull(graph.HandleAt(25f, 12.5f));
        Assert.Null(graph.HandleAt(27f, 12.5f));
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHandleTests"; dotnet build-server shutdown`
Expected: `ZoomedFarOutAPortIsStillFoundWithinSixDevicePixels` FAILS on the first assertion (`Assert.NotNull() Failure`): fifty graph units is far outside the six-unit radius.

- [ ] **Step 3: Floor the radius in device pixels**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`, directly after

```csharp
    [ThemeExempt("edge-geometry constant, not themed UI chrome — deliberately larger than the visual radius")]
    internal const float HandleHitRadius = 6f;
```

insert

```csharp
    [ThemeExempt("edge-geometry constant, not themed UI chrome — the least a handle's hit disc spans on screen, in device pixels")]
    internal const float MinHandleHitDevicePixels = 6f;
```

Replace the whole `HandleAt` method with:

```csharp
    /// <summary>The connectable handle within the press radius of a screen point, or null.</summary>
    internal (GraphNode Node, GraphHandle Handle)? HandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        // Graph units at rest, device pixels once zoomed out: six graph units at a tenth zoom is
        // under a pixel, the same trap the waypoint grips divide their way out of.
        float hit = MathF.Max(HandleHitRadius, MinHandleHitDevicePixels / Viewport.Zoom);
        float hitSquared = hit * hit;

        // Topmost-first, so a handle on a node stacked over another wins the point the way it wins
        // the pixel. Returns on the first hit within radius — nothing else is compared against it.
        foreach (var node in TopmostFirst())
        {
            // Under Center, GraphNodeHost paints no ports for this node, so none may be a press
            // target either. They stay live drop targets during a drag through FindSnapTarget,
            // which resolves independently of this method.
            if (!node.Visible || !node.Connectable || EffectiveConnectMode(node) == GraphConnectMode.Center)
                continue;

            foreach (var handle in node.EdgeAttachment == EdgeAttachment.Perimeter ? ActiveGrips(node) : node.Handles)
            {
                if (!handle.Connectable)
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= hitSquared)
                    return (node, handle);
            }
        }

        return null;
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHandleTests|FullyQualifiedName~NodeGraphHoverTests|FullyQualifiedName~NodeGraphCenterConnectTests|FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphResizeTests"; dotnet build-server shutdown`
Expected: PASS. `TheHitRadiusIsSixGraphUnits` (zoom 1: `max(6, 6)`) and `TheHitRadiusStaysConstantInGraphUnitsWhenZoomed` (zoom 2: `max(6, 3)`) are unchanged because the floor only bites below zoom 1.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs
git commit -m "feat(nodegraph): floor handle hit radius by zoom"
```

---

### Task 6: No handles below the detail floor (spec change 5)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs:226-238` (the handle-painting gate in `OnPaintForeground`)
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs:109-123` (`ASuppressedNodePaintsNoRingAndKeepsItsPorts` renders a 16-pixel-tall node and expects ports; it now turns the floor off, because its subject is the affordance fallback, not the floor)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphDetailFloorTests.cs`

**Interfaces:**
- Consumes: `GraphNodeHost.IsDetailVisible` (already stored by `SyncBounds` at `GraphNodeHost.cs:133`: `DetailFloor <= 0 || height >= DetailFloor`), `GraphNodeHost.HandlePaintCountForTests` (exists, `GraphNodeHost.cs:22`), `GraphViewportOptions.DetailFloor` (a change re-syncs every host: `NodeGraph.Options.cs:92-95`), `graph.RegisterNodeType(string, Func<GraphNode, Control>)`.
- Produces: a host below the floor paints no port or grip dots in any connect mode; consumers painting icon-only below the floor get a clean silhouette.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Tests/Win32UI/NodeGraphDetailFloorTests.cs`, add `using Darkraise.Win32UI.Graphics;` to the usings (between `Controls` and `Layout`), then add inside the class, directly after `TheFloorRefusesANegativeOrNonFiniteHeight`:

```csharp
    /// <summary>
    /// The Graph helper's "card" type registers no default handles, so the port is added by hand
    /// before the node joins the graph. Ports mode with Always visibility: the one combination in
    /// which the aiming floor never hides a port, so only the detail floor can.
    /// </summary>
    private static (NodeGraph Graph, GraphNodeHost Host) GraphWithPort(float zoom, float detailFloor = 20f)
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.RegisterNodeType("card", _ => new DetailSpy());
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        graph.Options.Viewport.DetailFloor = detailFloor;
        graph.Viewport = new GraphViewport(0f, 0f, zoom);
        var node = new GraphNode
        {
            Id = "n",
            Type = "card",
            X = 40f,
            Y = 40f,
            Width = 146f,
            Height = CardHeight,
        };
        node.Handles.Add(new GraphHandle { Id = "out", Kind = HandleKind.Source, Side = HandleSide.Right });
        graph.Nodes.Add(node);
        return (graph, graph.HostFor(node)!);
    }

    [Fact]
    public void AHostBelowTheFloorPaintsNoHandles()
    {
        var (graph, host) = GraphWithPort(zoom: 0.25f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.False(host.IsDetailVisible);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AHostAboveTheFloorPaintsItsHandles()
    {
        var (graph, host) = GraphWithPort(zoom: 1f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(host.IsDetailVisible);
        Assert.Equal(1, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AZeroFloorKeepsTheHandlesAtEveryZoom()
    {
        var (graph, host) = GraphWithPort(zoom: 0.25f, detailFloor: 0f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.HandlePaintCountForTests);
    }
```

In `tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs`, in `ASuppressedNodePaintsNoRingAndKeepsItsPorts`, replace

```csharp
        var node = graph.Nodes["a"]!;
        node.Width = 16f;
        node.Height = 16f;
```

with

```csharp
        var node = graph.Nodes["a"]!;
        // A 16-pixel card is under the 20-pixel detail floor, which hides ports for its own reason;
        // this test is about the aiming floor, so the detail floor is switched off.
        graph.Options.Viewport.DetailFloor = 0f;
        node.Width = 16f;
        node.Height = 16f;
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphDetailFloorTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests"; dotnet build-server shutdown`
Expected: `AHostBelowTheFloorPaintsNoHandles` FAILS (`Assert.Equal() Failure: Expected 0, Actual 1`); the other new tests and the amended affordance test pass already.

- [ ] **Step 3: Gate port painting on the stored detail decision**

In `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`, in `OnPaintForeground`, replace

```csharp
        if (Node.Connectable && showHandles && !belowAimingFloor)
            foreach (var handle in handles)
```

with

```csharp
        // Below the detail floor the card is its outline and nothing else. Four dots on a ten-pixel
        // box are noise, and unlike the aiming floor above this one is reached under Ports mode too,
        // where ConnectAffordanceLostToZoom is always false. Hit-testing keeps the ports, as it does
        // below the aiming floor.
        if (Node.Connectable && showHandles && !belowAimingFloor && IsDetailVisible)
            foreach (var handle in handles)
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphDetailFloorTests|FullyQualifiedName~NodeGraphConnectAffordancePaintTests|FullyQualifiedName~NodeGraphHandleTests|FullyQualifiedName~NodeGraphHandleVisibilityTests|FullyQualifiedName~NodeGraphPerimeterTests|FullyQualifiedName~NodeGraphHostTests|FullyQualifiedName~NodeGraphScaleTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs tests/Darkraise.Tests/Win32UI/NodeGraphDetailFloorTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphConnectAffordancePaintTests.cs
git commit -m "feat(nodegraph): hide ports below the detail floor"
```

---

### Task 7: Whole-solution build and full suite

**Files:**
- No source changes expected. Test: the whole `tests/Darkraise.Tests` project.

**Interfaces:**
- Consumes: Tasks 1-6.
- Produces: a green framework suite on `feat/nodegraph-edge-attachment-seams`, the gate the modder's edge-attachment branch builds on.

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown`
Expected: `0 Error(s)`. A DRUI020 error here means a numeric literal landed in a flagged position — move it to a `[ThemeExempt]` constant in the NodeGraph folder rather than suppressing the rule. A CS8524/CS8509 warning-as-error on a `switch` over `HandleKind` means a switch elsewhere does not cover `Both`; add the arm rather than a discard.

- [ ] **Step 2: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown`
Expected: every test passes. If a test outside the classes named in Tasks 1-6 fails, it is one of three things: it renders a node under 20 screen pixels and counts handle dots (set `graph.Options.Viewport.DetailFloor = 0f` in that test, as Task 6 did, when its subject is not the floor); it asserts a null snap target for a release on a node body under Ports mode (the behaviour Task 4 replaced — rewrite the expectation to the facing handle); or it compares `HandleKind` by inequality where `Serves` belongs. Read the assertion, decide which, and fix it in the same commit as the reason.

- [ ] **Step 3: Confirm nothing is left running and report**

Run: `Get-Process -Name dotnet,VBCSCompiler,MSBuild -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime`
Expected: no processes started by this session remain (the shutdown calls above end the compiler servers; kill by PID only what you started). Then report the branch name and the six commits; do not merge or push.

---

## Self-review

**Spec coverage.** Change 1: enum, two properties with `OnEdgeChanged`, `AnchorsOnPerimeter(edge, atEnd)` with the centre clause kept, `EndpointFor` and `AimPointFor` reading it → Task 1; JSON keys omitted when Inherit, older documents load as Inherit, `NodeGraphJsonV4Tests` round trip → Task 2; `FindSnapTarget`'s whole-body test is left on the node rule (a fresh drag has no edge to carry an override — see the coordinator report). Change 2: `Both` valid start and end, `Normalise` drag order, `FindSnapTarget`/`NearestHandleToward` accept Both, host paints one dot per handle unchanged → Task 3 (plus the pinned-role fix a reconnect needs). Change 3: body pass after the handle search, `InsideNode`, not the source node, effective Ports, nearest to the source handle position, topmost-first → Task 4. Change 4: `MinHandleHitDevicePixels = 6f`, `MathF.Max` in `HandleAt`, `ConnectAffordanceLostToZoom` untouched → Task 5. Change 5: host paints no handles while `IsDetailVisible` is false, hit-testing unchanged → Task 6. Tests: `NodeGraphEdgeAttachmentTests` (Perimeter override on a Fixed node, Fixed override on a Perimeter node, Inherit follows the node, rebuild count) → Task 1; JSON round trip → Task 2; `NodeGraphDetailFloorTests` with `HandlePaintCountForTests`, Ports mode, `Always` → Task 6; `NodeGraphConnectionTests` (Both-to-Both drag, body drop snaps to the facing handle, own body refused, body drop honours `IsValidConnection`) → Tasks 3 and 4; `NodeGraphHandleTests` (port found at zoom 0.1 within 6 device pixels) → Task 5; existing perimeter, centre-connect, reconnect and JSON suites → run in each task's Step "verify they pass" and in Task 7, with the one centre-connect test that pinned the old Ports body behaviour rewritten in Task 4.

**Placeholder scan.** No "TBD", "similar to", or "add handling" steps; every code step carries the code, and the two helper methods shared between test classes (`FourWayCard`) are written out in both files.

**Type consistency.** `EdgeAttachmentOverride` (Task 1) is the type Task 2 serializes. `Serves`, `WantedCounterKind`, `_connectionPinnedRole` and the five-parameter `Normalise` are defined in Task 3 and consumed by Task 3's reconnect edits and Task 4's `FindSnapTarget`; `WholeBodyTarget` is defined and used in Task 4 only. `MinHandleHitDevicePixels` is defined and used in Task 5 only. Test helpers `StackedPair`/`Card` live in `NodeGraphEdgeAttachmentTests`; `TwoFourWayCards`/`FourWayCard`/`HandleOf` in `NodeGraphConnectionTests` (Task 3, reused by Task 4); `FourWayCard` again in `NodeGraphReconnectTests`; `GraphWithPort` in `NodeGraphDetailFloorTests`.
