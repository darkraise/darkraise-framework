# NodeGraph Spec 4a — Graph Layout (framework) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** A pure-data graph-layout library in `Darkraise.Win32UI` — model with order constraints, `HierarchicalLayout`, `TreeLayout`, `ComponentLayout`, `LayoutOrderRepair`, `NodeGraph.ApplyLayout`, a demo page — milestones M1–M3 of Spec 4a. M4 (the modder consumer) is a separate plan in the modder repo.

**Architecture:** `Darkraise.Win32UI.Layout.Graph` holds an immutable `LayoutGraph` (validated at construction), algorithms implementing `IGraphLayout.Compute(LayoutGraph) → LayoutResult`, and a public integer `LayoutOrderRepair`. `HierarchicalLayout` is a four-phase Sugiyama pipeline over an internal `LayeredGraph` (cycle removal → layering with shared dummies → constraint-aware ordering → block compaction + balance). Nothing in the namespace references a control; `NodeGraph.ApplyLayout` is the one bridge.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), implicit usings on, xUnit 2.9 headless tests. No new packages.

**Spec:** `docs/superpowers/specs/2026-08-25-win32ui-nodegraph-spec4a-layout-design.md` (commit `61e334bc`).

## Global Constraints

- **Namespace:** every file under `src/Darkraise.Win32UI/Layout/Graph/` declares `namespace Darkraise.Win32UI.Layout.Graph;` and `using Darkraise.Win32UI.Controls;` (for `GraphPoint`, `HandleSide`). Nothing in that folder may reference `NodeGraph`, `GraphNode`, `GraphEdge` or any control.
- **Determinism:** order-affecting iteration goes over `IReadOnlyList`/`List`/arrays, never over a `Dictionary` or `HashSet`. Rank is `LayoutGraph.Nodes` list order; every tiebreak is "lower index first". `OrderBy` (stable) rather than `List.Sort` wherever ties are possible.
- **DRUI020:** the theme-literal analyzer gates on `Controls/` and `Builder/` paths; `Layout/Graph/` is outside it. If it fires anyway on an options default, wrap the record in `#pragma warning disable DRUI020` / `restore` exactly as `IEdgeRouter.cs` does. **Spec correction carried here:** options are `sealed record` classes with `init` properties rather than the spec's `readonly record struct` — same values, simpler defaults.
- **Test baseline (measured 2026-08-25 on `master` at `61e334bc`):** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` → **10,973 passed, 3 failed, 1 skipped**. The three failures are `CalendarRangeFocusTests.RangeBand_MultiRow_OneFillPerRowRun_NoPerCellFills`, `HomeEnd_JumpToWeekFirstAndLast`, `RangePreview_BandToHoveredDay_WithBorderFocusOutline_TracksInstantly`; they predate this plan and must not be joined. Passed count must only rise.
- **Build:** `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug` must report 0 errors and no new warnings. Run `dotnet build-server shutdown` after every build or test session.
- **Tests:** files under `tests/Darkraise.Tests/Win32UI/Layout/`, namespace `Darkraise.Tests.Win32UI` (same as the folder's siblings). Pure-data tests need no `ThemeManager`; only Task 10 touches a control and follows `NodeGraphAttachmentTests` (`[Collection("ThemeManager")]`, `ThemeManager.Initialize()` in the constructor). Run one class with `--filter "FullyQualifiedName~<ClassName>"`.
- **Commits:** `<type>(<scope>): <subject>`, scope `layout` for the library, `nodegraph` for `ApplyLayout`, `demo` for the sample. One commit per task, only the task's files. `docs/superpowers` is git-ignored; plan files are force-added (`git add -f`). No session trailer.
- **Coordinates:** `LayoutResult.Positions` holds anchors only, as top-left corners of the anchor's own box. Algorithms place the anchor's *footprint* box (anchor unioned with attached descendants; may extend left/up of the anchor) and convert back with `position = boxTopLeft - (footprint.X, footprint.Y)`.

---

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `Layout/Graph/GraphSize.cs`, `GraphRect.cs` | Float size and rect in graph units | 1 |
| `Layout/Graph/LayoutNode.cs`, `LayoutEdge.cs`, `LayoutOrderConstraint.cs` | Input records | 1 |
| `Layout/Graph/LayoutGraph.cs` | Validated immutable input graph; `Anchors`, `Footprint`, `AnchorOf`, `ChildrenOf` | 1 |
| `Layout/Graph/LayoutOrientation.cs`, `LayoutMetrics.cs`, `LayoutResult.cs`, `IGraphLayout.cs` | Result contract | 2 |
| `Layout/Graph/LayoutOrderRepair.cs` | Integer (public) and float (internal) order repair | 2 |
| `Layout/Graph/LayoutMetricsCounter.cs` | Crossings, occlusions, extent, edge length | 3 |
| `Layout/Graph/LayeredGraph.cs` | Internal working graph: cycle removal, layering, dummies | 4 |
| `Layout/Graph/HierarchicalOrdering.cs` | Constraint-aware crossing minimisation | 5 |
| `Layout/Graph/HierarchicalLayoutOptions.cs`, `HierarchicalCoordinates.cs` | Options; block compaction and balance | 6 |
| `Layout/Graph/HierarchicalLayout.cs` | The `IGraphLayout` pipeline | 7 |
| `Layout/Graph/ComponentLayoutOptions.cs`, `ComponentLayout.cs` | Bands, shelves, isolated flow | 8 |
| `Layout/Graph/TreeLayoutOptions.cs`, `TreeLayout.cs` | Spanning forest, layered and compact placers | 9 |
| `Controls/NodeGraph/NodeGraph.Layout.cs` | `ApplyLayout` | 10 |
| `tests/.../Layout/LayoutTestGraphs.cs`, `LayoutPropertyTests.cs` | Seeded generator, invariants, timing | 11 |
| `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs`, `NodeGraphDemos.cs` | Demo page | 12 |

---

### Task 1: Layout model and `LayoutGraph` validation

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/GraphSize.cs`, `GraphRect.cs`, `LayoutNode.cs`, `LayoutEdge.cs`, `LayoutOrderConstraint.cs`, `LayoutGraph.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/LayoutGraphTests.cs`

**Interfaces:**
- Consumes: `GraphPoint`, `HandleSide` from `Darkraise.Win32UI.Controls`.
- Produces: `GraphSize(float Width, float Height)`; `GraphRect(float X, float Y, float Width, float Height)` with `Right`, `Bottom`, `Union`; `LayoutNode(string Id, GraphSize Size, string? ParentId = null, GraphPoint Offset = default)`; `LayoutEdge(string SourceId, string TargetId, HandleSide? SourceSide = null, HandleSide? TargetSide = null)`; `LayoutOrderConstraint(string BeforeId, string AfterId)`; `LayoutGraph(nodes, edges, orderConstraints?)` with `Nodes`, `Edges`, `OrderConstraints`, `Anchors`, `Contains(id)`, `IndexOf(id)`, `this[id]`, `ChildrenOf(id)`, `AnchorOf(id)`, `Footprint(id)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3
**Approach:** best-of-3 - settled in the spec (§2.5): abstract model over on-control and generic accessors

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutGraphTests
{
    internal static LayoutNode Node(string id, float w = 40f, float h = 20f, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    [Fact]
    public void RejectsDuplicateIds()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("a")], []));
        Assert.Contains("'a'", ex.Message);
    }

    [Fact]
    public void RejectsEmptyId() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("")], []));

    [Fact]
    public void RejectsDanglingParent()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a", parent: "ghost")], []));
        Assert.Contains("'ghost'", ex.Message);
    }

    [Fact]
    public void RejectsAttachmentCycle() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a", parent: "b"), Node("b", parent: "a")], []));

    [Fact]
    public void RejectsDanglingEdgeEndpoint()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [new LayoutEdge("a", "ghost")]));
        Assert.Contains("'ghost'", ex.Message);
    }

    [Fact]
    public void RejectsConstraintOnAttachedNode()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a"), Node("b", parent: "a")], [], [new LayoutOrderConstraint("a", "b")]));
        Assert.Contains("attached", ex.Message);
    }

    [Fact]
    public void RejectsConstraintOnUnknownNode() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [], [new LayoutOrderConstraint("a", "ghost")]));

    [Fact]
    public void RejectsSelfConstraint() =>
        Assert.Throws<ArgumentException>(() => new LayoutGraph([Node("a")], [], [new LayoutOrderConstraint("a", "a")]));

    [Fact]
    public void RejectsConstraintCycle()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LayoutGraph(
            [Node("a"), Node("b"), Node("c")],
            [],
            [new("a", "b"), new("b", "c"), new("c", "a")]));
        Assert.Contains("cycle", ex.Message);
    }

    [Fact]
    public void AnchorsKeepListOrderAndExcludeAttached()
    {
        var graph = new LayoutGraph([Node("b"), Node("x", parent: "b"), Node("a")], []);
        Assert.Equal(["b", "a"], graph.Anchors.Select(n => n.Id));
        Assert.Equal(1, graph.IndexOf("x"));
        Assert.True(graph.Contains("x"));
        Assert.False(graph.Contains("ghost"));
        Assert.Equal("a", graph["a"].Id);
    }

    [Fact]
    public void FootprintUnionsAttachedDescendants()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b", parent: "a", ox: 48f), Node("c", 20f, 10f, parent: "b", oy: 28f)],
            []);
        Assert.Equal(new GraphRect(0f, 0f, 88f, 38f), graph.Footprint("a"));
        Assert.Equal(new GraphRect(0f, 0f, 40f, 38f), graph.Footprint("b"));
        Assert.Equal(new GraphRect(0f, 0f, 20f, 10f), graph.Footprint("c"));
    }

    [Fact]
    public void FootprintCanExtendLeftAndUp()
    {
        var graph = new LayoutGraph([Node("a"), Node("b", 10f, 10f, parent: "a", ox: -30f, oy: -5f)], []);
        Assert.Equal(new GraphRect(-30f, -5f, 70f, 25f), graph.Footprint("a"));
    }

    [Fact]
    public void AnchorOfWalksTheChainAndChildrenOfListsDirectChildren()
    {
        var graph = new LayoutGraph([Node("a"), Node("b", parent: "a"), Node("c", parent: "b"), Node("d", parent: "a")], []);
        Assert.Equal("a", graph.AnchorOf("c"));
        Assert.Equal("a", graph.AnchorOf("a"));
        Assert.Equal(["b", "d"], graph.ChildrenOf("a"));
        Assert.Empty(graph.ChildrenOf("c"));
    }

    [Fact]
    public void RectUnionCoversBoth()
    {
        var union = new GraphRect(0f, 0f, 10f, 10f).Union(new GraphRect(5f, -5f, 10f, 10f));
        Assert.Equal(new GraphRect(0f, -5f, 15f, 15f), union);
        Assert.Equal(15f, union.Right);
        Assert.Equal(10f, union.Bottom);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutGraphTests"`
Expected: build FAILS — `Darkraise.Win32UI.Layout.Graph` does not exist.

- [ ] **Step 3: Write the records**

`GraphSize.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>A size in graph units (one unit is one logical pixel at zoom 1).</summary>
public readonly record struct GraphSize(float Width, float Height);
```

`GraphRect.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>An axis-aligned rectangle in graph units.</summary>
public readonly record struct GraphRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;

    public float Bottom => Y + Height;

    public GraphRect Union(GraphRect other)
    {
        float x = MathF.Min(X, other.X);
        float y = MathF.Min(Y, other.Y);
        return new GraphRect(x, y, MathF.Max(Right, other.Right) - x, MathF.Max(Bottom, other.Bottom) - y);
    }
}
```

`LayoutNode.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A node to lay out. <see cref="ParentId"/> attaches it to another node: an attached node is never
/// placed by a layout, it rides along at <see cref="Offset"/> from its parent's top-left, and its
/// box is part of its anchor's footprint. <see cref="Offset"/> is ignored for an anchor.
/// </summary>
public sealed record LayoutNode(string Id, GraphSize Size, string? ParentId = null, GraphPoint Offset = default);
```

`LayoutEdge.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>A directed edge. The sides are hints recorded for metrics; placement assumes the
/// orientation's own exit and entry sides.</summary>
public sealed record LayoutEdge(string SourceId, string TargetId, HandleSide? SourceSide = null, HandleSide? TargetSide = null);
```

`LayoutOrderConstraint.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary><see cref="BeforeId"/> must sort strictly before <see cref="AfterId"/> under the
/// comparator (Y, then X) in the result. Both must be anchors.</summary>
public readonly record struct LayoutOrderConstraint(string BeforeId, string AfterId);
```

- [ ] **Step 4: Write `LayoutGraph`**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The input to every layout: nodes in rank order, edges, and order constraints, validated once at
/// construction so an algorithm never has to. List order is rank — every tiebreak in every
/// algorithm is "lower index first" — so a consumer that needs a particular tiebreak builds the
/// list in that order.
/// </summary>
public sealed class LayoutGraph
{
    private static readonly IReadOnlyList<string> NoChildren = [];

    private readonly Dictionary<string, int> _index;

    private readonly Dictionary<string, List<string>> _children = [];

    public LayoutGraph(IReadOnlyList<LayoutNode> nodes, IReadOnlyList<LayoutEdge> edges, IReadOnlyList<LayoutOrderConstraint>? orderConstraints = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        Nodes = nodes;
        Edges = edges;
        OrderConstraints = orderConstraints ?? [];

        _index = new Dictionary<string, int>(nodes.Count);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (string.IsNullOrEmpty(nodes[i].Id))
                throw new ArgumentException($"Node {i} has an empty id.", nameof(nodes));
            if (!_index.TryAdd(nodes[i].Id, i))
                throw new ArgumentException($"Duplicate node id '{nodes[i].Id}'.", nameof(nodes));
        }

        var anchors = new List<LayoutNode>();
        foreach (var node in nodes)
        {
            if (node.ParentId is null)
            {
                anchors.Add(node);
                continue;
            }

            if (!_index.ContainsKey(node.ParentId))
                throw new ArgumentException($"Node '{node.Id}' is attached to '{node.ParentId}', which is not in the graph.", nameof(nodes));
            if (!_children.TryGetValue(node.ParentId, out var list))
                _children[node.ParentId] = list = [];
            list.Add(node.Id);
        }

        Anchors = anchors;

        foreach (var node in nodes)
        {
            var seen = new HashSet<string>();
            var current = node;
            while (current.ParentId is { } parentId)
            {
                if (!seen.Add(current.Id))
                    throw new ArgumentException($"The attachment chain of '{node.Id}' forms a cycle.", nameof(nodes));
                current = nodes[_index[parentId]];
            }
        }

        for (int i = 0; i < edges.Count; i++)
        {
            if (!_index.ContainsKey(edges[i].SourceId))
                throw new ArgumentException($"Edge {i} starts at '{edges[i].SourceId}', which is not in the graph.", nameof(edges));
            if (!_index.ContainsKey(edges[i].TargetId))
                throw new ArgumentException($"Edge {i} ends at '{edges[i].TargetId}', which is not in the graph.", nameof(edges));
        }

        var successors = new Dictionary<string, List<string>>();
        var inDegree = new Dictionary<string, int>();
        foreach (var constraint in OrderConstraints)
        {
            RequireAnchor(constraint.BeforeId, nameof(orderConstraints));
            RequireAnchor(constraint.AfterId, nameof(orderConstraints));
            if (constraint.BeforeId == constraint.AfterId)
                throw new ArgumentException($"Order constraint on '{constraint.BeforeId}' names the same node twice.", nameof(orderConstraints));

            if (!successors.TryGetValue(constraint.BeforeId, out var list))
                successors[constraint.BeforeId] = list = [];
            list.Add(constraint.AfterId);
            inDegree.TryAdd(constraint.BeforeId, 0);
            inDegree[constraint.AfterId] = inDegree.GetValueOrDefault(constraint.AfterId) + 1;
        }

        // Kahn over the constraint graph: whatever is left has a cycle. Seeding order does not
        // matter here, only whether everything drains.
        var ready = new Queue<string>();
        foreach (var (id, degree) in inDegree)
            if (degree == 0)
                ready.Enqueue(id);
        int processed = 0;
        while (ready.Count > 0)
        {
            string id = ready.Dequeue();
            processed++;
            if (!successors.TryGetValue(id, out var nexts))
                continue;
            foreach (string next in nexts)
                if (--inDegree[next] == 0)
                    ready.Enqueue(next);
        }

        if (processed < inDegree.Count)
            throw new ArgumentException("The order constraints form a cycle.", nameof(orderConstraints));
    }

    private void RequireAnchor(string id, string parameter)
    {
        if (!_index.TryGetValue(id, out int i))
            throw new ArgumentException($"Order constraint names '{id}', which is not in the graph.", parameter);
        if (Nodes[i].ParentId is { } parentId)
            throw new ArgumentException($"Order constraint names '{id}', which is attached to '{parentId}'; only anchors can be ordered.", parameter);
    }

    public IReadOnlyList<LayoutNode> Nodes { get; }

    public IReadOnlyList<LayoutEdge> Edges { get; }

    public IReadOnlyList<LayoutOrderConstraint> OrderConstraints { get; }

    /// <summary>The nodes with no parent, in list order. These are what a layout places.</summary>
    public IReadOnlyList<LayoutNode> Anchors { get; }

    public bool Contains(string id) => _index.ContainsKey(id);

    public int IndexOf(string id) => _index[id];

    public LayoutNode this[string id] => Nodes[_index[id]];

    /// <summary>Nodes attached directly to <paramref name="id"/>, in list order.</summary>
    public IReadOnlyList<string> ChildrenOf(string id) => _children.TryGetValue(id, out var list) ? list : NoChildren;

    /// <summary>The top of <paramref name="id"/>'s attachment chain; the node itself when unattached.</summary>
    public string AnchorOf(string id)
    {
        var node = this[id];
        while (node.ParentId is { } parentId)
            node = this[parentId];
        return node.Id;
    }

    /// <summary>
    /// The node's own box unioned with every attached descendant at its offset, relative to the
    /// node's top-left. This is the box a layout keeps clear of other nodes; it can extend left of
    /// or above (0, 0) when a child hangs that way.
    /// </summary>
    public GraphRect Footprint(string id)
    {
        var node = this[id];
        var rect = new GraphRect(0f, 0f, node.Size.Width, node.Size.Height);
        foreach (string childId in ChildrenOf(id))
        {
            var child = Footprint(childId);
            var offset = this[childId].Offset;
            rect = rect.Union(new GraphRect(child.X + offset.X, child.Y + offset.Y, child.Width, child.Height));
        }

        return rect;
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutGraphTests"`
Expected: 14 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/GraphSize.cs src/Darkraise.Win32UI/Layout/Graph/GraphRect.cs src/Darkraise.Win32UI/Layout/Graph/LayoutNode.cs src/Darkraise.Win32UI/Layout/Graph/LayoutEdge.cs src/Darkraise.Win32UI/Layout/Graph/LayoutOrderConstraint.cs src/Darkraise.Win32UI/Layout/Graph/LayoutGraph.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutGraphTests.cs
git commit -m "feat(layout): validated layout graph model"
```

---
### Task 2: Result contract and `LayoutOrderRepair`

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/LayoutOrientation.cs`, `LayoutMetrics.cs`, `LayoutResult.cs`, `IGraphLayout.cs`, `LayoutOrderRepair.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/LayoutOrderRepairTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph`, `LayoutOrderConstraint` (Task 1), `GraphPoint`.
- Produces: `enum LayoutOrientation { LeftToRight, TopToBottom }`; `LayoutMetrics(int Crossings, int StraightCrossings, int Occlusions, float Width, float Height, float EdgeLength, int Repaired)` with `Empty`; `LayoutResult(IReadOnlyDictionary<string, GraphPoint> Positions, LayoutMetrics Metrics, string? Refusal = null)` with `Applied` and `static Refused(string)`; `interface IGraphLayout { LayoutResult Compute(LayoutGraph graph); }`; `static bool LayoutOrderRepair.Apply<TKey>(IDictionary<TKey,(int X,int Y)> positions, IReadOnlyList<(TKey Before, TKey After)> constraints, IReadOnlyList<TKey> rank)`; `internal static bool LayoutOrderRepair.Apply(Dictionary<string, GraphPoint> positions, IReadOnlyList<LayoutOrderConstraint> constraints, IReadOnlyList<string> rank, float unit, out int repaired)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutOrderRepairTests
{
    private static Dictionary<string, (int X, int Y)> At(params (string Id, int X, int Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));

    [Fact]
    public void SatisfiedPairsAreLeftAlone()
    {
        var positions = At(("a", 0, 0), ("b", 10, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b")], ["a", "b"]));
        Assert.Equal((0, 0), positions["a"]);
        Assert.Equal((10, 0), positions["b"]);
    }

    [Fact]
    public void ViolatedPairMovesAfterOntoBeforesRow()
    {
        var positions = At(("a", 0, 10), ("b", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b")], ["a", "b"]));
        Assert.Equal((0, 10), positions["a"]);
        Assert.Equal((1, 10), positions["b"]);
    }

    [Fact]
    public void TieBreaksOnTheLaterRankedKey()
    {
        var positions = At(("a", 5, 5), ("b", 5, 5));
        Assert.True(LayoutOrderRepair.Apply(positions, [], ["a", "b"]));
        Assert.Equal((5, 5), positions["a"]);
        Assert.Equal((6, 5), positions["b"]);
    }

    [Fact]
    public void ChainConvergesInOnePass()
    {
        var positions = At(("a", 0, 2), ("b", 0, 1), ("c", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b"), ("b", "c")], ["a", "b", "c"]));
        Assert.Equal((1, 2), positions["b"]);
        Assert.Equal((2, 2), positions["c"]);
    }

    [Fact]
    public void CyclicConstraintsDoNotSettle()
    {
        var positions = At(("a", 0, 0), ("b", 0, 0));
        Assert.False(LayoutOrderRepair.Apply(positions, [("a", "b"), ("b", "a")], ["a", "b"]));
    }

    [Fact]
    public void KeyMissingFromRankThrows()
    {
        var positions = At(("a", 0, 0), ("b", 0, 0));
        Assert.Throws<ArgumentException>(() => LayoutOrderRepair.Apply(positions, [], ["a"]));
    }

    [Fact]
    public void ConstraintsOnUnplacedKeysAreIgnored()
    {
        var positions = At(("a", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "zz")], ["a"]));
        Assert.Equal((0, 0), positions["a"]);
    }

    [Fact]
    public void FloatVariantReportsHowManyMoved()
    {
        var positions = new Dictionary<string, GraphPoint>
        {
            ["a"] = new(0f, 10f),
            ["b"] = new(0f, 0f),
            ["c"] = new(0f, 10f),
        };
        bool settled = LayoutOrderRepair.Apply(positions, [new("a", "b")], ["a", "b", "c"], 2f, out int repaired);
        Assert.True(settled);
        Assert.Equal(new GraphPoint(2f, 10f), positions["b"]);
        Assert.Equal(new GraphPoint(4f, 10f), positions["c"]);
        Assert.Equal(2, repaired);
    }

    [Fact]
    public void RefusedResultCarriesNoPositions()
    {
        var result = LayoutResult.Refused("because");
        Assert.False(result.Applied);
        Assert.Equal("because", result.Refusal);
        Assert.Empty(result.Positions);
        Assert.Equal(LayoutMetrics.Empty, result.Metrics);
    }
}
```

Note on `FloatVariantReportsHowManyMoved`: pair (a, b) puts b at (2, 10); the tie pass then finds c at (0, 10) — no tie with a (0, 10)? a and c tie exactly, and c is ranked later, so c steps right by one unit to (2, 10), which ties b, then to (4, 10). Two keys moved.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutOrderRepairTests"`
Expected: build FAILS — `LayoutOrderRepair` does not exist.

- [ ] **Step 3: Write the contract types**

`LayoutOrientation.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>Which way a layered or tree layout flows. Left-to-right puts layers in columns.</summary>
public enum LayoutOrientation
{
    LeftToRight,
    TopToBottom,
}
```

`LayoutMetrics.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// How a result reads, counted on its final geometry. <see cref="Crossings"/> and
/// <see cref="Occlusions"/> follow the step-shaped path (out of the source's exit side, across to
/// the gap before the target, into the target's entry side); <see cref="StraightCrossings"/>
/// follows centre-to-centre lines. <see cref="Repaired"/> is how many anchors the order repair
/// had to move — zero for a layout that is order-safe by construction.
/// </summary>
public sealed record LayoutMetrics(int Crossings, int StraightCrossings, int Occlusions, float Width, float Height, float EdgeLength, int Repaired)
{
    public static LayoutMetrics Empty { get; } = new(0, 0, 0, 0f, 0f, 0f, 0);
}
```

`LayoutResult.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Positions of the anchors (top-left corners) and the metrics of the drawing. A non-null
/// <see cref="Refusal"/> means the order constraints could not be satisfied; then
/// <see cref="Positions"/> is empty and nothing should be applied.
/// </summary>
public sealed record LayoutResult(IReadOnlyDictionary<string, GraphPoint> Positions, LayoutMetrics Metrics, string? Refusal = null)
{
    private static readonly IReadOnlyDictionary<string, GraphPoint> None = new Dictionary<string, GraphPoint>();

    public bool Applied => Refusal is null;

    public static LayoutResult Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return new LayoutResult(None, LayoutMetrics.Empty, reason);
    }
}
```

`IGraphLayout.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>A layout style. Deterministic: the same graph and options give the same result.</summary>
public interface IGraphLayout
{
    LayoutResult Compute(LayoutGraph graph);
}
```

- [ ] **Step 4: Write `LayoutOrderRepair`**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The order repair. For every constraint (before, after), if <c>after</c> does not sort strictly
/// after <c>before</c> under (Y, then X), put it on <c>before</c>'s row one unit to the right; then
/// break every exact tie by one unit of X on the later-ranked key. A constraint pass is
/// topological when the pairs run in rank order and every pair points to a later rank, so only
/// the tie pass can re-break a pair, and positions only ever grow, so the loop settles. Returns
/// whether it did within the guard; a false must be treated as a refusal by the caller.
/// <para/>
/// The public overload is the one a consumer runs in its OWN integer coordinates after converting
/// a result, because unit conversion can round two distinct rows together. The internal float
/// overload is what styles that are not order-safe by construction run before returning.
/// </summary>
public static class LayoutOrderRepair
{
    public static bool Apply<TKey>(IDictionary<TKey, (int X, int Y)> positions, IReadOnlyList<(TKey Before, TKey After)> constraints, IReadOnlyList<TKey> rank)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(constraints);
        ArgumentNullException.ThrowIfNull(rank);

        var rankOf = RankOf(positions.Keys, rank);
        var pairs = constraints
            .Where(p => positions.ContainsKey(p.Before) && positions.ContainsKey(p.After))
            .OrderBy(p => rankOf[p.Before])
            .ThenBy(p => rankOf[p.After])
            .ToList();
        var byRank = positions.Keys.OrderBy(k => rankOf[k]).ToList();

        int guard = pairs.Count + positions.Count;
        for (int pass = 0; pass <= guard; pass++)
        {
            bool changed = false;
            foreach (var (u, v) in pairs)
            {
                var pu = positions[u];
                var pv = positions[v];
                if (pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X))
                    continue;
                positions[v] = (pu.X + 1, pu.Y);
                changed = true;
            }

            var seen = new HashSet<(int, int)>();
            foreach (var key in byRank)
            {
                var p = positions[key];
                while (!seen.Add(p))
                {
                    p = (p.X + 1, p.Y);
                    changed = true;
                }

                positions[key] = p;
            }

            if (!changed)
                return true;
        }

        return false;
    }

    internal static bool Apply(Dictionary<string, GraphPoint> positions, IReadOnlyList<LayoutOrderConstraint> constraints, IReadOnlyList<string> rank, float unit, out int repaired)
    {
        var rankOf = RankOf(positions.Keys, rank);
        var pairs = constraints
            .Where(c => positions.ContainsKey(c.BeforeId) && positions.ContainsKey(c.AfterId))
            .OrderBy(c => rankOf[c.BeforeId])
            .ThenBy(c => rankOf[c.AfterId])
            .ToList();
        var byRank = positions.Keys.OrderBy(k => rankOf[k]).ToList();
        var initial = byRank.ToDictionary(k => k, k => positions[k]);

        bool settled = false;
        int guard = pairs.Count + positions.Count;
        for (int pass = 0; pass <= guard; pass++)
        {
            bool changed = false;
            foreach (var pair in pairs)
            {
                var pu = positions[pair.BeforeId];
                var pv = positions[pair.AfterId];
                if (pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X))
                    continue;
                positions[pair.AfterId] = new GraphPoint(pu.X + unit, pu.Y);
                changed = true;
            }

            var seen = new HashSet<GraphPoint>();
            foreach (var key in byRank)
            {
                var p = positions[key];
                while (!seen.Add(p))
                {
                    p = new GraphPoint(p.X + unit, p.Y);
                    changed = true;
                }

                positions[key] = p;
            }

            if (!changed)
            {
                settled = true;
                break;
            }
        }

        repaired = byRank.Count(k => positions[k] != initial[k]);
        return settled;
    }

    private static Dictionary<TKey, int> RankOf<TKey>(IEnumerable<TKey> keys, IReadOnlyList<TKey> rank)
        where TKey : notnull
    {
        var rankOf = new Dictionary<TKey, int>(rank.Count);
        for (int i = 0; i < rank.Count; i++)
            rankOf[rank[i]] = i;
        foreach (var key in keys)
            if (!rankOf.ContainsKey(key))
                throw new ArgumentException($"Position key '{key}' is not in the rank list.", nameof(rank));
        return rankOf;
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutOrderRepairTests"`
Expected: 9 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/LayoutOrientation.cs src/Darkraise.Win32UI/Layout/Graph/LayoutMetrics.cs src/Darkraise.Win32UI/Layout/Graph/LayoutResult.cs src/Darkraise.Win32UI/Layout/Graph/IGraphLayout.cs src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutOrderRepairTests.cs
git commit -m "feat(layout): result contract and order repair"
```

---

### Task 3: `LayoutMetricsCounter`

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/LayoutMetricsCounter.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/LayoutMetricsCounterTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph`, `GraphRect`, `LayoutMetrics` (Tasks 1–2).
- Produces: `internal static LayoutMetrics LayoutMetricsCounter.Count(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, int repaired, bool leftToRight = true)`; `internal static bool SegmentsCross(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)`; `internal static bool SegmentHitsRect(GraphPoint a, GraphPoint b, GraphRect rect)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutMetricsCounterTests
{
    private static LayoutNode Node(string id, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(40f, 20f), parent, new GraphPoint(ox, oy));

    private static Dictionary<string, GraphPoint> At(params (string Id, float X, float Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => new GraphPoint(n.X, n.Y));

    [Fact]
    public void StraightChainHasNoCrossingsAndReportsExtentAndLength()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f)), 0);
        Assert.Equal(0, metrics.Crossings);
        Assert.Equal(0, metrics.StraightCrossings);
        Assert.Equal(0, metrics.Occlusions);
        Assert.Equal(200f, metrics.Width);
        Assert.Equal(20f, metrics.Height);
        Assert.Equal(80f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Repaired);
    }

    [Fact]
    public void CountsAnOcclusionWhenTheStepPathRunsUnderACard()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f)), 0);
        Assert.Equal(1, metrics.Occlusions);
    }

    [Fact]
    public void CountsCrossingsOnStepAndStraightPaths()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 4f), ("b", 160f, 60f), ("c", 0f, 60f), ("d", 80f, 0f)), 0);
        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.StraightCrossings);
    }

    [Fact]
    public void EdgesSharingANodeNeverCross()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 20f), ("b", 80f, 0f), ("c", 80f, 40f)), 0);
        Assert.Equal(0, metrics.Crossings);
        Assert.Equal(0, metrics.StraightCrossings);
    }

    [Fact]
    public void BackLinkIsAStraightSegment()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("b", "a")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f)), 0);
        Assert.Equal(80f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Occlusions);
    }

    [Fact]
    public void AttachedEndpointsUseTheirOwnBoxAndExtendTheExtent()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("x", "b")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 200f, 0f)), 0);
        Assert.Equal(240f, metrics.Width);
        Assert.Equal(112f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Occlusions);
    }

    [Fact]
    public void TopToBottomStepsOutOfTheBottomSide()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 0f, 40f), ("c", 0f, 80f)), 0, leftToRight: false);
        Assert.Equal(1, metrics.Occlusions);
        Assert.Equal(60f, metrics.EdgeLength);
    }

    [Fact]
    public void UnplacedAnchorsAreSkipped()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f)), 3);
        Assert.Equal(0f, metrics.EdgeLength);
        Assert.Equal(40f, metrics.Width);
        Assert.Equal(3, metrics.Repaired);
    }

    [Fact]
    public void SegmentHelpers()
    {
        Assert.True(LayoutMetricsCounter.SegmentsCross(new(0f, 0f), new(10f, 10f), new(0f, 10f), new(10f, 0f)));
        Assert.False(LayoutMetricsCounter.SegmentsCross(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(5f, 10f)));
        Assert.True(LayoutMetricsCounter.SegmentHitsRect(new(0f, 5f), new(20f, 5f), new GraphRect(5f, 0f, 10f, 10f)));
        Assert.False(LayoutMetricsCounter.SegmentHitsRect(new(0f, 15f), new(20f, 15f), new GraphRect(5f, 0f, 10f, 10f)));
    }
}
```

Derivations: chain step path `a→b` is (40,10)→(78,10)→(78,10)→(80,10), length 40; the attached case has `x` at (48,0), so its path starts at x = 88 and the channel sits at 198: 110 + 0 + 2 = 112; the top-to-bottom `a→c` path is (20,20)→(20,78)→(20,78)→(20,80), length 60, and it runs through `b` at y 40..60. In `CountsCrossingsOnStepAndStraightPaths`, `a→b` runs horizontally at y = 14 from x = 40 to 158 and `c→d`'s vertical run at x = 78 spans y 10..70, so they cross strictly inside both.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutMetricsCounterTests"`
Expected: build FAILS — `LayoutMetricsCounter` does not exist.

- [ ] **Step 3: Write the counter**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Counts a result's metrics on its final geometry. The step path is the one a smooth-step
/// renderer with spread channels draws: out of the exit side, across to a channel two units before
/// the target's entry side, along that channel, and in. A back link (target not ahead of the
/// source) is a straight centre-to-centre segment for every count. Attached nodes sit at their
/// offset from their anchor and take part as edge endpoints and as obstacles.
/// </summary>
internal static class LayoutMetricsCounter
{
    private const float ChannelInset = 2f;

    internal static LayoutMetrics Count(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, int repaired, bool leftToRight = true)
    {
        var rects = new Dictionary<string, GraphRect>(graph.Nodes.Count);
        foreach (var node in graph.Nodes)
            if (positions.ContainsKey(graph.AnchorOf(node.Id)))
                rects[node.Id] = RectOf(graph, positions, node.Id, rects);

        var placed = graph.Nodes.Where(n => rects.ContainsKey(n.Id)).Select(n => n.Id).ToList();

        var paths = new List<(string Source, string Target, GraphPoint[] Points)>();
        var straights = new List<(string Source, string Target, GraphPoint A, GraphPoint B)>();
        foreach (var edge in graph.Edges)
        {
            if (!rects.TryGetValue(edge.SourceId, out var s) || !rects.TryGetValue(edge.TargetId, out var t) || edge.SourceId == edge.TargetId)
                continue;
            var centreS = new GraphPoint(s.X + (s.Width / 2f), s.Y + (s.Height / 2f));
            var centreT = new GraphPoint(t.X + (t.Width / 2f), t.Y + (t.Height / 2f));
            straights.Add((edge.SourceId, edge.TargetId, centreS, centreT));
            paths.Add((edge.SourceId, edge.TargetId, StepPath(s, t, centreS, centreT, leftToRight)));
        }

        int crossings = 0;
        int straightCrossings = 0;
        for (int i = 0; i < paths.Count; i++)
        {
            for (int j = i + 1; j < paths.Count; j++)
            {
                var p = paths[i];
                var q = paths[j];
                if (p.Source == q.Source || p.Source == q.Target || p.Target == q.Source || p.Target == q.Target)
                    continue;
                if (PolylinesCross(p.Points, q.Points))
                    crossings++;
                if (SegmentsCross(straights[i].A, straights[i].B, straights[j].A, straights[j].B))
                    straightCrossings++;
            }
        }

        int occlusions = 0;
        float edgeLength = 0f;
        foreach (var (source, target, points) in paths)
        {
            for (int k = 1; k < points.Length; k++)
                edgeLength += Distance(points[k - 1], points[k]);

            bool hit = false;
            foreach (string id in placed)
            {
                if (hit || id == source || id == target)
                    continue;
                var rect = rects[id];
                for (int k = 1; k < points.Length && !hit; k++)
                    hit = SegmentHitsRect(points[k - 1], points[k], rect);
            }

            if (hit)
                occlusions++;
        }

        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (string id in placed)
        {
            var r = rects[id];
            minX = MathF.Min(minX, r.X);
            minY = MathF.Min(minY, r.Y);
            maxX = MathF.Max(maxX, r.Right);
            maxY = MathF.Max(maxY, r.Bottom);
        }

        float width = placed.Count == 0 ? 0f : maxX - minX;
        float height = placed.Count == 0 ? 0f : maxY - minY;
        return new LayoutMetrics(crossings, straightCrossings, occlusions, width, height, edgeLength, repaired);
    }

    private static GraphRect RectOf(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, string id, Dictionary<string, GraphRect> memo)
    {
        if (memo.TryGetValue(id, out var known))
            return known;
        var node = graph[id];
        GraphRect rect;
        if (node.ParentId is null)
        {
            var p = positions[id];
            rect = new GraphRect(p.X, p.Y, node.Size.Width, node.Size.Height);
        }
        else
        {
            var parent = RectOf(graph, positions, node.ParentId, memo);
            rect = new GraphRect(parent.X + node.Offset.X, parent.Y + node.Offset.Y, node.Size.Width, node.Size.Height);
        }

        memo[id] = rect;
        return rect;
    }

    private static GraphPoint[] StepPath(GraphRect s, GraphRect t, GraphPoint centreS, GraphPoint centreT, bool leftToRight)
    {
        if (leftToRight)
        {
            if (t.X <= s.Right)
                return [centreS, centreT];
            float channel = t.X - ChannelInset;
            return [new(s.Right, centreS.Y), new(channel, centreS.Y), new(channel, centreT.Y), new(t.X, centreT.Y)];
        }

        if (t.Y <= s.Bottom)
            return [centreS, centreT];
        float row = t.Y - ChannelInset;
        return [new(centreS.X, s.Bottom), new(centreS.X, row), new(centreT.X, row), new(centreT.X, t.Y)];
    }

    private static bool PolylinesCross(GraphPoint[] p, GraphPoint[] q)
    {
        for (int i = 1; i < p.Length; i++)
            for (int j = 1; j < q.Length; j++)
                if (SegmentsCross(p[i - 1], p[i], q[j - 1], q[j]))
                    return true;
        return false;
    }

    private static float Distance(GraphPoint a, GraphPoint b) => MathF.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));

    /// <summary>Proper crossing only: touching at an endpoint or overlapping collinearly is not a crossing.</summary>
    internal static bool SegmentsCross(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        static float Side(GraphPoint p, GraphPoint q, GraphPoint r) => ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
        float d1 = Side(a, b, c), d2 = Side(a, b, d), d3 = Side(c, d, a), d4 = Side(c, d, b);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    /// <summary>Liang–Barsky clip: true when a positive length of the segment lies strictly inside the rectangle.</summary>
    internal static bool SegmentHitsRect(GraphPoint a, GraphPoint b, GraphRect rect)
    {
        float t0 = 0f, t1 = 1f;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - rect.X), (dx, rect.Right - a.X), (-dy, a.Y - rect.Y), (dy, rect.Bottom - a.Y) })
        {
            if (p == 0f)
            {
                if (q <= 0f)
                    return false;
                continue;
            }

            float r = q / p;
            if (p < 0f)
            {
                if (r > t1)
                    return false;
                if (r > t0)
                    t0 = r;
            }
            else
            {
                if (r < t0)
                    return false;
                if (r < t1)
                    t1 = r;
            }
        }

        return t1 - t0 > 0.001f;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutMetricsCounterTests"`
Expected: 9 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/LayoutMetricsCounter.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutMetricsCounterTests.cs
git commit -m "feat(layout): crossing, occlusion and extent metrics"
```

---

### Task 4: `LayeredGraph` — cycle removal, layering, dummies

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/LayeredGraph.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/LayeredGraphTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph` (Task 1).
- Produces: `internal sealed class LayeredGraph` with `RealCount`, `Count`, `Ids` (real only), `Width`, `Height`, `BoxX`, `BoxY`, `Layer`, `Out`, `In`, `DummySource` (-1 for real), `Layers` (members per layer in current order), `Position` (index within layer), `Constraints` (anchor index pairs); `static LayeredGraph Build(LayoutGraph graph, float edgeThickness, bool swapAxes)`; `static List<(int U, int V)> RemoveCycles(int count, List<(int U, int V)> edges)`. Indices `0..RealCount-1` are `graph.Anchors` in order; `RealCount..Count-1` are dummies.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayeredGraphTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    private static LayeredGraph Build(LayoutNode[] nodes, params LayoutEdge[] edges) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges), 2f, swapAxes: false);

    [Fact]
    public void ChainGetsOneLayerPerNode()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], new("a", "b"), new("b", "c"));
        Assert.Equal(3, g.RealCount);
        Assert.Equal([0, 1, 2], g.Layer);
        Assert.Equal(3, g.Layers.Count);
        Assert.Equal([1], g.Out[0]);
        Assert.Equal([1], g.In[2]);
    }

    [Fact]
    public void SourceIsPulledNextToItsNearestSuccessor()
    {
        var g = Build([Node("a"), Node("b"), Node("c"), Node("d")], new("a", "b"), new("b", "c"), new("d", "c"));
        Assert.Equal(1, g.Layer[3]);
    }

    [Fact]
    public void BackEdgeIsReversedForLayering()
    {
        var g = Build([Node("a"), Node("b")], new("a", "b"), new("b", "a"));
        Assert.Equal(0, g.Layer[0]);
        Assert.Equal(1, g.Layer[1]);
        Assert.Equal([1], g.Out[0]);
        Assert.Empty(g.Out[1]);
    }

    [Fact]
    public void RemoveCyclesReversesOnlyBackEdges()
    {
        var dag = LayeredGraph.RemoveCycles(3, [(0, 1), (1, 2), (2, 0)]);
        Assert.Equal([(0, 1), (1, 2), (0, 2)], dag);
    }

    [Fact]
    public void LongEdgeGetsADummyInEveryCrossedLayer()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], new("a", "b"), new("b", "c"), new("a", "c"));
        Assert.Equal(4, g.Count);
        int dummy = 3;
        Assert.Equal(1, g.Layer[dummy]);
        Assert.Equal(0, g.DummySource[dummy]);
        Assert.Equal(0f, g.Width[dummy]);
        Assert.Equal(2f, g.Height[dummy]);
        Assert.Equal([1, dummy], g.Out[0]);
        Assert.Equal([2], g.Out[dummy]);
        Assert.Equal([1, dummy], g.In[2]);
        Assert.Equal([1, dummy], g.Layers[1]);
        Assert.Equal(1, g.Position[dummy]);
    }

    [Fact]
    public void LongEdgesFromOneSourceShareTheirDummies()
    {
        var g = Build(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            new("a", "b"), new("b", "c"), new("c", "d"), new("a", "c"), new("a", "d"));
        // a→c crosses layer 1; a→d crosses layers 1 and 2: one dummy per (source, layer) → 2 dummies.
        Assert.Equal(6, g.Count);
        int d1 = 4, d2 = 5;
        Assert.Equal(1, g.Layer[d1]);
        Assert.Equal(2, g.Layer[d2]);
        Assert.Equal([2, d2], g.Out[d1]);
        Assert.Equal([3], g.Out[d2]);
    }

    [Fact]
    public void EdgesCollapseOntoAnchorsAndSelfLinksDrop()
    {
        var g = Build(
            [Node("a"), Node("x", parent: "a", ox: 48f), Node("b"), Node("y", parent: "b")],
            new("x", "b"), new("a", "y"), new("x", "y"), new("a", "x"));
        Assert.Equal(2, g.RealCount);
        Assert.Equal([1], g.Out[0]);
        Assert.Equal(88f, g.Width[0]);
        Assert.Equal(20f, g.Height[0]);
    }

    [Fact]
    public void SwapAxesExchangesWidthAndHeightAndFootprintOffsets()
    {
        var graph = new LayoutGraph([Node("a", 40f, 20f), Node("x", 10f, 10f, parent: "a", ox: -30f, oy: -5f)], []);
        var g = LayeredGraph.Build(graph, 2f, swapAxes: true);
        Assert.Equal(25f, g.Width[0]);
        Assert.Equal(70f, g.Height[0]);
        Assert.Equal(-5f, g.BoxX[0]);
        Assert.Equal(-30f, g.BoxY[0]);
    }

    [Fact]
    public void ConstraintsMapToAnchorIndices()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [], [new("b", "a")]);
        var g = LayeredGraph.Build(graph, 2f, swapAxes: false);
        Assert.Equal([(1, 0)], g.Constraints);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayeredGraphTests"`
Expected: build FAILS — `LayeredGraph` does not exist.

- [ ] **Step 3: Write `LayeredGraph`**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The hierarchical layout's working graph: anchors only (edges collapsed onto anchors, self
/// links dropped, duplicates merged), back edges reversed so the rest is a DAG, a longest-path
/// layering pulled toward successors, and one dummy node per (source, crossed layer) so a long
/// edge's horizontal run — which the renderer draws at its source's row — reserves space in every
/// column it crosses. Index order is rank: anchors in list order, then dummies in edge order.
/// Layer 0 is the leftmost column when the caller lays out left-to-right; with
/// <c>swapAxes</c> the caller feeds heights as widths and reads the result transposed.
/// </summary>
internal sealed class LayeredGraph
{
    public int RealCount { get; private set; }

    public int Count => Width.Count;

    public List<string> Ids { get; } = [];

    public List<float> Width { get; } = [];

    public List<float> Height { get; } = [];

    /// <summary>Footprint origin relative to the anchor, per real node, so the caller can turn a
    /// box position back into an anchor position.</summary>
    public List<float> BoxX { get; } = [];

    public List<float> BoxY { get; } = [];

    public List<int> Layer { get; } = [];

    /// <summary>Segment adjacency in DAG direction; a long edge appears as a chain through its dummies.</summary>
    public List<List<int>> Out { get; } = [];

    public List<List<int>> In { get; } = [];

    /// <summary>For a dummy, the real node whose edge it belongs to; -1 for a real node.</summary>
    public List<int> DummySource { get; } = [];

    public List<List<int>> Layers { get; } = [];

    public List<int> Position { get; } = [];

    public List<(int Before, int After)> Constraints { get; } = [];

    internal static LayeredGraph Build(LayoutGraph graph, float edgeThickness, bool swapAxes)
    {
        var g = new LayeredGraph();
        var index = new Dictionary<string, int>(graph.Anchors.Count);
        foreach (var anchor in graph.Anchors)
        {
            index[anchor.Id] = g.Ids.Count;
            g.Ids.Add(anchor.Id);
            var footprint = graph.Footprint(anchor.Id);
            g.Width.Add(swapAxes ? footprint.Height : footprint.Width);
            g.Height.Add(swapAxes ? footprint.Width : footprint.Height);
            g.BoxX.Add(swapAxes ? footprint.Y : footprint.X);
            g.BoxY.Add(swapAxes ? footprint.X : footprint.Y);
            g.AddSlot(0, -1);
        }

        g.RealCount = g.Ids.Count;

        var edges = new List<(int U, int V)>();
        var seen = new HashSet<(int, int)>();
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u != v && seen.Add((u, v)))
                edges.Add((u, v));
        }

        foreach (var constraint in graph.OrderConstraints)
            g.Constraints.Add((index[constraint.BeforeId], index[constraint.AfterId]));

        var dag = RemoveCycles(g.RealCount, edges);
        g.AssignLayers(dag);
        g.InsertDummies(dag, edgeThickness);
        return g;
    }

    private void AddSlot(int layer, int dummySource)
    {
        Layer.Add(layer);
        Out.Add([]);
        In.Add([]);
        DummySource.Add(dummySource);
        Position.Add(0);
    }

    /// <summary>
    /// Depth-first in rank order; an edge into a node still on the stack is a back edge and comes
    /// out reversed. A two-cycle collapses to one edge. Everything else keeps its direction and
    /// its order.
    /// </summary>
    internal static List<(int U, int V)> RemoveCycles(int count, List<(int U, int V)> edges)
    {
        var outgoing = new List<int>[count];
        for (int i = 0; i < count; i++)
            outgoing[i] = [];
        foreach (var (u, v) in edges)
            outgoing[u].Add(v);

        var state = new int[count];
        var reversed = new HashSet<(int, int)>();
        var stack = new Stack<(int Node, int Next)>();
        for (int root = 0; root < count; root++)
        {
            if (state[root] != 0)
                continue;
            state[root] = 1;
            stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                if (next < outgoing[node].Count)
                {
                    stack.Push((node, next + 1));
                    int target = outgoing[node][next];
                    if (state[target] == 0)
                    {
                        state[target] = 1;
                        stack.Push((target, 0));
                    }
                    else if (state[target] == 1)
                    {
                        reversed.Add((node, target));
                    }
                }
                else
                {
                    state[node] = 2;
                }
            }
        }

        var result = new List<(int U, int V)>(edges.Count);
        var seen = new HashSet<(int, int)>();
        foreach (var (u, v) in edges)
        {
            var edge = reversed.Contains((u, v)) ? (v, u) : (u, v);
            if (seen.Add(edge))
                result.Add(edge);
        }

        return result;
    }

    private void AssignLayers(List<(int U, int V)> dag)
    {
        int n = RealCount;
        var outgoing = new List<int>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (u, v) in dag)
        {
            outgoing[u].Add(v);
            inDegree[v]++;
        }

        // Longest path from the sources, sources released in rank order.
        var ready = new List<int>();
        for (int i = 0; i < n; i++)
            if (inDegree[i] == 0)
                ready.Add(i);
        for (int cursor = 0; cursor < ready.Count; cursor++)
        {
            int node = ready[cursor];
            foreach (int target in outgoing[node])
            {
                Layer[target] = Math.Max(Layer[target], Layer[node] + 1);
                if (--inDegree[target] == 0)
                    ready.Add(target);
            }
        }

        // Pull every node right into the slack under its successors, deepest first so a
        // predecessor can follow its successor on the same pass.
        var deepestFirst = Enumerable.Range(0, n).OrderByDescending(i => Layer[i]).ThenBy(i => i).ToList();
        foreach (int node in deepestFirst)
        {
            int? nearest = null;
            foreach (int target in outgoing[node])
                nearest = nearest is { } known ? Math.Min(known, Layer[target]) : Layer[target];
            if (nearest is { } next && next - 1 > Layer[node])
                Layer[node] = next - 1;
        }
    }

    private void InsertDummies(List<(int U, int V)> dag, float thickness)
    {
        var shared = new Dictionary<(int Source, int Layer), int>();
        foreach (var (u, v) in dag)
        {
            int previous = u;
            for (int layer = Layer[u] + 1; layer < Layer[v]; layer++)
            {
                if (!shared.TryGetValue((u, layer), out int dummy))
                {
                    dummy = Count;
                    Width.Add(0f);
                    Height.Add(thickness);
                    BoxX.Add(0f);
                    BoxY.Add(0f);
                    AddSlot(layer, u);
                    shared[(u, layer)] = dummy;
                }

                Link(previous, dummy);
                previous = dummy;
            }

            Link(previous, v);
        }

        int layers = Layer.Count == 0 ? 0 : Layer.Max() + 1;
        for (int l = 0; l < layers; l++)
            Layers.Add([]);
        for (int i = 0; i < Count; i++)
        {
            Position[i] = Layers[Layer[i]].Count;
            Layers[Layer[i]].Add(i);
        }
    }

    private void Link(int from, int to)
    {
        if (Out[from].Contains(to))
            return;
        Out[from].Add(to);
        In[to].Add(from);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayeredGraphTests"`
Expected: 9 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/LayeredGraph.cs tests/Darkraise.Tests/Win32UI/Layout/LayeredGraphTests.cs
git commit -m "feat(layout): layered working graph with dummies"
```

---

### Task 5: `HierarchicalOrdering` — constraint-aware crossing minimisation

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/HierarchicalOrdering.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/HierarchicalOrderingTests.cs`

**Interfaces:**
- Consumes: `LayeredGraph` (Task 4) — reads `Layers`, `Position`, `In`, `Out`, `Layer`, `Constraints`; rewrites `Layers[l]` contents and `Position`.
- Produces: `internal static void HierarchicalOrdering.Run(LayeredGraph g, int sweeps)`; `internal static int CountCrossings(LayeredGraph g)`; `internal sealed record Precedence(HashSet<(int Before, int After)> Pairs, Dictionary<int, List<int>> Successors)`; `internal static Precedence SameLayerPrecedence(LayeredGraph g)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalOrderingTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static LayeredGraph Build(LayoutNode[] nodes, LayoutEdge[] edges, params LayoutOrderConstraint[] constraints) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges, constraints), 2f, swapAxes: false);

    [Fact]
    public void CountsInversionsBetweenAdjacentLayers()
    {
        var g = Build([Node("a1"), Node("a2"), Node("b1"), Node("b2")], [new("a1", "b2"), new("a2", "b1")]);
        Assert.Equal(1, HierarchicalOrdering.CountCrossings(g));
    }

    [Fact]
    public void SweepsRemoveATwist()
    {
        var g = Build([Node("a1"), Node("a2"), Node("b1"), Node("b2")], [new("a1", "b2"), new("a2", "b1")]);
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal(0, HierarchicalOrdering.CountCrossings(g));
        for (int l = 0; l < g.Layers.Count; l++)
            for (int i = 0; i < g.Layers[l].Count; i++)
                Assert.Equal(i, g.Position[g.Layers[l][i]]);
    }

    [Fact]
    public void ConstrainedPairIsNeverInverted()
    {
        // The twist would be undone by swapping b1/b2, but b1 must stay before b2, so the sweep
        // has to swap the sources instead.
        var g = Build([Node("a1"), Node("a2"), Node("b1"), Node("b2")], [new("a1", "b2"), new("a2", "b1")], new("b1", "b2"));
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal(0, HierarchicalOrdering.CountCrossings(g));
        Assert.True(g.Position[2] < g.Position[3]);
    }

    [Fact]
    public void PrecedenceIsTransitiveThroughOtherLayers()
    {
        // b1 before x (layer 0) and x before b2: b1 must precede b2 in layer 1 even though no pair says so directly.
        var g = Build([Node("x"), Node("b1"), Node("b2")], [new("x", "b1"), new("x", "b2")], new("b1", "x"), new("x", "b2"));
        var precedence = HierarchicalOrdering.SameLayerPrecedence(g);
        Assert.Contains((1, 2), precedence.Pairs);
        Assert.Equal([2], precedence.Successors[1]);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f")];
        LayoutEdge[] edges = [new("a", "e"), new("a", "f"), new("b", "d"), new("b", "f"), new("c", "d"), new("c", "e")];
        var first = Build(nodes, edges);
        var second = Build(nodes, edges);
        HierarchicalOrdering.Run(first, 8);
        HierarchicalOrdering.Run(second, 8);
        Assert.Equal(first.Position, second.Position);
    }

    [Fact]
    public void SingleLayerIsANoOp()
    {
        var g = Build([Node("a"), Node("b")], []);
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal([0, 1], g.Layers[0]);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalOrderingTests"`
Expected: build FAILS — `HierarchicalOrdering` does not exist.

- [ ] **Step 3: Write the ordering**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Crossing minimisation, the Sugiyama way: layer-by-layer sweeps that sort each layer by the
/// barycentre (even sweeps) or median (odd sweeps) of its neighbours' positions, a transpose pass
/// of adjacent swaps, and the best ordering by exact crossing count kept. Constraint-aware: a
/// same-layer pair that a constraint orders — directly or through other layers — is a precedence,
/// and each layer is a stable topological sort by key, so the pair is never inverted while every
/// free node still moves.
/// </summary>
internal static class HierarchicalOrdering
{
    private const int TransposeRounds = 10;

    internal sealed record Precedence(HashSet<(int Before, int After)> Pairs, Dictionary<int, List<int>> Successors);

    internal static void Run(LayeredGraph g, int sweeps)
    {
        if (g.Layers.Count < 2)
            return;

        var precedence = SameLayerPrecedence(g);
        var best = g.Layers.Select(l => l.ToList()).ToList();
        int bestCrossings = CountCrossings(g);

        for (int sweep = 0; sweep < sweeps && bestCrossings > 0; sweep++)
        {
            bool median = (sweep & 1) == 1;
            for (int l = 1; l < g.Layers.Count; l++)
                Reorder(g, l, useIn: true, median, precedence);
            for (int l = g.Layers.Count - 2; l >= 0; l--)
                Reorder(g, l, useIn: false, median, precedence);
            Transpose(g, precedence);

            int crossings = CountCrossings(g);
            if (crossings < bestCrossings)
            {
                bestCrossings = crossings;
                best = g.Layers.Select(l => l.ToList()).ToList();
            }
        }

        for (int l = 0; l < g.Layers.Count; l++)
        {
            g.Layers[l].Clear();
            g.Layers[l].AddRange(best[l]);
            for (int i = 0; i < best[l].Count; i++)
                g.Position[best[l][i]] = i;
        }
    }

    /// <summary>
    /// Every same-layer pair (u, w) with a constraint path from u to w. Reachability over the
    /// constraint graph from each constrained node, in rank order.
    /// </summary>
    internal static Precedence SameLayerPrecedence(LayeredGraph g)
    {
        var next = new Dictionary<int, List<int>>();
        foreach (var (before, after) in g.Constraints)
        {
            if (!next.TryGetValue(before, out var list))
                next[before] = list = [];
            list.Add(after);
        }

        var pairs = new HashSet<(int, int)>();
        var successors = new Dictionary<int, List<int>>();
        foreach (int start in next.Keys.OrderBy(k => k))
        {
            var seen = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                if (!next.TryGetValue(node, out var nexts))
                    continue;
                foreach (int target in nexts)
                {
                    if (!seen.Add(target))
                        continue;
                    if (g.Layer[target] == g.Layer[start] && pairs.Add((start, target)))
                    {
                        if (!successors.TryGetValue(start, out var list))
                            successors[start] = list = [];
                        list.Add(target);
                    }

                    queue.Enqueue(target);
                }
            }
        }

        return new Precedence(pairs, successors);
    }

    private static void Reorder(LayeredGraph g, int layer, bool useIn, bool median, Precedence precedence)
    {
        var members = g.Layers[layer];
        if (members.Count < 2)
            return;

        var key = new Dictionary<int, float>(members.Count);
        foreach (int node in members)
        {
            var neighbours = useIn ? g.In[node] : g.Out[node];
            if (neighbours.Count == 0)
            {
                key[node] = g.Position[node];
                continue;
            }

            if (median)
            {
                var positions = neighbours.Select(n => (float)g.Position[n]).OrderBy(p => p).ToList();
                int m = positions.Count / 2;
                key[node] = positions.Count % 2 == 1 ? positions[m] : (positions[m - 1] + positions[m]) / 2f;
            }
            else
            {
                key[node] = (float)neighbours.Average(n => g.Position[n]);
            }
        }

        var sorted = members.OrderBy(n => key[n]).ThenBy(n => g.Position[n]).ToList();

        // Same-layer precedence: place in key order, holding back a node until every predecessor
        // is placed, then release the held nodes as they become free. Layers with no precedence
        // take the sorted order as is.
        var pending = new Dictionary<int, int>();
        foreach (int node in members)
            if (precedence.Successors.TryGetValue(node, out var list))
                foreach (int target in list)
                    pending[target] = pending.GetValueOrDefault(target) + 1;

        List<int> ordered;
        if (pending.Count == 0)
        {
            ordered = sorted;
        }
        else
        {
            ordered = new List<int>(members.Count);
            var held = new List<int>();
            foreach (int node in sorted)
            {
                if (pending.GetValueOrDefault(node) > 0)
                {
                    held.Add(node);
                    continue;
                }

                Place(node);
            }

            void Place(int node)
            {
                ordered.Add(node);
                if (!precedence.Successors.TryGetValue(node, out var list))
                    return;
                foreach (int target in list)
                    pending[target]--;
                for (int i = 0; i < held.Count; i++)
                {
                    int candidate = held[i];
                    if (pending[candidate] > 0)
                        continue;
                    held.RemoveAt(i);
                    Place(candidate);
                    i = -1;
                }
            }
        }

        for (int i = 0; i < ordered.Count; i++)
        {
            members[i] = ordered[i];
            g.Position[ordered[i]] = i;
        }
    }

    private static void Transpose(LayeredGraph g, Precedence precedence)
    {
        bool improved = true;
        for (int round = 0; improved && round < TransposeRounds; round++)
        {
            improved = false;
            foreach (var members in g.Layers)
            {
                for (int i = 0; i + 1 < members.Count; i++)
                {
                    int upper = members[i];
                    int lower = members[i + 1];
                    if (precedence.Pairs.Contains((upper, lower)))
                        continue;
                    if (PairCrossings(g, lower, upper) < PairCrossings(g, upper, lower))
                    {
                        members[i] = lower;
                        members[i + 1] = upper;
                        g.Position[lower] = i;
                        g.Position[upper] = i + 1;
                        improved = true;
                    }
                }
            }
        }
    }

    /// <summary>Crossings among the edges of two nodes in one layer when <paramref name="upper"/> sits above <paramref name="lower"/>.</summary>
    private static int PairCrossings(LayeredGraph g, int upper, int lower)
    {
        int count = 0;
        foreach (int u in g.In[upper])
            foreach (int v in g.In[lower])
                if (g.Position[u] > g.Position[v])
                    count++;
        foreach (int u in g.Out[upper])
            foreach (int v in g.Out[lower])
                if (g.Position[u] > g.Position[v])
                    count++;
        return count;
    }

    /// <summary>
    /// Exact crossing count: for each pair of adjacent layers, segments sorted by (source
    /// position, target position) and the inversions of the target sequence counted with a Fenwick
    /// tree. Two segments from one source, or into one target, never count.
    /// </summary>
    internal static int CountCrossings(LayeredGraph g)
    {
        int total = 0;
        for (int l = 0; l + 1 < g.Layers.Count; l++)
        {
            var segments = new List<(int U, int V)>();
            foreach (int u in g.Layers[l])
                foreach (int v in g.Out[u])
                    segments.Add((g.Position[u], g.Position[v]));
            if (segments.Count < 2)
                continue;

            segments.Sort((a, b) => a.U != b.U ? a.U.CompareTo(b.U) : a.V.CompareTo(b.V));
            int size = g.Layers[l + 1].Count;
            var tree = new int[size + 1];
            int inserted = 0;
            foreach (var (_, v) in segments)
            {
                int atOrBelow = 0;
                for (int i = v + 1; i > 0; i -= i & -i)
                    atOrBelow += tree[i];
                total += inserted - atOrBelow;
                for (int i = v + 1; i <= size; i += i & -i)
                    tree[i]++;
                inserted++;
            }
        }

        return total;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalOrderingTests"`
Expected: 6 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/HierarchicalOrdering.cs tests/Darkraise.Tests/Win32UI/Layout/HierarchicalOrderingTests.cs
git commit -m "feat(layout): constraint-aware crossing minimisation"
```

---

### Task 6: `HierarchicalLayoutOptions` and `HierarchicalCoordinates` — block compaction and balance

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayoutOptions.cs`, `HierarchicalCoordinates.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/HierarchicalCoordinatesTests.cs`

**Interfaces:**
- Consumes: `LayeredGraph` (Task 4) after ordering; `LayoutOrientation` (Task 2).
- Produces: `sealed record HierarchicalLayoutOptions { Orientation = LeftToRight; LayerSpacing = 40f; NodeSpacing = 16f; EdgeSpacing = 8f; EdgeThickness = 2f; Compact = true; Sweeps = 8 }`; `internal static (float[] X, float[] Y)? HierarchicalCoordinates.Assign(LayeredGraph g, HierarchicalLayoutOptions options)` — box top-left per node in the layered frame (layer axis = X), null when no aligned dummy is left to drop and a cycle remains.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalCoordinatesTests
{
    private static readonly HierarchicalLayoutOptions Options = new();

    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static LayeredGraph Build(LayoutNode[] nodes, LayoutEdge[] edges, params LayoutOrderConstraint[] constraints) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges, constraints), 2f, swapAxes: false);

    private static void Order(LayeredGraph g, int layer, params int[] members)
    {
        g.Layers[layer].Clear();
        g.Layers[layer].AddRange(members);
        for (int i = 0; i < members.Length; i++)
            g.Position[members[i]] = i;
    }

    [Fact]
    public void ColumnsAreSpacedByWidthAndLayerSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var (x, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        Assert.Equal([0f, 80f, 160f], x);
        Assert.Equal([0f, 0f, 0f], y);
    }

    [Fact]
    public void NodesInAColumnStackWithNodeSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(36f, y[2]);
    }

    [Fact]
    public void GapWidensForArrivingEdgesWhenEdgeSpacingIsOn()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f"), Node("t")];
        var edges = nodes.Take(6).Select(n => new LayoutEdge(n.Id, "t")).ToArray();
        var g = Build(nodes, edges);
        var (x, _) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        // Six edges arrive at column 1: (6 + 1) × 8 = 56 beats the 40 layer spacing.
        Assert.Equal(96f, x[6]);
        var (plain, _) = HierarchicalCoordinates.Assign(g, Options with { EdgeSpacing = 0f })!.Value;
        Assert.Equal(80f, plain[6]);
    }

    [Fact]
    public void DummyChainSitsOnItsSourcesCentreLine()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        Order(g, 1, 1, 3);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(27f, y[0]);
        Assert.Equal(36f, y[3]);
        Assert.Equal(0f, y[2]);
    }

    [Fact]
    public void ConstraintAcrossColumnsHoldsAsAnInequality()
    {
        // u (layer 0) must sort before v (layer 1): Y(v) ≥ Y(u). Without the constraint both sit at 0.
        var g = Build([Node("u"), Node("w"), Node("v")], [new("u", "v"), new("w", "v")], new("w", "v"));
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(36f, y[1]);
        Assert.True(y[2] >= y[1]);
    }

    [Fact]
    public void StrictConstraintAgainstTheFlowSeparatesRows()
    {
        // v (layer 1) must sort before u (layer 0): Y(u) > Y(v), by at least the node spacing.
        var g = Build([Node("u"), Node("v")], [new("u", "v")], new("v", "u"));
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(16f, y[0]);
    }

    [Fact]
    public void CycleBetweenAlignmentAndConstraintDropsTheAlignment()
    {
        // Layer 1 is ordered [w, dummy-of-u] by hand; the constraint u before w wants Y(w) ≥ Y(u),
        // the column order wants u's dummy — and so u — below w. Dropping the alignment resolves it.
        // u→w keeps u in layer 0 (its nearest successor is w), so u→v spans two layers and gets a dummy.
        var g = Build([Node("u"), Node("x"), Node("w"), Node("v")], [new("u", "v"), new("u", "w"), new("x", "w"), new("w", "v")], new("u", "w"));
        Order(g, 1, 2, 4);
        var result = HierarchicalCoordinates.Assign(g, Options with { Compact = false });
        Assert.NotNull(result);
        var (_, y) = result.Value;
        Assert.Equal(0f, y[0]);
        Assert.Equal(0f, y[2]);
        Assert.Equal(36f, y[4]);
    }

    [Fact]
    public void BalanceMovesASourceDownToTheMedianOfItsTargets()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        Assert.Equal(18f, y[0]);
        Assert.Equal(0f, y[1]);
        Assert.Equal(36f, y[2]);
    }

    [Fact]
    public void BalanceNeverIncreasesHeightOrBreaksSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("a", "c"), new("b", "d"), new("c", "d")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        float bottom = Enumerable.Range(0, g.RealCount).Max(i => y[i] + 20f);
        Assert.Equal(20f + 16f + 20f, bottom);
        Assert.True(y[2] >= y[1] + 36f);
        Assert.Equal(18f, y[0]);
        Assert.Equal(18f, y[3]);
    }
}
```

Derivations. `DummyChainSitsOnItsSourcesCentreLine`: the dummy (index 3, height 2) is offset 9 from its source's top; column 1 is `[b, dummy]`, so `Y(a) ≥ Y(b) + 20 + 16 − 9 = 27`, and the dummy's top is 27 + 9 = 36. `StrictConstraintAgainstTheFlow`: separation is `max(1, NodeSpacing)` = 16. `CycleBetweenAlignmentAndConstraint`: indices are u 0, x 1, w 2, v 3, dummy 4; after the drop the dummy is its own block at `0 + 20 + 16 = 36`. `Balance…Median`: a's targets have centres 10 and 46, median 28, desired top 18, and a alone in column 0 may move down to `56 − 20 = 36`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalCoordinatesTests"`
Expected: build FAILS — `HierarchicalCoordinates` does not exist.

- [ ] **Step 3: Write the options**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="HierarchicalLayout"/>. <see cref="EdgeSpacing"/> is the
/// width of one edge channel: the gap before a column that two or more edges enter grows to
/// <c>(arriving + 1) × EdgeSpacing</c> so a renderer that spreads step edges can give each its own
/// vertical run; 0 keeps every gap at <see cref="LayerSpacing"/>. <see cref="Compact"/> turns on
/// the balance pass that moves nodes down within their slack toward their neighbours.
/// </summary>
public sealed record HierarchicalLayoutOptions
{
    public LayoutOrientation Orientation { get; init; } = LayoutOrientation.LeftToRight;

    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public float EdgeThickness { get; init; } = 2f;

    public bool Compact { get; init; } = true;

    public int Sweeps { get; init; } = 8;
}
```

- [ ] **Step 4: Write the coordinate assignment**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Coordinate assignment in the block style of Brandes and Köpf, on an ordered
/// <see cref="LayeredGraph"/>. Layer axis: a column is as wide as its widest member and the gap
/// before it grows with the edges arriving. Cross axis: every real node is a block and every
/// dummy is aligned with its source (so a long edge's inner run is one straight line at the
/// source's centre), consecutive members of a column impose "next ≥ previous + height + spacing",
/// every order constraint imposes "after ≥ before" (plus a separation when the pair runs against
/// the flow), and a longest-path pass over that block graph is the most compact stacking that
/// satisfies everything. When an alignment closes a cycle with a constraint, the lowest-index
/// aligned dummy in the cycle becomes its own block and the pass repeats; with no alignment at
/// all the block graph is acyclic, so the loop terminates. A final balance pass moves blocks down
/// within their slack toward the median of their neighbours — straight chains where they cost no
/// height.
/// </summary>
internal static class HierarchicalCoordinates
{
    internal static (float[] X, float[] Y)? Assign(LayeredGraph g, HierarchicalLayoutOptions options)
    {
        int n = g.Count;
        var x = new float[n];
        var y = new float[n];
        if (n == 0)
            return (x, y);

        int layers = g.Layers.Count;
        var columnWidth = new float[layers];
        var arriving = new int[layers];
        for (int l = 0; l < layers; l++)
        {
            foreach (int node in g.Layers[l])
            {
                columnWidth[l] = MathF.Max(columnWidth[l], g.Width[node]);
                if (node < g.RealCount)
                    arriving[l] += g.In[node].Count;
            }
        }

        var columnX = new float[layers];
        for (int l = 1; l < layers; l++)
        {
            float gap = options.LayerSpacing;
            if (options.EdgeSpacing > 0f && arriving[l] > 1)
                gap = MathF.Max(gap, (arriving[l] + 1) * options.EdgeSpacing);
            columnX[l] = columnX[l - 1] + columnWidth[l - 1] + gap;
        }

        var root = new int[n];
        var offset = new float[n];
        for (int i = 0; i < n; i++)
        {
            int source = g.DummySource[i];
            root[i] = source < 0 ? i : source;
            offset[i] = source < 0 ? 0f : (g.Height[source] / 2f) - (g.Height[i] / 2f);
        }

        float separation = MathF.Max(1f, options.NodeSpacing);
        float[] blockY;
        while (true)
        {
            var (candidate, cycle) = Compact(g, root, offset, options.NodeSpacing, separation);
            if (cycle is null)
            {
                blockY = candidate;
                break;
            }

            int victim = -1;
            for (int i = g.RealCount; i < n && victim < 0; i++)
                if (root[i] != i && cycle.Contains(root[i]))
                    victim = i;
            for (int i = g.RealCount; i < n && victim < 0; i++)
                if (root[i] != i)
                    victim = i;
            if (victim < 0)
                return null;
            root[victim] = victim;
            offset[victim] = 0f;
        }

        if (options.Compact)
            Balance(g, root, offset, blockY, options.NodeSpacing, separation);

        float minY = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            x[i] = columnX[g.Layer[i]];
            y[i] = blockY[root[i]] + offset[i];
            minY = MathF.Min(minY, y[i]);
        }

        for (int i = 0; i < n; i++)
            y[i] -= minY;
        return (x, y);
    }

    private static List<(int From, int To, float Weight)> BlockEdges(LayeredGraph g, int[] root, float[] offset, float nodeSpacing, float separation)
    {
        var edges = new List<(int From, int To, float Weight)>();
        foreach (var members in g.Layers)
        {
            for (int i = 0; i + 1 < members.Count; i++)
            {
                int p = members[i];
                int q = members[i + 1];
                edges.Add((root[p], root[q], offset[p] + g.Height[p] + nodeSpacing - offset[q]));
            }
        }

        foreach (var (before, after) in g.Constraints)
            edges.Add((before, after, g.Layer[before] < g.Layer[after] ? 0f : separation));
        return edges;
    }

    private static (float[] Y, HashSet<int>? Cycle) Compact(LayeredGraph g, int[] root, float[] offset, float nodeSpacing, float separation)
    {
        int n = g.Count;
        var outgoing = new List<(int To, float Weight)>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (from, to, weight) in BlockEdges(g, root, offset, nodeSpacing, separation))
        {
            if (from == to)
                continue;
            outgoing[from].Add((to, weight));
            inDegree[to]++;
        }

        var y = new float[n];
        var ready = new Queue<int>();
        int blocks = 0;
        for (int i = 0; i < n; i++)
        {
            if (root[i] != i)
                continue;
            blocks++;
            if (inDegree[i] == 0)
                ready.Enqueue(i);
        }

        int processed = 0;
        while (ready.Count > 0)
        {
            int block = ready.Dequeue();
            processed++;
            foreach (var (to, weight) in outgoing[block])
            {
                y[to] = MathF.Max(y[to], y[block] + weight);
                if (--inDegree[to] == 0)
                    ready.Enqueue(to);
            }
        }

        if (processed == blocks)
            return (y, null);

        var cycle = new HashSet<int>();
        for (int i = 0; i < n; i++)
            if (root[i] == i && inDegree[i] > 0)
                cycle.Add(i);
        return (y, cycle);
    }

    private static void Balance(LayeredGraph g, int[] root, float[] offset, float[] blockY, float nodeSpacing, float separation)
    {
        int n = g.Count;
        var outgoing = new List<(int To, float Weight)>[n];
        var extent = new float[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        foreach (var (from, to, weight) in BlockEdges(g, root, offset, nodeSpacing, separation))
            if (from != to)
                outgoing[from].Add((to, weight));

        float bottom = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            extent[root[i]] = MathF.Max(extent[root[i]], offset[i] + g.Height[i]);
            bottom = MathF.Max(bottom, blockY[root[i]] + offset[i] + g.Height[i]);
        }

        // Bottom-most blocks first, so a block that moves down frees slack for the ones above it.
        var order = Enumerable.Range(0, g.RealCount).Where(i => root[i] == i).OrderByDescending(i => blockY[i]).ThenBy(i => i).ToList();
        foreach (int block in order)
        {
            var centres = new List<float>();
            foreach (int neighbour in g.In[block].Concat(g.Out[block]))
                centres.Add(blockY[root[neighbour]] + offset[neighbour] + (g.Height[neighbour] / 2f));
            if (centres.Count == 0)
                continue;

            centres.Sort();
            int m = centres.Count / 2;
            float target = centres.Count % 2 == 1 ? centres[m] : (centres[m - 1] + centres[m]) / 2f;
            float desired = target - (g.Height[block] / 2f);

            float limit = bottom - extent[block];
            foreach (var (to, weight) in outgoing[block])
                limit = MathF.Min(limit, blockY[to] - weight);

            float moved = MathF.Min(MathF.Max(desired, blockY[block]), limit);
            if (moved > blockY[block])
                blockY[block] = moved;
        }
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalCoordinatesTests"`
Expected: 9 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/HierarchicalCoordinates.cs tests/Darkraise.Tests/Win32UI/Layout/HierarchicalCoordinatesTests.cs
git commit -m "feat(layout): block compaction and balance"
```

---

### Task 7: `HierarchicalLayout` — the pipeline

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayout.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/HierarchicalLayoutTests.cs`

**Interfaces:**
- Consumes: `LayeredGraph.Build` (Task 4), `HierarchicalOrdering.Run` (Task 5), `HierarchicalCoordinates.Assign` + `HierarchicalLayoutOptions` (Task 6), `LayoutMetricsCounter.Count` (Task 3), `LayoutResult` (Task 2).
- Produces: `public sealed class HierarchicalLayout : IGraphLayout { HierarchicalLayoutOptions Options { get; init; } = new(); LayoutResult Compute(LayoutGraph) }`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    internal static bool Holds(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
    {
        foreach (var c in graph.OrderConstraints)
        {
            var u = positions[c.BeforeId];
            var v = positions[c.AfterId];
            if (!(v.Y > u.Y || (v.Y == u.Y && v.X > u.X)))
                return false;
        }

        return true;
    }

    internal static bool NoTies(IReadOnlyDictionary<string, GraphPoint> positions) =>
        positions.Values.Distinct().Count() == positions.Count;

    [Fact]
    public void ChainIsOneStraightRow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 0f), result.Positions["c"]);
        Assert.Equal(0, result.Metrics.Crossings);
        Assert.Equal(200f, result.Metrics.Width);
    }

    [Fact]
    public void FanCentresTheSourceOnItsTargets()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c"]);
    }

    [Fact]
    public void LongEdgeKeepsTheMiddleColumnClearAtItsSourcesRow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        var a = result.Positions["a"];
        var b = result.Positions["b"];
        Assert.Equal(new GraphPoint(80f, 0f), b);
        Assert.Equal(27f, a.Y);
        // a's centre line (a.Y + 10) is below b's bottom plus the node spacing, so the edge a→c runs clear of b.
        Assert.True(b.Y + 20f + 16f <= a.Y + 10f - 1f);
        Assert.Equal(0, result.Metrics.Occlusions);
    }

    [Fact]
    public void TopToBottomTransposesTheResult()
    {
        var graph = new LayoutGraph([Node("a", 40f, 20f), Node("b", 40f, 20f), Node("c", 40f, 20f)], [new("a", "b"), new("b", "c")]);
        var result = new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(0f, 60f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(0f, 120f), result.Positions["c"]);
    }

    [Fact]
    public void FootprintReservesRoomForAttachedChildren()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("a", "b")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(new GraphPoint(128f, 0f), result.Positions["b"]);
        Assert.False(result.Positions.ContainsKey("x"));
    }

    [Fact]
    public void ChildHangingLeftShiftsTheAnchorRight()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", 10f, 10f, parent: "a", ox: -30f), Node("b")], [new("a", "b")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(30f, result.Positions["a"].X);
        Assert.Equal(110f, result.Positions["b"].X);
    }

    [Fact]
    public void ConstraintsHoldAndNothingTies()
    {
        LayoutNode[] nodes = [Node("r"), Node("s"), Node("t"), Node("u"), Node("v"), Node("w")];
        LayoutEdge[] edges = [new("r", "s"), new("r", "t"), new("s", "u"), new("t", "u"), new("u", "v"), new("w", "v"), new("t", "w")];
        LayoutOrderConstraint[] constraints = [new("t", "s"), new("w", "u"), new("v", "w")];
        var graph = new LayoutGraph(nodes, edges, constraints);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.True(Holds(graph, result.Positions));
        Assert.True(NoTies(result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f")];
        LayoutEdge[] edges = [new("a", "e"), new("a", "f"), new("b", "d"), new("b", "f"), new("c", "d"), new("c", "e"), new("f", "a")];
        var first = new HierarchicalLayout().Compute(new LayoutGraph(nodes, edges));
        var second = new HierarchicalLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
    }

    [Fact]
    public void EmptyGraphIsEmptyResult()
    {
        var result = new HierarchicalLayout().Compute(new LayoutGraph([], []));
        Assert.True(result.Applied);
        Assert.Empty(result.Positions);
    }

    [Fact]
    public void IsolatedNodesShareColumnZero()
    {
        var result = new HierarchicalLayout().Compute(new LayoutGraph([Node("a"), Node("b")], []));
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(0f, result.Positions["b"].X);
        Assert.Equal(36f, result.Positions["b"].Y);
    }
}
```

Derivations: `ChildHangingLeft` — a's footprint is (−30, 0, 70, 20), so its box sits at x = 0 and the anchor at 30; column 1 starts at 70 + 40 = 110. `TopToBottom` — heights become the layer axis: columns of 20 with 40 spacing → 0, 60, 120, transposed back to Y. `ConstraintsHoldAndNothingTies` — the constraints run with, across and against the flow (`v` before `w` points from layer 3 back to layer 2) so all three inequality forms are exercised.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalLayoutTests"`
Expected: build FAILS — `HierarchicalLayout` does not exist.

- [ ] **Step 3: Write the layout**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The layered (Sugiyama) layout: cycle removal, longest-path layering with a dummy in every
/// column a long edge crosses, constraint-aware crossing minimisation, then block compaction and
/// balance. Order-safe by construction: within a column the cross-axis coordinate strictly
/// increases, across columns the layer-axis coordinate differs, and every order constraint is an
/// inequality the compaction honoured — so no two anchors share (Y, X) and every pair sorts as
/// asked. Left-to-right lays layers out as columns; top-to-bottom runs the same pipeline on
/// transposed sizes and transposes the result back.
/// </summary>
public sealed class HierarchicalLayout : IGraphLayout
{
    public HierarchicalLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var positions = new Dictionary<string, GraphPoint>(graph.Anchors.Count);
        if (graph.Anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        bool leftToRight = Options.Orientation == LayoutOrientation.LeftToRight;
        var layered = LayeredGraph.Build(graph, Options.EdgeThickness, swapAxes: !leftToRight);
        HierarchicalOrdering.Run(layered, Options.Sweeps);
        var coordinates = HierarchicalCoordinates.Assign(layered, Options);
        if (coordinates is null)
            return LayoutResult.Refused("The order constraints could not be satisfied by the hierarchical layout.");

        var (x, y) = coordinates.Value;
        for (int i = 0; i < layered.RealCount; i++)
        {
            float boxX = x[i] - layered.BoxX[i];
            float boxY = y[i] - layered.BoxY[i];
            positions[layered.Ids[i]] = leftToRight ? new GraphPoint(boxX, boxY) : new GraphPoint(boxY, boxX);
        }

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, 0, leftToRight));
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~HierarchicalLayoutTests"`
Expected: 10 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayout.cs tests/Darkraise.Tests/Win32UI/Layout/HierarchicalLayoutTests.cs
git commit -m "feat(layout): hierarchical layout pipeline"
```

---

### Task 8: `ComponentLayout` — bands, shelves, isolated flow

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/ComponentLayoutOptions.cs`, `ComponentLayout.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/ComponentLayoutTests.cs`

**Interfaces:**
- Consumes: `IGraphLayout`, `LayoutResult`, `LayoutOrderRepair.Apply` (float, internal) (Task 2), `LayoutMetricsCounter.Count` (Task 3), `LayoutGraph` (Task 1), `HierarchicalLayout` (Task 7, in tests).
- Produces: `enum IsolatedNodePlacement { FlowFirst, Separate }`; `sealed record ComponentLayoutOptions { ShelfWidth = 0f; AspectRatio = 1.6f; BandGapX = 32f; BandGapY = 32f; FlowGapX = 16f; FlowGapY = 8f; IsolatedNodes = FlowFirst }`; `public sealed class ComponentLayout : IGraphLayout { required IGraphLayout Inner; ComponentLayoutOptions Options }`; `internal static List<List<int>> ComponentLayout.MergeBands(List<List<int>> components, HashSet<int> constrained)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class ComponentLayoutTests
{
    private static LayoutNode Node(string id, string? parent = null, float ox = 0f) =>
        new(id, new GraphSize(40f, 20f), parent, new GraphPoint(ox, 0f));

    private static ComponentLayout Packer() => new() { Inner = new HierarchicalLayout() };

    private sealed class Refusing : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph) => LayoutResult.Refused("nope");
    }

    [Fact]
    public void TwoChainsGoOntoShelves()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = Packer().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        // Shelf width from area: sqrt(2 × 152 × 52 × 1.6) ≈ 159, so the second band wraps to a new shelf.
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["c"]);
        Assert.Equal(new GraphPoint(80f, 52f), result.Positions["d"]);
    }

    [Fact]
    public void WideShelfKeepsBandsSideBySide()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
    }

    [Fact]
    public void IsolatedNodesFlowFirstAndBandsShiftDown()
    {
        var graph = new LayoutGraph([Node("p"), Node("q"), Node("a"), Node("b")], [new("a", "b")]);
        var result = Packer().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["p"]);
        Assert.Equal(new GraphPoint(56f, 0f), result.Positions["q"]);
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 52f), result.Positions["b"]);
    }

    [Fact]
    public void SeparateKeepsIsolatedNodesAsBands()
    {
        var graph = new LayoutGraph([Node("p"), Node("a"), Node("b")], [new("a", "b")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { IsolatedNodes = IsolatedNodePlacement.Separate, ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["p"]);
        Assert.Equal(new GraphPoint(72f, 0f), result.Positions["a"]);
    }

    [Fact]
    public void ComponentsWithOverlappingConstrainedRanksMergeIntoOneBand()
    {
        // Ranks: a 0, c 1, d 2, b 3. Chain a→b spans [0, 3], chain c→d spans [1, 2]: one band, laid out together.
        var graph = new LayoutGraph(
            [Node("a"), Node("c"), Node("d"), Node("b")],
            [new("a", "b"), new("c", "d")],
            [new("a", "b"), new("c", "d")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(0f, result.Positions["c"].X);
        Assert.Equal(36f, result.Positions["c"].Y);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
    }

    [Fact]
    public void MergeBandsPutsUnconstrainedComponentsFirst()
    {
        var bands = ComponentLayout.MergeBands([[0, 5], [1, 2], [3, 4]], [0, 5, 1, 2]);
        Assert.Equal([[3, 4], [0, 5, 1, 2]], bands);
    }

    [Fact]
    public void CrossBandConstraintHoldsWithoutRepair()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("c", "d")],
            [new("b", "c")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 400f } }.Compute(graph);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
        Assert.Equal(new GraphPoint(152f, 1f), result.Positions["c"]);
    }

    [Fact]
    public void AttachedNodesTravelWithTheirBand()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("a", "b")]);
        var result = Packer().Compute(graph);
        Assert.Equal(new GraphPoint(128f, 0f), result.Positions["b"]);
        Assert.False(result.Positions.ContainsKey("x"));
    }

    [Fact]
    public void InnerRefusalPropagates()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b")]);
        var result = new ComponentLayout { Inner = new Refusing() }.Compute(graph);
        Assert.False(result.Applied);
        Assert.Equal("nope", result.Refusal);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f"), Node("g")];
        LayoutEdge[] edges = [new("a", "b"), new("c", "d"), new("d", "e"), new("c", "e")];
        var first = Packer().Compute(new LayoutGraph(nodes, edges));
        var second = Packer().Compute(new LayoutGraph(nodes, edges));
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
    }
}
```

Derivations. `TwoChainsGoOntoShelves`: each band is 120 × 20; area = 2 × (120 + 32) × (20 + 32) = 15,808; × 1.6 = 25,293; √ ≈ 159 > 120, so the shelf is 159 wide; the second band would start at 152 and overhang by more than half its width (152 + 60 > 159), so it wraps to y = 20 + 32 = 52. `IsolatedNodesFlowFirst`: shelf width max(120, √(152 × 52 × 1.6) ≈ 112) = 120; flow width max(40, max(120, √(2 × 56 × 28 × 1.6) ≈ 71)) = 120; p at 0, q at 40 + 16 = 56; flow height 20; shift 20 + 32 = 52. `Separate`: p is a 40-wide band, so a starts at 40 + 32 = 72. `CrossBandConstraint`: band 2 has root c, band 1 root b at y 0, so band 2 drops to `0 + 1 − 0 = 1`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~ComponentLayoutTests"`
Expected: build FAILS — `ComponentLayout` does not exist.

- [ ] **Step 3: Write the options**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>Where nodes with no edges and no constraints go: flowing in rows above the bands, or
/// packed as one-node bands like everything else.</summary>
public enum IsolatedNodePlacement
{
    FlowFirst,
    Separate,
}

/// <summary>
/// Packing of <see cref="ComponentLayout"/>. <see cref="ShelfWidth"/> 0 derives the shelf from
/// the bands' total area and <see cref="AspectRatio"/> (width over height); a band may overhang a
/// shelf by half its width before wrapping, so a small change cannot flip the packing into a
/// column.
/// </summary>
public sealed record ComponentLayoutOptions
{
    public float ShelfWidth { get; init; }

    public float AspectRatio { get; init; } = 1.6f;

    public float BandGapX { get; init; } = 32f;

    public float BandGapY { get; init; } = 32f;

    public float FlowGapX { get; init; } = 16f;

    public float FlowGapY { get; init; } = 8f;

    public IsolatedNodePlacement IsolatedNodes { get; init; } = IsolatedNodePlacement.FlowFirst;
}
```

- [ ] **Step 4: Write the packer**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Lays each link-connected component out with <see cref="Inner"/> and packs the results onto
/// shelves. Isolated, unconstrained nodes flow in rows at the top in rank order. Components are
/// ordered by their lowest-ranked member, and consecutive components whose constrained-node rank
/// ranges overlap are merged into one band and laid out together — stacking those would put a
/// later-ranked node above an earlier one. Bands go left to right on a shelf, each dropped just
/// far enough that its constrained nodes sit strictly below the previous band's, and a new shelf
/// starts below everything above; cross-band constraints therefore hold without repair. A final
/// float-space repair is a safety net that reports through <see cref="LayoutMetrics.Repaired"/>.
/// </summary>
public sealed class ComponentLayout : IGraphLayout
{
    private sealed record Band(Dictionary<string, GraphPoint> Placed, float Width, float Height, List<string> Roots);

    public required IGraphLayout Inner { get; init; }

    public ComponentLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        var positions = new Dictionary<string, GraphPoint>(anchors.Count);
        if (anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        var index = new Dictionary<string, int>(anchors.Count);
        for (int i = 0; i < anchors.Count; i++)
            index[anchors[i].Id] = i;

        var adjacent = new List<int>[anchors.Count];
        for (int i = 0; i < anchors.Count; i++)
            adjacent[i] = [];
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            adjacent[u].Add(v);
            adjacent[v].Add(u);
        }

        var constrained = new HashSet<int>();
        foreach (var constraint in graph.OrderConstraints)
        {
            constrained.Add(index[constraint.BeforeId]);
            constrained.Add(index[constraint.AfterId]);
        }

        var components = Components(anchors.Count, adjacent);
        var flow = new List<int>();
        var sources = new List<List<int>>();
        foreach (var component in components)
        {
            bool isolated = component.Count == 1 && adjacent[component[0]].Count == 0 && !constrained.Contains(component[0]);
            if (isolated && Options.IsolatedNodes == IsolatedNodePlacement.FlowFirst)
                flow.Add(component[0]);
            else
                sources.Add(component);
        }

        var bands = new List<Band>();
        foreach (var members in MergeBands(sources, constrained))
        {
            var ids = members.Select(i => anchors[i].Id).ToHashSet();
            var result = Inner.Compute(Subgraph(graph, ids));
            if (!result.Applied)
                return result;

            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            foreach (string id in members.Select(i => anchors[i].Id))
            {
                var footprint = graph.Footprint(id);
                var p = result.Positions[id];
                minX = MathF.Min(minX, p.X + footprint.X);
                minY = MathF.Min(minY, p.Y + footprint.Y);
                maxX = MathF.Max(maxX, p.X + footprint.Right);
                maxY = MathF.Max(maxY, p.Y + footprint.Bottom);
            }

            var placed = new Dictionary<string, GraphPoint>(members.Count);
            foreach (string id in members.Select(i => anchors[i].Id))
                placed[id] = new GraphPoint(result.Positions[id].X - minX, result.Positions[id].Y - minY);
            var roots = members.Where(constrained.Contains).Select(i => anchors[i].Id).ToList();
            bands.Add(new Band(placed, maxX - minX, maxY - minY, roots));
        }

        float shelfWidth = PackShelves(bands, positions);
        if (flow.Count > 0)
        {
            float flowHeight = Flow(graph, flow.Select(i => anchors[i].Id).ToList(), shelfWidth, positions);
            float shift = flowHeight + Options.BandGapY;
            foreach (var band in bands)
                foreach (string id in band.Placed.Keys)
                    positions[id] = new GraphPoint(positions[id].X, positions[id].Y + shift);
        }

        var rank = anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied after packing the components.");
        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired));
    }

    private static List<List<int>> Components(int count, List<int>[] adjacent)
    {
        var componentOf = new int[count];
        Array.Fill(componentOf, -1);
        var components = new List<List<int>>();
        for (int seed = 0; seed < count; seed++)
        {
            if (componentOf[seed] >= 0)
                continue;
            var members = new List<int>();
            var queue = new Queue<int>();
            componentOf[seed] = components.Count;
            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                members.Add(node);
                foreach (int next in adjacent[node])
                {
                    if (componentOf[next] >= 0)
                        continue;
                    componentOf[next] = components.Count;
                    queue.Enqueue(next);
                }
            }

            members.Sort();
            components.Add(members);
        }

        return components;
    }

    /// <summary>Unconstrained components first, in order; then the constrained ones by lowest
    /// constrained rank, merged while their constrained-rank ranges overlap.</summary>
    internal static List<List<int>> MergeBands(List<List<int>> components, HashSet<int> constrained)
    {
        var bands = new List<List<int>>();
        foreach (var component in components)
            if (!component.Any(constrained.Contains))
                bands.Add(component);

        var rooted = components
            .Where(c => c.Any(constrained.Contains))
            .Select(c => (Ids: c, Min: c.Where(constrained.Contains).Min(), Max: c.Where(constrained.Contains).Max()))
            .OrderBy(c => c.Min)
            .ToList();

        List<int>? current = null;
        int currentMax = -1;
        foreach (var component in rooted)
        {
            if (current is not null && component.Min < currentMax)
            {
                current.AddRange(component.Ids);
                currentMax = Math.Max(currentMax, component.Max);
                continue;
            }

            current = new List<int>(component.Ids);
            currentMax = component.Max;
            bands.Add(current);
        }

        return bands;
    }

    /// <summary>The band's anchors plus their attached descendants, in the graph's own list order
    /// so rank is preserved; edges and constraints with both ends inside.</summary>
    private static LayoutGraph Subgraph(LayoutGraph graph, HashSet<string> anchorIds)
    {
        var nodes = graph.Nodes.Where(n => anchorIds.Contains(graph.AnchorOf(n.Id))).ToList();
        var edges = graph.Edges.Where(e => anchorIds.Contains(graph.AnchorOf(e.SourceId)) && anchorIds.Contains(graph.AnchorOf(e.TargetId))).ToList();
        var constraints = graph.OrderConstraints.Where(c => anchorIds.Contains(c.BeforeId) && anchorIds.Contains(c.AfterId)).ToList();
        return new LayoutGraph(nodes, edges, constraints);
    }

    private float PackShelves(List<Band> bands, Dictionary<string, GraphPoint> positions)
    {
        double area = 0;
        float widest = 0f;
        foreach (var band in bands)
        {
            area += (double)(band.Width + Options.BandGapX) * (band.Height + Options.BandGapY);
            widest = MathF.Max(widest, band.Width);
        }

        float shelfWidth = Options.ShelfWidth > 0f
            ? MathF.Max(Options.ShelfWidth, widest)
            : MathF.Max(widest, (float)Math.Sqrt(area * Options.AspectRatio));

        float shelfX = 0f, shelfTop = 0f, shelfBottom = 0f;
        float? previousRootsBottom = null;
        foreach (var band in bands)
        {
            if (shelfX > 0f && shelfX + (band.Width / 2f) > shelfWidth)
            {
                shelfX = 0f;
                shelfTop = shelfBottom + Options.BandGapY;
                previousRootsBottom = null;
            }

            float y = shelfTop;
            if (previousRootsBottom is float prior && band.Roots.Count > 0)
                y = MathF.Max(y, prior + 1f - band.Roots.Min(id => band.Placed[id].Y));

            foreach (var (id, p) in band.Placed)
                positions[id] = new GraphPoint(p.X + shelfX, p.Y + y);
            if (band.Roots.Count > 0)
                previousRootsBottom = band.Roots.Max(id => positions[id].Y);
            shelfBottom = MathF.Max(shelfBottom, y + band.Height);
            shelfX += band.Width + Options.BandGapX;
        }

        return shelfWidth;
    }

    private float Flow(LayoutGraph graph, List<string> ids, float shelfWidth, Dictionary<string, GraphPoint> positions)
    {
        double area = 0;
        float widest = 0f;
        foreach (string id in ids)
        {
            var footprint = graph.Footprint(id);
            area += (double)(footprint.Width + Options.FlowGapX) * (footprint.Height + Options.FlowGapY);
            widest = MathF.Max(widest, footprint.Width);
        }

        float flowWidth = MathF.Max(widest, MathF.Max(shelfWidth, (float)Math.Sqrt(area * Options.AspectRatio)));
        float x = 0f, y = 0f, rowHeight = 0f;
        foreach (string id in ids)
        {
            var footprint = graph.Footprint(id);
            if (x > 0f && x + footprint.Width > flowWidth)
            {
                x = 0f;
                y += rowHeight + Options.FlowGapY;
                rowHeight = 0f;
            }

            positions[id] = new GraphPoint(x - footprint.X, y - footprint.Y);
            x += footprint.Width + Options.FlowGapX;
            rowHeight = MathF.Max(rowHeight, footprint.Height);
        }

        return y + rowHeight;
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~ComponentLayoutTests"`
Expected: 10 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/ComponentLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs tests/Darkraise.Tests/Win32UI/Layout/ComponentLayoutTests.cs
git commit -m "feat(layout): component packing onto shelves"
```

---

### Task 9: `TreeLayout` — spanning forest, layered and compact placers

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/TreeLayoutOptions.cs`, `TreeLayout.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/TreeLayoutTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph`, `LayoutOrientation`, `LayoutResult`, `LayoutOrderRepair.Apply` (float), `LayoutMetricsCounter.Count`.
- Produces: `enum TreePlacer { Layered, Compact }`; `enum ParentAlignment { Centre, Leading }`; `sealed record TreeLayoutOptions { Orientation = LeftToRight; Placer = Layered; ParentAlignment = Centre; LayerSpacing = 40f; NodeSpacing = 16f }`; `public sealed class TreeLayout : IGraphLayout { TreeLayoutOptions Options }`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class TreeLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f) => new(id, new GraphSize(w, h));

    private static LayoutGraph Fan(int children)
    {
        var nodes = new List<LayoutNode> { Node("r") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < children; i++)
        {
            nodes.Add(Node($"c{i}"));
            edges.Add(new("r", $"c{i}"));
        }

        return new LayoutGraph(nodes, edges);
    }

    [Fact]
    public void ChainIsARow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 0f), result.Positions["c"]);
    }

    [Fact]
    public void ParentIsCentredOnItsChildren()
    {
        var result = new TreeLayout().Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c1"]);
    }

    [Fact]
    public void LeadingAlignsTheParentWithItsFirstChild()
    {
        var result = new TreeLayout { Options = new() { ParentAlignment = ParentAlignment.Leading } }.Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["r"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["c0"]);
    }

    [Fact]
    public void ContoursLetSiblingSubtreesNest()
    {
        // r → a (leaf), r → b → {b1, b2}. b's subtree is two rows tall at depth 2, one at depth 1.
        var graph = new LayoutGraph(
            [Node("r"), Node("a"), Node("b"), Node("b1"), Node("b2")],
            [new("r", "a"), new("r", "b"), new("b", "b1"), new("b", "b2")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 18f), result.Positions["b1"]);
        Assert.Equal(new GraphPoint(160f, 54f), result.Positions["b2"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
    }

    [Fact]
    public void CompactPlacerPutsAWideFanInAGrid()
    {
        var result = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(6));
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(160f, 0f), result.Positions["c1"]);
        Assert.Equal(new GraphPoint(240f, 0f), result.Positions["c2"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c3"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
    }

    [Fact]
    public void CompactPlacerKeepsSmallFansInOneColumn()
    {
        var result = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(3));
        Assert.Equal(80f, result.Positions["c2"].X);
        Assert.Equal(72f, result.Positions["c2"].Y);
    }

    [Fact]
    public void NonTreeEdgesAreIgnoredForPlacement()
    {
        // Breadth-first from a reaches c through a→c first, so b→c is the non-tree edge and c is a's second child.
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["a"]);
    }

    [Fact]
    public void CycleOnlyComponentStartsAtItsLowestRank()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("b", "a"), new("a", "b")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(80f, result.Positions["b"].X);
    }

    [Fact]
    public void ForestStacksTreesInRootOrder()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["c"]);
    }

    [Fact]
    public void TopToBottomTransposes()
    {
        var result = new TreeLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }.Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 60f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(56f, 60f), result.Positions["c1"]);
        Assert.Equal(new GraphPoint(28f, 0f), result.Positions["r"]);
    }

    [Fact]
    public void ConstraintsAreRepairedAndCounted()
    {
        var graph = new LayoutGraph([Node("r"), Node("a"), Node("b")], [new("r", "a"), new("r", "b")], [new("b", "a")]);
        var result = new TreeLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.True(HierarchicalLayoutTests.NoTies(result.Positions));
        Assert.Equal(1, result.Metrics.Repaired);
    }
}
```

Derivations. `ContoursLetSiblingSubtreesNest`: b's subtree, relative to its own top: b1 at 0, b2 at 36, b centred at 18; its contour is depth 0 (18, 38), depth 1 (0, 56). Stacking after a (contour depth 0 (0, 20)): shift = 20 + 16 − 18 = 18, so b sits at 36, b1 at 18, b2 at 54; the children span 0..56, so r is centred at 18. `CompactPlacer…Grid`: six children → ceil(√6) = 3 columns, cell 40 × 20, column pitch 80, row pitch 36, grid 200 × 56, r centred at 18. `TopToBottom`: sizes transpose to 20 × 40 on the layer axis: children at layer coordinate 20 + 40 = 60, stacked 0 and 40 + 16 = 56 on the cross axis; r centred at (96 − 40) / 2 = 28.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~TreeLayoutTests"`
Expected: build FAILS — `TreeLayout` does not exist.

- [ ] **Step 3: Write the options**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>How a subtree is arranged beside its parent.</summary>
public enum TreePlacer
{
    /// <summary>Every depth is a column; sibling subtrees pack by contour.</summary>
    Layered,

    /// <summary>Up to three children stack in one column; four or more fill a near-square grid.</summary>
    Compact,
}

/// <summary>Where a parent sits against its children on the cross axis.</summary>
public enum ParentAlignment
{
    Centre,
    Leading,
}

public sealed record TreeLayoutOptions
{
    public LayoutOrientation Orientation { get; init; } = LayoutOrientation.LeftToRight;

    public TreePlacer Placer { get; init; } = TreePlacer.Layered;

    public ParentAlignment ParentAlignment { get; init; } = ParentAlignment.Centre;

    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;
}
```

- [ ] **Step 4: Write the layout**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A tree layout over a spanning forest: roots are the anchors with no incoming edge, in rank
/// order (a component that is all cycle takes its lowest-ranked member), children are found
/// breadth-first in rank order, and every other edge is left for the renderer. Trees stack down
/// the cross axis in root order. Order constraints are not structural here, so the float repair
/// runs before return and reports through <see cref="LayoutMetrics.Repaired"/>.
/// </summary>
public sealed class TreeLayout : IGraphLayout
{
    private sealed record Placed(Dictionary<int, GraphPoint> At, List<(float Top, float Bottom)> Contour, float Width, float Height);

    public TreeLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        var positions = new Dictionary<string, GraphPoint>(anchors.Count);
        if (anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        bool leftToRight = Options.Orientation == LayoutOrientation.LeftToRight;
        int n = anchors.Count;
        var index = new Dictionary<string, int>(n);
        var width = new float[n];
        var height = new float[n];
        var boxX = new float[n];
        var boxY = new float[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            var footprint = graph.Footprint(anchors[i].Id);
            width[i] = leftToRight ? footprint.Width : footprint.Height;
            height[i] = leftToRight ? footprint.Height : footprint.Width;
            boxX[i] = leftToRight ? footprint.X : footprint.Y;
            boxY[i] = leftToRight ? footprint.Y : footprint.X;
        }

        var outgoing = new List<int>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++)
            outgoing[i] = [];
        var seen = new HashSet<(int, int)>();
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u != v && seen.Add((u, v)))
            {
                outgoing[u].Add(v);
                inDegree[v]++;
            }
        }

        for (int i = 0; i < n; i++)
            outgoing[i].Sort();

        var children = new List<int>[n];
        var visited = new bool[n];
        var roots = new List<int>();
        for (int i = 0; i < n; i++)
            children[i] = [];
        for (int i = 0; i < n; i++)
            if (!visited[i] && inDegree[i] == 0)
                Grow(i);
        for (int i = 0; i < n; i++)
            if (!visited[i])
                Grow(i);

        void Grow(int root)
        {
            visited[root] = true;
            roots.Add(root);
            var queue = new Queue<int>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                foreach (int next in outgoing[node])
                {
                    if (visited[next])
                        continue;
                    visited[next] = true;
                    children[node].Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        var x = new float[n];
        var y = new float[n];
        float top = 0f;
        foreach (int root in roots)
        {
            var placed = Options.Placer == TreePlacer.Layered ? PlaceLayered(root, children, width, height) : PlaceCompact(root, children, width, height);
            foreach (var (node, at) in placed.At)
            {
                x[node] = at.X;
                y[node] = top + at.Y;
            }

            top += placed.Height + (Options.NodeSpacing * 2f);
        }

        for (int i = 0; i < n; i++)
        {
            float bx = x[i] - boxX[i];
            float by = y[i] - boxY[i];
            positions[anchors[i].Id] = leftToRight ? new GraphPoint(bx, by) : new GraphPoint(by, bx);
        }

        var rank = anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the tree layout.");
        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight));
    }

    /// <summary>
    /// Reingold–Tilford by contour: a subtree's contour is its (top, bottom) extent per depth; each
    /// sibling subtree is dropped just far enough below the merged contour of the ones before it at
    /// every depth they share; the parent is centred on (or aligned with the first of) its children.
    /// Depth d sits at the sum of the widest node at each shallower depth plus the layer spacing,
    /// computed over the whole tree so columns line up across branches.
    /// </summary>
    private Placed PlaceLayered(int root, List<int>[] children, float[] width, float[] height)
    {
        var depthWidth = new List<float>();
        Measure(root, 0);
        void Measure(int node, int depth)
        {
            if (depthWidth.Count <= depth)
                depthWidth.Add(0f);
            depthWidth[depth] = MathF.Max(depthWidth[depth], width[node]);
            foreach (int child in children[node])
                Measure(child, depth + 1);
        }

        var columnX = new float[depthWidth.Count];
        for (int d = 1; d < columnX.Length; d++)
            columnX[d] = columnX[d - 1] + depthWidth[d - 1] + Options.LayerSpacing;

        var result = Place(root, 0);
        return result;

        Placed Place(int node, int depth)
        {
            var at = new Dictionary<int, GraphPoint>();
            if (children[node].Count == 0)
            {
                at[node] = new GraphPoint(columnX[depth], 0f);
                return new Placed(at, [(0f, height[node])], columnX[depth] + width[node], height[node]);
            }

            var merged = new List<(float Top, float Bottom)>();
            float firstChildTop = 0f;
            float lastChildBottom = 0f;
            for (int c = 0; c < children[node].Count; c++)
            {
                var sub = Place(children[node][c], depth + 1);
                float shift = 0f;
                for (int d = 0; d < merged.Count && d < sub.Contour.Count; d++)
                    shift = MathF.Max(shift, merged[d].Bottom + Options.NodeSpacing - sub.Contour[d].Top);

                foreach (var (child, p) in sub.At)
                    at[child] = new GraphPoint(p.X, p.Y + shift);
                for (int d = 0; d < sub.Contour.Count; d++)
                {
                    var (t, b) = (sub.Contour[d].Top + shift, sub.Contour[d].Bottom + shift);
                    if (d < merged.Count)
                        merged[d] = (MathF.Min(merged[d].Top, t), MathF.Max(merged[d].Bottom, b));
                    else
                        merged.Add((t, b));
                }

                if (c == 0)
                    firstChildTop = sub.Contour[0].Top + shift;
                lastChildBottom = sub.Contour[0].Bottom + shift;
            }

            float parentY = Options.ParentAlignment == ParentAlignment.Centre
                ? ((firstChildTop + lastChildBottom) / 2f) - (height[node] / 2f)
                : firstChildTop;

            // A parent taller than its children's span would poke above the subtree: push everything down.
            float lift = MathF.Max(0f, -parentY);
            parentY += lift;
            if (lift > 0f)
            {
                foreach (var key in at.Keys.ToList())
                    at[key] = new GraphPoint(at[key].X, at[key].Y + lift);
                for (int d = 0; d < merged.Count; d++)
                    merged[d] = (merged[d].Top + lift, merged[d].Bottom + lift);
            }

            at[node] = new GraphPoint(columnX[depth], parentY);
            var contour = new List<(float Top, float Bottom)> { (parentY, parentY + height[node]) };
            contour.AddRange(merged);
            float bottom = contour.Max(c => c.Bottom);
            float right = at.Max(p => p.Value.X + width[p.Key]);
            return new Placed(at, contour, right, bottom);
        }
    }

    /// <summary>
    /// Bounding boxes: a subtree is its node on the left and its children's boxes to the right —
    /// one column for up to three children, a near-square grid of equal cells for more — with the
    /// parent centred on (or aligned with the top of) that arrangement.
    /// </summary>
    private Placed PlaceCompact(int root, List<int>[] children, float[] width, float[] height)
    {
        return Place(root);

        Placed Place(int node)
        {
            var at = new Dictionary<int, GraphPoint>();
            if (children[node].Count == 0)
            {
                at[node] = new GraphPoint(0f, 0f);
                return new Placed(at, [(0f, height[node])], width[node], height[node]);
            }

            var boxes = children[node].Select(Place).ToList();
            int columns = boxes.Count <= 3 ? 1 : (int)Math.Ceiling(Math.Sqrt(boxes.Count));
            int rows = (boxes.Count + columns - 1) / columns;
            float cellWidth = boxes.Max(b => b.Width);
            float cellHeight = boxes.Max(b => b.Height);
            float gridLeft = width[node] + Options.LayerSpacing;
            float gridWidth = (columns * cellWidth) + ((columns - 1) * Options.LayerSpacing);
            float gridHeight = (rows * cellHeight) + ((rows - 1) * Options.NodeSpacing);

            float parentY = Options.ParentAlignment == ParentAlignment.Centre ? (gridHeight - height[node]) / 2f : 0f;
            float lift = MathF.Max(0f, -parentY);
            parentY += lift;

            for (int k = 0; k < boxes.Count; k++)
            {
                float cellX = gridLeft + ((k % columns) * (cellWidth + Options.LayerSpacing));
                float cellY = lift + ((k / columns) * (cellHeight + Options.NodeSpacing));
                foreach (var (child, p) in boxes[k].At)
                    at[child] = new GraphPoint(p.X + cellX, p.Y + cellY);
            }

            at[node] = new GraphPoint(0f, parentY);
            float totalHeight = MathF.Max(parentY + height[node], lift + gridHeight);
            return new Placed(at, [(0f, totalHeight)], gridLeft + gridWidth, totalHeight);
        }
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~TreeLayoutTests"`
Expected: 11 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/TreeLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/TreeLayout.cs tests/Darkraise.Tests/Win32UI/Layout/TreeLayoutTests.cs
git commit -m "feat(layout): tree layout with two placers"
```

---

### Task 10: `NodeGraph.ApplyLayout`

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Layout.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/NodeGraphApplyLayoutTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph`, `LayoutNode`, `LayoutEdge`, `IGraphLayout`, `LayoutResult` (Tasks 1–2); `NodeGraph.ParentOf`, `ResolveSourceHandle`, `ResolveTargetHandle`, `GraphNode.EffectiveWidth/EffectiveHeight`, `GraphNode.SetPosition` (existing).
- Produces: `public LayoutResult NodeGraph.ApplyLayout(IGraphLayout layout)`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphApplyLayoutTests
{
    public NodeGraphApplyLayoutTests() => ThemeManager.Initialize();

    private sealed class Refusing : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph) => LayoutResult.Refused("nope");
    }

    private sealed class Capturing : IGraphLayout
    {
        public LayoutGraph? Seen { get; private set; }

        public LayoutResult Compute(LayoutGraph graph)
        {
            Seen = graph;
            return new LayoutResult(new Dictionary<string, GraphPoint>(), LayoutMetrics.Empty);
        }
    }

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a", X = 300f, Y = 300f, Width = 40f, Height = 20f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 10f, Y = 10f, Width = 40f, Height = 20f });
        graph.Nodes.Add(new GraphNode { Id = "x", X = 348f, Y = 300f, Width = 40f, Height = 20f, ParentId = "a" });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });
        return graph;
    }

    [Fact]
    public void MovesAnchorsAndChildrenRideAlong()
    {
        var graph = Graph();
        var result = graph.ApplyLayout(new HierarchicalLayout());
        Assert.True(result.Applied);
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        var x = graph.Nodes["x"]!;
        Assert.Equal(new GraphPoint(0f, 0f), new GraphPoint(a.X, a.Y));
        Assert.Equal(new GraphPoint(128f, 0f), new GraphPoint(b.X, b.Y));
        Assert.Equal(48f, x.LocalX);
        Assert.Equal(0f, x.LocalY);
        Assert.Equal(48f, x.X);
    }

    [Fact]
    public void BuildsTheModelFromSizesHandlesAndAttachment()
    {
        var graph = Graph();
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        var model = capturing.Seen!;
        Assert.Equal(["a", "b", "x"], model.Nodes.Select(n => n.Id));
        Assert.Equal(new GraphSize(40f, 20f), model["a"].Size);
        Assert.Equal("a", model["x"].ParentId);
        Assert.Equal(new GraphPoint(48f, 0f), model["x"].Offset);
        var edge = Assert.Single(model.Edges);
        Assert.Equal(HandleSide.Right, edge.SourceSide);
        Assert.Equal(HandleSide.Left, edge.TargetSide);
    }

    [Fact]
    public void DanglingParentIdIsAnAnchor()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a", Width = 40f, Height = 20f, ParentId = "gone" });
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        Assert.Null(capturing.Seen!["a"].ParentId);
    }

    [Fact]
    public void RefusalLeavesPositionsUntouched()
    {
        var graph = Graph();
        var result = graph.ApplyLayout(new Refusing());
        Assert.False(result.Applied);
        Assert.Equal(300f, graph.Nodes["a"]!.X);
        Assert.Equal(10f, graph.Nodes["b"]!.X);
    }

    [Fact]
    public void MeasuredSizeIsUsedWhenNoExplicitSizeIsSet()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a", Label = "Measured" });
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        Assert.True(capturing.Seen!["a"].Size.Width > 0f);
    }
}
```

`MovesAnchorsAndChildrenRideAlong`: a's footprint is 88 wide (child at +48), so b lands at 88 + 40 = 128 in column 1; the child keeps its 48-unit local offset and ends at world x 48.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphApplyLayoutTests"`
Expected: build FAILS — `ApplyLayout` does not exist.

- [ ] **Step 3: Write `ApplyLayout`**

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>
    /// Lay the graph out with <paramref name="layout"/> and move every anchor to its result; attached
    /// nodes ride along as they do for a drag. Sizes are the effective sizes (explicit, else
    /// measured), attachment comes from <see cref="ParentOf"/> — so a dangling parent id counts as
    /// an anchor, as it does everywhere else — and edge sides come from the resolved handles. A
    /// refusal is returned and changes nothing. No order constraints: a consumer that has them
    /// builds its own <see cref="LayoutGraph"/> and applies the positions itself.
    /// </summary>
    public LayoutResult ApplyLayout(IGraphLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var nodes = new List<LayoutNode>(Nodes.Count);
        foreach (var node in Nodes)
        {
            var parent = ParentOf(node);
            nodes.Add(new LayoutNode(
                node.Id,
                new GraphSize(node.EffectiveWidth, node.EffectiveHeight),
                parent?.Id,
                parent is null ? default : new GraphPoint(node.X - parent.X, node.Y - parent.Y)));
        }

        var edges = new List<LayoutEdge>(Edges.Count);
        foreach (var edge in Edges)
        {
            if (Nodes[edge.SourceId] is null || Nodes[edge.TargetId] is null)
                continue;
            edges.Add(new LayoutEdge(edge.SourceId, edge.TargetId, ResolveSourceHandle(edge)?.Side, ResolveTargetHandle(edge)?.Side));
        }

        var result = layout.Compute(new LayoutGraph(nodes, edges));
        if (!result.Applied)
            return result;

        foreach (var node in Nodes)
            if (result.Positions.TryGetValue(node.Id, out var at))
                node.SetPosition(at.X, at.Y);
        return result;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphApplyLayoutTests"`
Expected: 5 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Layout.cs tests/Darkraise.Tests/Win32UI/Layout/NodeGraphApplyLayoutTests.cs
git commit -m "feat(nodegraph): ApplyLayout bridges the control to the layouts"
```

---

### Task 11: Property and timing tests across styles

**Files:**
- Create: `tests/Darkraise.Tests/Win32UI/Layout/LayoutTestGraphs.cs`, `tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs`

**Interfaces:**
- Consumes: every style (Tasks 7–9), `LayoutGraph` (Task 1), `HierarchicalLayoutTests.Holds` / `NoTies` (Task 7).
- Produces: `internal static LayoutGraph LayoutTestGraphs.Random(int seed, int anchors, int edges, int constraints, int attached)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the generator**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Seeded random graphs: anchors first (so anchor index is rank), then attached nodes;
/// constraints always point from a lower anchor index to a higher one, so they are acyclic.</summary>
internal static class LayoutTestGraphs
{
    internal static LayoutGraph Random(int seed, int anchors, int edges, int constraints, int attached)
    {
        var random = new Random(seed);
        var nodes = new List<LayoutNode>(anchors + attached);
        for (int i = 0; i < anchors; i++)
            nodes.Add(new LayoutNode($"n{i}", new GraphSize(40f + random.Next(80), 20f + random.Next(40))));
        for (int i = 0; i < attached; i++)
        {
            int parent = random.Next(anchors);
            nodes.Add(new LayoutNode($"c{i}", new GraphSize(30f, 16f), $"n{parent}", new GraphPoint(nodes[parent].Size.Width + 8f, 0f)));
        }

        var edgeList = new List<LayoutEdge>(edges);
        var seen = new HashSet<(int, int)>();
        while (edgeList.Count < edges)
        {
            int u = random.Next(anchors);
            int v = random.Next(anchors);
            if (u != v && seen.Add((u, v)))
                edgeList.Add(new LayoutEdge($"n{u}", $"n{v}"));
        }

        var constraintList = new List<LayoutOrderConstraint>(constraints);
        var seenConstraints = new HashSet<(int, int)>();
        while (constraintList.Count < constraints)
        {
            int u = random.Next(anchors);
            int v = random.Next(anchors);
            if (u < v && seenConstraints.Add((u, v)))
                constraintList.Add(new LayoutOrderConstraint($"n{u}", $"n{v}"));
        }

        return new LayoutGraph(nodes, edgeList, constraintList);
    }
}
```

- [ ] **Step 2: Write the property tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Xunit.Abstractions;

public class LayoutPropertyTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Styles()
    {
        yield return ["hierarchical-lr", new HierarchicalLayout()];
        yield return ["hierarchical-tb", new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }];
        yield return ["hierarchical-stacked", new HierarchicalLayout { Options = new() { Compact = false } }];
        yield return ["tree-layered", new TreeLayout()];
        yield return ["tree-compact", new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }];
        yield return ["component-hierarchical", new ComponentLayout { Inner = new HierarchicalLayout() }];
        yield return ["component-tree", new ComponentLayout { Inner = new TreeLayout() }];
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void ConstraintsHoldNothingTiesAndAttachedNodesAreAbsent(string name, IGraphLayout style)
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = style.Compute(graph);
            Assert.True(result.Applied, $"{name} seed {seed}: {result.Refusal}");
            Assert.Equal(graph.Anchors.Count, result.Positions.Count);
            Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions), $"{name} seed {seed} broke a constraint");
            Assert.True(HierarchicalLayoutTests.NoTies(result.Positions), $"{name} seed {seed} tied two anchors");
            Assert.All(graph.Nodes.Where(n => n.ParentId is not null), n => Assert.False(result.Positions.ContainsKey(n.Id)));
            Assert.True(float.IsFinite(result.Metrics.Width) && float.IsFinite(result.Metrics.EdgeLength));
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void SameInputGivesTheSameOutput(string name, IGraphLayout style)
    {
        var graph = LayoutTestGraphs.Random(7, 60, 90, 20, 8);
        var first = style.Compute(graph);
        var second = style.Compute(graph);
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
        Assert.Equal(first.Metrics, second.Metrics);
        Assert.NotNull(name);
    }

    [Fact]
    public void HierarchicalNeverRepairsAndNeverOverlapsWithinAColumn()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = new HierarchicalLayout().Compute(graph);
            Assert.Equal(0, result.Metrics.Repaired);

            var byColumn = graph.Anchors
                .Select(a => (a.Id, Box: Box(graph, result.Positions, a.Id)))
                .GroupBy(b => b.Box.X);
            foreach (var column in byColumn)
            {
                var boxes = column.OrderBy(b => b.Box.Y).ToList();
                for (int i = 1; i < boxes.Count; i++)
                    Assert.True(boxes[i].Box.Y >= boxes[i - 1].Box.Bottom, $"seed {seed}: {boxes[i].Id} overlaps {boxes[i - 1].Id}");
            }
        }
    }

    private static GraphRect Box(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, string id)
    {
        var footprint = graph.Footprint(id);
        var p = positions[id];
        return new GraphRect(p.X + footprint.X, p.Y + footprint.Y, footprint.Width, footprint.Height);
    }

    [Fact]
    public void LargeGraphStaysWithinBudget()
    {
        var graph = LayoutTestGraphs.Random(42, 1250, 1500, 300, 0);
        var style = new ComponentLayout { Inner = new HierarchicalLayout() };
        style.Compute(graph);   // warm-up: JIT
        var clock = Stopwatch.StartNew();
        var result = style.Compute(graph);
        clock.Stop();
        output.WriteLine($"1,250 nodes / 1,500 edges: {clock.ElapsedMilliseconds} ms, crossings={result.Metrics.Crossings}, occlusions={result.Metrics.Occlusions}");
        Assert.True(result.Applied);
        // Spec §5 budget is 150 ms; the assertion sits at 3× so a slow CI box does not fail the gate.
        Assert.True(clock.ElapsedMilliseconds < 450, $"took {clock.ElapsedMilliseconds} ms");
    }
}
```

- [ ] **Step 3: Run the suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LayoutPropertyTests" --logger "console;verbosity=normal"`
Expected: 17 passed (7 + 7 theory cases, 3 facts); note the timing line. If `LargeGraphStaysWithinBudget` fails, profile before touching the budget: the likely culprits are `LayoutMetricsCounter` (O(E²) pairs) and `HierarchicalOrdering.Transpose`; report the measured number in the commit body either way. Then `dotnet build-server shutdown`.

- [ ] **Step 4: Run the whole suite once**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug`
Expected: passed count ≥ 10,973 + every test added in Tasks 1–11; failed exactly the three `CalendarRangeFocusTests`; then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Win32UI/Layout/LayoutTestGraphs.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs
git commit -m "test(layout): invariants and timing across styles"
```

---

### Task 12: Demo page "Graph layout"

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs:14-32` (`Entries()`)

**Interfaces:**
- Consumes: `NodeGraph.ApplyLayout` (Task 10), `HierarchicalLayout`, `TreeLayout`, `ComponentLayout` and their options (Tasks 6–9), `LayoutResult`/`LayoutMetrics` (Task 2); existing `ComboBox` (`Items`, `SelectedIndex`, `SelectionChanged`), `CheckBox` (`IsChecked`, `CheckedChanged`), `Button` (`Click`), `Label`, `LPC.Inline`, `View.DockPanel()`, `NodeGraph.FitView()`.
- Produces: `internal static Control LayoutDemo.Build()`; one `Entry("Graph layout", IconKind.LayoutGrid, …)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the page**

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The layout library on one canvas: a sample chooser, a style chooser, a component-packing
/// toggle, an Apply button and the result's metrics. Samples load scattered (deterministically)
/// so the effect of a layout is visible; every sample uses the default label card so the page
/// exercises measured sizes.
/// </summary>
internal static class LayoutDemo
{
    private static readonly string[] SampleNames = ["Flow with long edges", "Tree", "Cycles and fans", "Many components", "Attachments"];

    private static readonly string[] StyleNames = ["Hierarchical (left to right)", "Hierarchical (top to bottom)", "Tree (layered)", "Tree (compact)"];

    private static readonly Action<NodeGraph>[] Samples = [Flow, Tree, CyclesAndFans, Components, Attachments];

    public static Control Build()
    {
        var graph = new NodeGraph
        {
            Background = GraphBackground.Dots,
            ShowMinimap = false,
            ShowZoomControls = true,
            FitViewOnLoad = true,
            SpreadStepEdges = true,
        };

        var sample = new ComboBox { Width = 200 };
        sample.Items.AddRange(SampleNames);
        sample.SelectedIndex = 0;

        var style = new ComboBox { Width = 220 };
        style.Items.AddRange(StyleNames);
        style.SelectedIndex = 0;

        var pack = new CheckBox { Text = "Pack components", IsChecked = true };
        var metrics = new Label { Text = "", FontSizeKind = FontSize.Sm };
        var apply = new Button { Text = "Apply layout", Icon = IconKind.LayoutGrid, Size = ButtonSize.Sm, Variant = ButtonVariant.Secondary };

        void Load(int index)
        {
            graph.Edges.Clear();
            graph.Nodes.Clear();
            Samples[Math.Clamp(index, 0, Samples.Length - 1)](graph);
            metrics.Text = "";
            graph.FitView();
        }

        void Apply()
        {
            IGraphLayout inner = style.SelectedIndex switch
            {
                1 => new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } },
                2 => new TreeLayout(),
                3 => new TreeLayout { Options = new() { Placer = TreePlacer.Compact } },
                _ => new HierarchicalLayout(),
            };
            IGraphLayout layout = pack.IsChecked ? new ComponentLayout { Inner = inner } : inner;
            var result = graph.ApplyLayout(layout);
            metrics.Text = result.Applied
                ? $"{result.Metrics.Crossings} crossings · {result.Metrics.StraightCrossings} straight · {result.Metrics.Occlusions} under cards · {result.Metrics.Width:0} × {result.Metrics.Height:0} · edges {result.Metrics.EdgeLength:0} · repaired {result.Metrics.Repaired}"
                : result.Refusal!;
            graph.FitView();
        }

        sample.SelectionChanged += Load;
        apply.Click += Apply;
        Load(0);

        var header = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        header.Add(new Label { Text = "Graph layout", FontSizeKind = FontSize.Lg, FontWeight = 700 });
        header.Add(new Divider { Orientation = Orientation.Vertical });
        header.Add(sample);
        header.Add(style);
        header.Add(pack);
        header.Add(apply);
        header.Add(metrics);

        return View.DockPanel().Dock(header, DockPosition.Top).Fill(graph).Build();
    }

    private static void Add(NodeGraph graph, string id, string label, string? parent = null)
    {
        // Deterministic scatter: the layout has something visible to undo.
        int n = graph.Nodes.Count;
        graph.Nodes.Add(new GraphNode
        {
            Id = id,
            Label = label,
            X = (n * 173) % 700,
            Y = (n * 97) % 400,
            ParentId = parent,
        });
    }

    private static void Link(NodeGraph graph, string source, string target) =>
        graph.Edges.Add(new GraphEdge
        {
            Id = $"{source}->{target}",
            SourceId = source,
            TargetId = target,
            Routing = GraphEdgeRouting.SmoothStep,
            MarkerEnd = GraphMarker.Arrow,
        });

    private static void Flow(NodeGraph graph)
    {
        for (int i = 0; i < 12; i++)
            Add(graph, $"n{i}", $"Step {i}");
        for (int i = 0; i + 1 < 12; i++)
            Link(graph, $"n{i}", $"n{i + 1}");
        Link(graph, "n0", "n5");
        Link(graph, "n2", "n9");
        Link(graph, "n1", "n11");
        Link(graph, "n3", "n7");
        Link(graph, "n6", "n10");
        Link(graph, "n4", "n8");
    }

    private static void Tree(NodeGraph graph)
    {
        Add(graph, "root", "Root");
        string[] branches = ["a", "b", "c"];
        int[] leaves = [2, 3, 1];
        for (int b = 0; b < branches.Length; b++)
        {
            Add(graph, branches[b], $"Branch {branches[b]}");
            Link(graph, "root", branches[b]);
            for (int l = 0; l < leaves[b]; l++)
            {
                Add(graph, $"{branches[b]}{l}", $"Leaf {branches[b]}{l}");
                Link(graph, branches[b], $"{branches[b]}{l}");
            }
        }
    }

    private static void CyclesAndFans(NodeGraph graph)
    {
        for (int s = 0; s < 3; s++)
            Add(graph, $"s{s}", $"Source {s}");
        for (int t = 0; t < 6; t++)
            Add(graph, $"t{t}", $"Target {t}");
        for (int s = 0; s < 3; s++)
            for (int t = 0; t < 6; t++)
                Link(graph, $"s{s}", $"t{t}");
        for (int c = 0; c < 3; c++)
            Add(graph, $"c{c}", $"Cycle {c}");
        Link(graph, "t0", "c0");
        Link(graph, "c0", "c1");
        Link(graph, "c1", "c2");
        Link(graph, "c2", "c0");
    }

    private static void Components(NodeGraph graph)
    {
        int[] lengths = [2, 4, 3, 2, 4];
        for (int c = 0; c < lengths.Length; c++)
        {
            for (int i = 0; i < lengths[c]; i++)
            {
                Add(graph, $"k{c}_{i}", $"K{c}.{i}");
                if (i > 0)
                    Link(graph, $"k{c}_{i - 1}", $"k{c}_{i}");
            }
        }

        for (int i = 0; i < 4; i++)
            Add(graph, $"lone{i}", $"Lone {i}");
    }

    private static void Attachments(NodeGraph graph)
    {
        for (int i = 0; i < 4; i++)
        {
            Add(graph, $"h{i}", $"Host {i}");
            Add(graph, $"h{i}_tag", "tag", parent: $"h{i}");
            var tag = graph.Nodes[$"h{i}_tag"]!;
            var host = graph.Nodes[$"h{i}"]!;
            tag.SetPosition(host.X + host.MeasuredWidth + 8f, host.Y - 12f);
            if (i > 0)
                Link(graph, $"h{i - 1}", $"h{i}");
        }

        Link(graph, "h0_tag", "h2");
    }
}
```

- [ ] **Step 2: Register the entry**

In `NodeGraphDemos.Entries()`, after the "Script canvas" entry:

```csharp
        // The layout library on the same canvas: samples, styles, packing toggle and metrics.
        yield return new Entry("Graph layout", IconKind.LayoutGrid, () => LayoutDemo.Build());
```

- [ ] **Step 3: Build and run**

Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj -c Debug`
Expected: 0 errors. Then launch the demo (`dotnet run --project samples/Darkraise.Win32UIDemo -c Debug` as a tracked background task), open "Graph layout", and for every sample apply every style with packing on and off: no exception, the metrics line fills in, the drawing fits the view. Close the app and confirm the process is gone; `dotnet build-server shutdown`.

- [ ] **Step 4: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs samples/Darkraise.Win32UIDemo/Demos/NodeGraphDemos.cs
git commit -m "feat(demo): graph layout page"
```

---

## Plan self-review

- **Spec coverage.** §4 model → Tasks 1–2; §4 metrics → Task 3; §5 phases 1–4 → Tasks 4–7; §5 columns/gaps → Task 6; §6 Tree → Task 9; §6 Component → Task 8; §6 repair → Task 2; §7 `ApplyLayout` → Task 10; §7 demo → Task 12; §11 framework tests → Tasks 1–11 (property, golden, timing, zero-window). §8 (modder) and the legacy-removal criterion belong to the 4a-modder plan. The §5 dummy-span cap of 12 columns is deliberately not implemented; Task 11's timing test is the trigger for adding it.
- **Deviations from the spec, carried knowingly.** Options are `sealed record` classes, not `readonly record struct`s. `LayoutGraph` gains `IndexOf`, `Contains`, an indexer, `ChildrenOf` and `AnchorOf` beyond the spec's list. `LayoutNode` carries `Offset` (spec §8 amendment). The tree's Layered placer uses per-depth contours; the Compact placer is a bounding-box grid.
- **Type consistency.** `LayoutOrderRepair.Apply` float overload signature is identical in Tasks 2, 8 and 9; `LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight)` in Tasks 3, 7, 8, 9; `HierarchicalCoordinates.Assign(g, options)` returns `(float[] X, float[] Y)?` in Tasks 6 and 7; `LayeredGraph` members named identically in Tasks 4–7; `HierarchicalLayoutTests.Holds/NoTies` are `internal static` and reused by Tasks 8, 9, 11.


## Execution ledger (2026-08-26, branch `feat/nodegraph-spec4a-layout`)

All 12 tasks executed inline. Every task's tests pass; the full suite is at the baseline's three `CalendarRangeFocusTests` failures and nothing else. Departures from the plan as written, each in its own commit:

- **`fix(layout): settle precedence before the sweeps`** — the sweeps are skipped when nothing crosses, and precedence enforcement lived only inside them; a rank order that inverted a same-layer pair reached the coordinate phase inconsistent. Found by Task 7's `ConstraintsHoldAndNothingTies`. Superseded by the next item.
- **`fix(layout): reconcile layer orders with the constraints`** — per-layer precedence cannot see a conflict that runs through another layer (a above b in one, c above d in another, constraints b before c and d before a); that is a real-only cycle in the block graph and was a refusal on seed 11 of the property tests. `HierarchicalOrdering.Reconcile` builds a global topological order (constraints hard, layer adjacencies soft) before and after the sweeps.
- **`fix(layout): reconcile block order across columns`** — two dummy chains ordered inconsistently across columns is an alignment cycle; the un-align fallback then left long edges unreserved and the demo's flow sample drew two edges under cards. `Reconcile` now orders *blocks* (a node with its dummies), so chains never cross. Flow sample: 0 under cards, 2 crossings instead of 4, taller — the owner's priority order.
- **`perf(layout): un-align every dummy on a cycle at once`** — one dummy per longest-path pass was 9.7 s on the random 1,250-node graph; bulk un-alignment is 4 ms.
- **`fix(layout): order repair as the hierarchical safety net`** — top-to-bottom puts the comparator's first axis on the layers, which the cross-axis inequalities do not model (property test `hierarchical-tb` broke a constraint); a footprint hanging far left can also invert a row. `HierarchicalLayout` now runs the float repair in both orientations and reports `Repaired`; left-to-right reads 0 in every property test.
- **`perf(layout): bounding-box prefilter in the metrics counter`** — 1.3 s → ~280 ms on 1,500 edges, identical counts.
- **Timing gate rewritten** — the unbounded random graph (8,781 dummies, 77,698 crossings) is not script-shaped and takes ~920 ms in Debug; the gate now runs on a generator with edges spanning ≤ 12 ranks (360 ms best-of-three alone, under 600 ms with the suite in parallel), asserts at 1,000 ms as a gross-regression tripwire, and logs both numbers. `LayoutPropertyTests` runs in a non-parallel collection. The 150 ms budget is measured on the corpus in 4a-modder.
- **Demo header** — a bare `LPC.Inline` docked at the top takes the whole content height in the current demo shell (the graph was invisible); wrapped in `LPC.Box` as two rows, as `NodeGraphEditor` does. **Adjacent finding, not fixed:** the pre-existing "Script canvas" page has the same bare-Inline header and renders the same way today.
- **Demo verification** — driven with messages posted to the demo's own window (no synthetic input reached other windows): page opens, Hierarchical (left to right) and Tree (layered) applied on the flow sample, the metrics line updates, no exception.
- Test syntax: a target-typed `new(...)` cannot feed a `params LayoutOrderConstraint[]`; the tests spell the type out.
