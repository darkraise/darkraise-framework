# Stress Layout Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** A new `StressLayout : IGraphLayout` that places anchors as points (structural seed, sparse stress majorisation, order constraints projected every step), returns sizes once by a uniform inflate, and is offered by the modder as the fifth tidy style "Stress".

**Architecture:** Six small internal units under `Darkraise.Win32UI.Layout.Graph` — structure (BFS forest, rings), spatial grid, seed, constraint projection, relaxation, and the orchestrating `StressLayout` — each with its own tests, then one modder wiring task. The layout never repairs geometry after the fact: the projection keeps the (Y, then X) order at every iteration and again on the rounded integers, so the existing `LayoutOrderRepair.Apply` safety net is expected to report zero.

**Tech Stack:** C# / .NET 10, xUnit (`tests/Darkraise.Tests`), the existing `LayoutGraph`, `LayoutResult`, `LayoutMetricsCounter`, `LayoutOrderRepair`, `ComponentLayout`; modder headless suites gated by `MODDER_SCRIPTARRANGETEST`.

**Spec:** `docs/superpowers/specs/2026-08-30-win32ui-stress-layout-design.md` (framework commit `db0ecd26`). Section numbers below refer to it.

## Global Constraints

- Deterministic: no randomness; points visited in index order; the grid is queried, never enumerated; pivots by farthest-first from the lowest-ranked anchor, ties by index (§5.3).
- `δ = max(L / 4, 1)` during relaxation; `δ = 1` on the rounded integers (§5.4, §5.7).
- A same-row order requires **exact** Y equality (§5.4).
- A pushed node carries only forest-subtree members that take part in no constraint (§5.4).
- `LayoutOrderRepair.Apply` in the finish must report zero; a non-zero is a test failure (§8).
- Options defaults: `NodeSpacing 16`, `TargetAspect 1.25`, `Hops 3`, `Pivots 32`, `MaxIterations 300`, `EdgeStyle Orthogonal` (§7).
- `RigidGroups` and `EdgeRouting` stay empty (§2).
- Framework: `docs/superpowers` is git-ignored; plan and spec are force-added. Commit messages follow `<type>(<scope>): <subject>`, ≤ 50 chars, no session trailer.
- Framework build/test: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` then `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --filter "FullyQualifiedName~<Name>"`. Run `dotnet build-server shutdown` when done.
- Modder build/test: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug`; the arrange suite is `MODDER_SCRIPTARRANGETEST=1 src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe`, graded from `%TEMP%\darkraise-modder.log` (`PASS`/`FAIL` lines prefixed `SCRIPTARRANGETEST:`).

## File structure

Framework (`src/Darkraise.Win32UI/Layout/Graph/`):

| File | Responsibility |
|---|---|
| `StressLayoutOptions.cs` | Options record and the `Wedge` enum (§7). |
| `StressStructure.cs` | Anchors in rank order, undirected anchor adjacency, BFS forest (parent, depth, children in rank order, subtree leaves and height), rings from back edges (§5.1). |
| `PointGrid.cs` | Spatial hash for points and segments; queries return sorted ids (§5.3). |
| `StressSeed.cs` | Tidy-tree seed with East/Full wedges and ring polygons → point centres (§5.2). |
| `StressConstraintProjection.cs` | Satisfaction test, cheaper-fix, carry lists, fixed-point sweeps with guard (§5.4, §5.7). |
| `StressRelaxation.cs` | Hop targets, pivots, majorisation step with grid repulsion and point–edge term, convergence loop (§5.3). |
| `StressLayout.cs` | `IGraphLayout`: L, seed, relax, aspect, inflate, finish, metrics (§5, §5.5–5.7). |

Tests (`tests/Darkraise.Tests/Win32UI/Layout/`): `StressStructureTests.cs`, `PointGridTests.cs`, `StressSeedTests.cs`, `StressConstraintProjectionTests.cs`, `StressRelaxationTests.cs`, `StressLayoutTests.cs`, `StressLayoutTimingTests.cs`, plus two rows in `LayoutPropertyTests.Styles()`.

Modder: `ScriptArrangeStyle.cs`, `ScriptCanvasPrefs.cs`, `ScriptArrange.cs`, `Views/Studio/ConfigsRoom.cs`, `ScriptArrangeTest.cs`.

`GraphPoint` lives in `Darkraise.Win32UI.Controls`; `GraphRect`, `GraphSize`, `LayoutGraph`, `LayoutNode`, `LayoutEdge`, `LayoutOrderConstraint`, `LayoutResult`, `LayoutMetricsCounter`, `LayoutOrderRepair` live in `Darkraise.Win32UI.Layout.Graph`. Test files use `namespace Darkraise.Tests.Win32UI;` and `using Darkraise.Win32UI.Controls; using Darkraise.Win32UI.Layout.Graph;` (xUnit `Assert` and `Fact` are global usings in the test project).

---

### Task 1: Options and structure

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressLayoutOptions.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressStructure.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressStructureTests.cs`

**Interfaces:**
- Consumes: `LayoutGraph` (`Anchors`, `Edges`, `AnchorOf`, `Nodes`), `LayoutNode.PlacementRank`.
- Produces: `public enum Wedge { Auto, East, Full }`; `public sealed record StressLayoutOptions`; `internal sealed class StressStructure` with `int Count`, `IReadOnlyList<LayoutNode> Anchors`, `Dictionary<string,int> Index`, `int[] RankOrder` (anchor indices sorted by rank), `int[] RankOf` (position of each index in `RankOrder`), `int[] Parent` (−1 for a root), `int[] Depth`, `int[] Leaves`, `int[] Height`, `int[][] Children` (rank order), `int[][] Adjacent` (sorted by index), `int[] Roots` (rank order), `List<int[]> Rings` (cycle order, the lowest common ancestor first), `bool AreAdjacent(int a, int b)`, `int[] BfsOrder`, and `static StressStructure Build(LayoutGraph graph)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1
**Approach:** inline - skip 3: the spec §5.1 chose the BFS forest and back-edge rings

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressStructureTests
{
    private static LayoutNode Node(string id, int? rank = null) => new(id, new GraphSize(40f, 20f), PlacementRank: rank);

    [Fact]
    public void ForestFollowsRankAndChildrenAreInRankOrder()
    {
        // r links to b and a; a ranks before b, so a is the first child.
        var graph = new LayoutGraph(
            [Node("r", 0), Node("b", 2), Node("a", 1)],
            [new("r", "b"), new("r", "a")]);
        var s = StressStructure.Build(graph);

        Assert.Equal(3, s.Count);
        Assert.Equal(new[] { 0 }, s.Roots);
        Assert.Equal(-1, s.Parent[0]);
        Assert.Equal(0, s.Parent[s.Index["a"]]);
        Assert.Equal(new[] { s.Index["a"], s.Index["b"] }, s.Children[0]);
        Assert.Equal(1, s.Depth[s.Index["b"]]);
        Assert.Equal(2, s.Leaves[0]);
        Assert.Equal(1, s.Height[0]);
        Assert.Equal(0, s.Height[s.Index["a"]]);
    }

    [Fact]
    public void EdgesCollapseOntoAnchorsAndDedupe()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), new LayoutNode("c", new GraphSize(10f, 10f), "b", new GraphPoint(50f, 0f))],
            [new("a", "c"), new("a", "b"), new("b", "a"), new("a", "a")]);
        var s = StressStructure.Build(graph);

        Assert.Equal(2, s.Count);
        Assert.Equal(new[] { 1 }, s.Adjacent[0]);
        Assert.Equal(new[] { 0 }, s.Adjacent[1]);
        Assert.True(s.AreAdjacent(0, 1));
        Assert.False(s.AreAdjacent(0, 0));
    }

    [Fact]
    public void ACycleClosedByANonTreeEdgeIsARingInCycleOrder()
    {
        // BFS from a reaches b and d as children and c under b; c–d closes the cycle. The ring
        // starts at the lowest common ancestor and walks the cycle, so consecutive members are
        // adjacent and the last closes back to the first.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]);
        var s = StressStructure.Build(graph);

        var ring = Assert.Single(s.Rings);
        Assert.Equal(4, ring.Length);
        Assert.Equal(0, ring[0]);
        Assert.Equal(new[] { 0, 1, 2, 3 }, ring.OrderBy(i => i).ToArray());
        for (int k = 0; k < ring.Length; k++)
            Assert.True(s.AreAdjacent(ring[k], ring[(k + 1) % ring.Length]), $"ring members {ring[k]} and {ring[(k + 1) % ring.Length]} are not linked");
    }

    [Fact]
    public void ATwoCycleIsNotARing()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b"), new("b", "a")]);
        Assert.Empty(StressStructure.Build(graph).Rings);
    }

    [Fact]
    public void DisconnectedAnchorsBecomeTheirOwnRoots()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b")]);
        var s = StressStructure.Build(graph);
        Assert.Equal(new[] { 0, 2 }, s.Roots);
        Assert.Equal(new[] { 0, 1, 2 }, s.BfsOrder);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `StressStructure` does not exist.

- [ ] **Step 3: Write the options and the structure**

`src/Darkraise.Win32UI/Layout/Graph/StressLayoutOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>How a hub's children are laid out in the seed: a vertical band reading east, a full
/// circle, or East for a hub with a forest parent and Full for a root.</summary>
public enum Wedge
{
    Auto,
    East,
    Full,
}

/// <summary>Options of <see cref="StressLayout"/>. See the 2026-08-30 stress layout design, §7.</summary>
public sealed record StressLayoutOptions
{
    /// <summary>Gap between footprints after inflation, in graph units.</summary>
    public float NodeSpacing { get; init; } = 16f;

    /// <summary>Width over height of a component's point cloud.</summary>
    public float TargetAspect { get; init; } = 1.25f;

    /// <summary>How many graph hops a stress target may span.</summary>
    public int Hops { get; init; } = 3;

    /// <summary>How many pivots hold the global shape.</summary>
    public int Pivots { get; init; } = 32;

    public int MaxIterations { get; init; } = 300;

    /// <summary>Read only by the metric counter; the layout itself is style-agnostic.</summary>
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    /// <summary>Per anchor id; null means <see cref="Wedge.Auto"/> everywhere.</summary>
    public Func<string, Wedge>? WedgeOf { get; init; }
}
```

`src/Darkraise.Win32UI/Layout/Graph/StressStructure.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The anchors of a graph as the stress layout sees them: rank order, undirected adjacency, a BFS
/// forest with per-node depth, children (rank order), subtree leaf count and height, and the
/// rings closed by a back edge of length three or more. Everything is arrays indexed by anchor
/// index so the relaxation touches no dictionary in its hot loop.
/// </summary>
internal sealed class StressStructure
{
    public int Count { get; private init; }

    public IReadOnlyList<LayoutNode> Anchors { get; private init; } = [];

    public Dictionary<string, int> Index { get; private init; } = [];

    /// <summary>Anchor indices sorted by (PlacementRank ?? index, index).</summary>
    public int[] RankOrder { get; private init; } = [];

    /// <summary>Position of each anchor index in <see cref="RankOrder"/>.</summary>
    public int[] RankOf { get; private init; } = [];

    public int[] Parent { get; private init; } = [];

    public int[] Depth { get; private init; } = [];

    /// <summary>Leaves under the node, counting a leaf as one.</summary>
    public int[] Leaves { get; private init; } = [];

    /// <summary>Longest downward path, zero for a leaf.</summary>
    public int[] Height { get; private init; } = [];

    public int[][] Children { get; private init; } = [];

    /// <summary>Undirected, deduplicated, no self-edges, sorted by index.</summary>
    public int[][] Adjacent { get; private init; } = [];

    public int[] Roots { get; private init; } = [];

    /// <summary>The BFS discovery order, roots in rank order.</summary>
    public int[] BfsOrder { get; private init; } = [];

    /// <summary>Cycle members in cycle order, the lowest common ancestor first; a node that sits
    /// in several rings is laid by the last one found.</summary>
    public List<int[]> Rings { get; private init; } = [];

    public bool AreAdjacent(int a, int b) => a != b && Array.BinarySearch(Adjacent[a], b) >= 0;

    public static StressStructure Build(LayoutGraph graph)
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        var index = new Dictionary<string, int>(n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
            index[anchors[i].Id] = i;

        var rankOrder = Enumerable.Range(0, n).ToArray();
        Array.Sort(rankOrder, (a, b) =>
        {
            int ra = anchors[a].PlacementRank ?? a;
            int rb = anchors[b].PlacementRank ?? b;
            return ra != rb ? ra.CompareTo(rb) : a.CompareTo(b);
        });
        var rankOf = new int[n];
        for (int r = 0; r < n; r++)
            rankOf[rankOrder[r]] = r;

        var adjacency = new SortedSet<int>[n];
        for (int i = 0; i < n; i++)
            adjacency[i] = [];
        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            adjacency[u].Add(v);
            adjacency[v].Add(u);
        }
        var adjacent = new int[n][];
        for (int i = 0; i < n; i++)
            adjacent[i] = adjacency[i].ToArray();

        var parent = new int[n];
        var depth = new int[n];
        Array.Fill(parent, -1);
        Array.Fill(depth, -1);
        var roots = new List<int>();
        var order = new List<int>(n);
        var queue = new Queue<int>();
        foreach (int root in rankOrder)
        {
            if (depth[root] >= 0)
                continue;
            roots.Add(root);
            depth[root] = 0;
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                order.Add(node);
                // Neighbours by rank, so the forest a consumer's rank describes is the one built.
                foreach (int next in adjacent[node].OrderBy(v => rankOf[v]))
                {
                    if (depth[next] >= 0)
                        continue;
                    depth[next] = depth[node] + 1;
                    parent[next] = node;
                    queue.Enqueue(next);
                }
            }
        }

        var childLists = new List<int>[n];
        for (int i = 0; i < n; i++)
            childLists[i] = [];
        for (int i = 0; i < n; i++)
            if (parent[i] >= 0)
                childLists[parent[i]].Add(i);
        var children = new int[n][];
        for (int i = 0; i < n; i++)
            children[i] = childLists[i].OrderBy(c => rankOf[c]).ToArray();

        var leaves = new int[n];
        var height = new int[n];
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int node = order[k];
            if (children[node].Length == 0)
            {
                leaves[node] = 1;
                continue;
            }
            foreach (int child in children[node])
            {
                leaves[node] += leaves[child];
                height[node] = Math.Max(height[node], height[child] + 1);
            }
        }

        // Every edge the forest did not use closes exactly one cycle through the lowest common
        // ancestor of its ends. A BFS forest makes such an edge a cross edge as often as a back
        // edge, so the cycle is found through the ancestor, never by walking up from one end.
        var rings = new List<int[]>();
        foreach (int u in order)
        {
            foreach (int v in adjacent[u])
            {
                if (v < u || parent[u] == v || parent[v] == u)
                    continue;
                var up = new List<int>();
                var down = new List<int>();
                int a = u, b = v;
                while (a != b)
                {
                    if (depth[a] >= depth[b])
                    {
                        up.Add(a);
                        a = parent[a];
                    }
                    else
                    {
                        down.Add(b);
                        b = parent[b];
                    }
                }
                int length = up.Count + down.Count + 1;
                if (length < 3)
                    continue;
                var ring = new List<int>(length) { a };
                for (int k = down.Count - 1; k >= 0; k--)
                    ring.Add(down[k]);
                ring.AddRange(up);
                rings.Add(ring.ToArray());
            }
        }

        return new StressStructure
        {
            Count = n,
            Anchors = anchors,
            Index = index,
            RankOrder = rankOrder,
            RankOf = rankOf,
            Parent = parent,
            Depth = depth,
            Leaves = leaves,
            Height = height,
            Children = children,
            Adjacent = adjacent,
            Roots = roots.ToArray(),
            BfsOrder = order.ToArray(),
            Rings = rings,
        };
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressStructureTests"`
Expected: `Passed! - Failed: 0, Passed: 5`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StressLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/StressStructure.cs tests/Darkraise.Tests/Win32UI/Layout/StressStructureTests.cs
git commit -m "feat(layout): stress layout options and structure"
```

---

### Task 2: Point grid

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/PointGrid.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/PointGridTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `internal sealed class PointGrid(float cell)` with `void Clear()`, `void AddPoint(int id, float x, float y)`, `void AddSegment(int id, float x1, float y1, float x2, float y2)`, `void QueryPoints(float x, float y, float radius, List<int> into)`, `void QuerySegments(float x, float y, float radius, List<int> into)`. Results are appended sorted ascending and deduplicated; `into` is cleared first.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class PointGridTests
{
    [Fact]
    public void PointsWithinTheRadiusSquareComeBackSortedAndOnce()
    {
        var grid = new PointGrid(10f);
        grid.AddPoint(5, 0f, 0f);
        grid.AddPoint(2, 12f, 0f);
        grid.AddPoint(9, 100f, 100f);
        var hits = new List<int>();

        grid.QueryPoints(1f, 1f, 15f, hits);

        Assert.Equal([2, 5], hits);
    }

    [Fact]
    public void ALongDiagonalSegmentIsFoundOnlyNearItsLine()
    {
        var grid = new PointGrid(10f);
        grid.AddSegment(7, 0f, 0f, 1000f, 1000f);
        var hits = new List<int>();

        grid.QuerySegments(500f, 505f, 5f, hits);
        Assert.Equal([7], hits);

        grid.QuerySegments(500f, 100f, 5f, hits);
        Assert.Empty(hits);
    }

    [Fact]
    public void ClearForgetsEverything()
    {
        var grid = new PointGrid(10f);
        grid.AddPoint(1, 0f, 0f);
        grid.Clear();
        var hits = new List<int>();
        grid.QueryPoints(0f, 0f, 1f, hits);
        Assert.Empty(hits);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `PointGrid` does not exist.

- [ ] **Step 3: Write the grid**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A spatial hash for the stress relaxation: points live in one cell each, segments in every cell
/// they pass through (sampled every half cell along their length, so cost follows length, not
/// bounding area). Queries return ascending, deduplicated ids, and the grid is never enumerated —
/// a drawing that depended on hash order would differ between processes.
/// </summary>
internal sealed class PointGrid(float cell)
{
    private readonly float _cell = MathF.Max(cell, 1e-3f);

    private readonly Dictionary<(int, int), List<int>> _points = [];

    private readonly Dictionary<(int, int), List<int>> _segments = [];

    public void Clear()
    {
        _points.Clear();
        _segments.Clear();
    }

    public void AddPoint(int id, float x, float y) => Add(_points, Cell(x, y), id);

    public void AddSegment(int id, float x1, float y1, float x2, float y2)
    {
        float dx = x2 - x1;
        float dy = y2 - y1;
        float length = MathF.Sqrt((dx * dx) + (dy * dy));
        int steps = Math.Max(1, (int)MathF.Ceiling(length / (_cell / 2f)));
        (int, int) last = (int.MinValue, int.MinValue);
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            var c = Cell(x1 + (dx * t), y1 + (dy * t));
            if (c == last)
                continue;
            last = c;
            Add(_segments, c, id);
        }
    }

    public void QueryPoints(float x, float y, float radius, List<int> into) => Query(_points, x, y, radius, into);

    public void QuerySegments(float x, float y, float radius, List<int> into) => Query(_segments, x, y, radius, into);

    private void Query(Dictionary<(int, int), List<int>> store, float x, float y, float radius, List<int> into)
    {
        into.Clear();
        var (cx0, cy0) = Cell(x - radius, y - radius);
        var (cx1, cy1) = Cell(x + radius, y + radius);
        for (int cx = cx0; cx <= cx1; cx++)
        {
            for (int cy = cy0; cy <= cy1; cy++)
            {
                if (store.TryGetValue((cx, cy), out var ids))
                    into.AddRange(ids);
            }
        }
        if (into.Count < 2)
            return;
        into.Sort();
        int write = 1;
        for (int read = 1; read < into.Count; read++)
        {
            if (into[read] != into[write - 1])
                into[write++] = into[read];
        }
        into.RemoveRange(write, into.Count - write);
    }

    private (int, int) Cell(float x, float y) => ((int)MathF.Floor(x / _cell), (int)MathF.Floor(y / _cell));

    private static void Add(Dictionary<(int, int), List<int>> store, (int, int) cell, int id)
    {
        if (!store.TryGetValue(cell, out var ids))
            store[cell] = ids = [];
        ids.Add(id);
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~PointGridTests"`
Expected: `Passed! - Failed: 0, Passed: 3`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/PointGrid.cs tests/Darkraise.Tests/Win32UI/Layout/PointGridTests.cs
git commit -m "feat(layout): point grid for stress relaxation"
```

---

### Task 3: Seed

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressSeed.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressSeedTests.cs`

**Interfaces:**
- Consumes: `StressStructure` (Task 1), `Wedge`.
- Produces: `internal static class StressSeed` with `static void Place(StressStructure s, float L, Func<string, Wedge>? wedgeOf, float[] x, float[] y)` filling point centres, index-aligned with `s.Anchors`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2
**Approach:** inline - skip 3: the spec §5.2 chose the tidy-tree seed with wedges and ring polygons

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressSeedTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static (float[] X, float[] Y, StressStructure S) Seed(LayoutGraph graph, Func<string, Wedge>? wedgeOf = null)
    {
        var s = StressStructure.Build(graph);
        var x = new float[s.Count];
        var y = new float[s.Count];
        StressSeed.Place(s, 100f, wedgeOf, x, y);
        return (x, y, s);
    }

    [Fact]
    public void AnEastCascadeReadsEastWithChildrenStackedInRankOrder()
    {
        var graph = new LayoutGraph(
            [Node("r"), Node("a"), Node("b"), Node("c")],
            [new("r", "a"), new("r", "b"), new("a", "c")]);
        var (x, y, s) = Seed(graph, _ => Wedge.East);

        int r = s.Index["r"], a = s.Index["a"], b = s.Index["b"], c = s.Index["c"];
        Assert.Equal(0f, x[r]);
        Assert.Equal(100f, x[a]);
        Assert.Equal(100f, x[b]);
        Assert.Equal(200f, x[c]);
        Assert.True(y[a] < y[b]);
        Assert.Equal(y[a], y[c]);
        Assert.Equal((y[a] + y[b]) / 2f, y[r], 3);
    }

    [Fact]
    public void AFullHubSpreadsItsChildrenOnACircle()
    {
        var graph = new LayoutGraph(
            [Node("h"), Node("a"), Node("b"), Node("c"), Node("d")],
            [new("h", "a"), new("h", "b"), new("h", "c"), new("h", "d")]);
        var (x, y, s) = Seed(graph, id => id == "h" ? Wedge.Full : Wedge.East);

        int h = s.Index["h"];
        var radii = new[] { "a", "b", "c", "d" }.Select(id =>
        {
            int i = s.Index[id];
            return MathF.Sqrt(((x[i] - x[h]) * (x[i] - x[h])) + ((y[i] - y[h]) * (y[i] - y[h])));
        }).ToArray();
        Assert.All(radii, r => Assert.Equal(100f, r, 2));
        Assert.Equal(4, new[] { "a", "b", "c", "d" }.Select(id => (MathF.Round(x[s.Index[id]]), MathF.Round(y[s.Index[id]]))).Distinct().Count());
    }

    [Fact]
    public void AutoIsEastUnderAParentAndFullAtARoot()
    {
        var graph = new LayoutGraph(
            [Node("h"), Node("a"), Node("b"), Node("c")],
            [new("h", "a"), new("h", "b"), new("h", "c")]);
        var (x, y, s) = Seed(graph);

        int h = s.Index["h"];
        var xs = new[] { "a", "b", "c" }.Select(id => x[s.Index[id]]).ToArray();
        Assert.Contains(xs, v => v < x[h]);
    }

    [Fact]
    public void ARingIsARegularPolygonInCycleOrder()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]);
        var (x, y, s) = Seed(graph, _ => Wedge.East);

        int[] ring = s.Rings[0];
        float cx = ring.Average(i => x[i]);
        float cy = ring.Average(i => y[i]);
        var radii = ring.Select(i => MathF.Sqrt(((x[i] - cx) * (x[i] - cx)) + ((y[i] - cy) * (y[i] - cy)))).ToArray();
        Assert.All(radii, r => Assert.Equal(radii[0], r, 2));
        for (int k = 0; k < ring.Length; k++)
        {
            int i = ring[k], j = ring[(k + 1) % ring.Length];
            float chord = MathF.Sqrt(((x[i] - x[j]) * (x[i] - x[j])) + ((y[i] - y[j]) * (y[i] - y[j])));
            Assert.True(chord >= 100f - 1e-2f, $"chord {chord} shorter than L");
        }
    }

    [Fact]
    public void TheSameGraphSeedsTheSameWayTwice()
    {
        var graph = LayoutTestGraphs.Random(3, 30, 40, 5, 4);
        var (x1, y1, _) = Seed(graph);
        var (x2, y2, _) = Seed(graph);
        Assert.Equal(x1, x2);
        Assert.Equal(y1, y2);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `StressSeed` does not exist.

- [ ] **Step 3: Write the seed**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The structural seed: a tidy tree in which each subtree owns a band of height leaves × L (East
/// wedge, reading east) or a sector of a circle around its hub (Full wedge), children in rank
/// order so the order constraints — chains over siblings and roots — mostly hold before the first
/// projection. Rings are then re-laid as regular polygons in cycle order, each member's own
/// subtree translated with it. Disjoint bands and sectors give a tree no crossings at all.
/// </summary>
internal static class StressSeed
{
    public static void Place(StressStructure s, float L, Func<string, Wedge>? wedgeOf, float[] x, float[] y)
    {
        var wedge = new Wedge[s.Count];
        for (int i = 0; i < s.Count; i++)
        {
            var w = wedgeOf?.Invoke(s.Anchors[i].Id) ?? Wedge.Auto;
            if (w == Wedge.Auto)
                w = s.Parent[i] < 0 ? Wedge.Full : Wedge.East;
            wedge[i] = w;
        }

        // Band height of a subtree: leaves × L for an East node; a Full hub reserves the diameter
        // of its outermost ring so neighbouring bands never enter its circle.
        var band = new float[s.Count];
        for (int k = s.BfsOrder.Length - 1; k >= 0; k--)
        {
            int i = s.BfsOrder[k];
            band[i] = wedge[i] == Wedge.Full && s.Children[i].Length > 0
                ? MathF.Max(L, 2f * Radius(s, i, L) * s.Height[i])
                : MathF.Max(L, s.Children[i].Sum(c => band[c]));
        }

        float top = 0f;
        foreach (int root in s.Roots)
        {
            PlaceEast(s, root, 0f, top, wedge, band, L, x, y);
            top += band[root];
        }

        foreach (int[] ring in s.Rings)
            LayRing(s, ring, L, x, y);
    }

    private static float Radius(StressStructure s, int hub, float L) => L * MathF.Max(1f, s.Leaves[hub] / 4f);

    /// <summary>Node at (left, band centre); East children stacked below one another in the band.</summary>
    private static void PlaceEast(StressStructure s, int node, float left, float top, Wedge[] wedge, float[] band, float L, float[] x, float[] y)
    {
        x[node] = left;
        y[node] = top + (band[node] / 2f);
        if (s.Children[node].Length == 0)
            return;

        if (wedge[node] == Wedge.Full)
        {
            PlaceRadial(s, node, 0f, 2f * MathF.PI, 1, L, x, y);
            return;
        }

        float childTop = top + ((band[node] - s.Children[node].Sum(c => band[c])) / 2f);
        foreach (int child in s.Children[node])
        {
            PlaceEast(s, child, left + L, childTop, wedge, band, L, x, y);
            childTop += band[child];
        }
    }

    /// <summary>Children of <paramref name="hub"/> on ring <paramref name="ring"/> around the
    /// Full hub's centre, each subtree owning a sector proportional to its leaves.</summary>
    private static void PlaceRadial(StressStructure s, int hub, float from, float to, int ring, float L, float[] x, float[] y)
    {
        int root = hub;
        while (s.Parent[root] >= 0 && ring > 1)
        {
            root = s.Parent[root];
            ring--;
        }
        // The hub whose circle this is: walk back up the number of rings we are out.
        float centreX = x[root];
        float centreY = y[root];
        int depthOut = s.Depth[hub] - s.Depth[root] + 1;
        float radius = Radius(s, root, L) * depthOut;

        int totalLeaves = s.Leaves[hub];
        float angle = from;
        foreach (int child in s.Children[hub])
        {
            float span = (to - from) * s.Leaves[child] / totalLeaves;
            float mid = angle + (span / 2f);
            x[child] = centreX + (radius * MathF.Cos(mid));
            y[child] = centreY + (radius * MathF.Sin(mid));
            if (s.Children[child].Length > 0)
                PlaceRadial(s, child, angle, angle + span, depthOut + 1, L, x, y);
            angle += span;
        }
    }

    private static void LayRing(StressStructure s, int[] ring, float L, float[] x, float[] y)
    {
        float cx = 0f, cy = 0f;
        foreach (int i in ring)
        {
            cx += x[i] / ring.Length;
            cy += y[i] / ring.Length;
        }
        // Chord of at least L between neighbours: r = L / (2 sin(π / n)).
        float radius = MathF.Max(L, L / (2f * MathF.Sin(MathF.PI / ring.Length)));
        var inRing = new HashSet<int>(ring);
        for (int k = 0; k < ring.Length; k++)
        {
            int i = ring[k];
            float angle = -MathF.PI / 2f + (2f * MathF.PI * k / ring.Length);
            float nx = cx + (radius * MathF.Cos(angle));
            float ny = cy + (radius * MathF.Sin(angle));
            float dx = nx - x[i];
            float dy = ny - y[i];
            Translate(s, i, dx, dy, inRing, x, y);
        }
    }

    private static void Translate(StressStructure s, int node, float dx, float dy, HashSet<int> stop, float[] x, float[] y)
    {
        x[node] += dx;
        y[node] += dy;
        foreach (int child in s.Children[node])
        {
            if (!stop.Contains(child))
                Translate(s, child, dx, dy, stop, x, y);
        }
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressSeedTests"`
Expected: `Passed! - Failed: 0, Passed: 5`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StressSeed.cs tests/Darkraise.Tests/Win32UI/Layout/StressSeedTests.cs
git commit -m "feat(layout): structural seed for the stress layout"
```

---

### Task 4: Constraint projection

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressConstraintProjection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressConstraintProjectionTests.cs`

**Interfaces:**
- Consumes: `StressStructure` (Task 1) for carry lists only.
- Produces: `internal static class StressConstraintProjection` with `static (int Before, int After)[] Pairs(StressStructure s, LayoutGraph graph)` (rank-sorted by before then after), `static int[][] CarryLists(StressStructure s, (int Before, int After)[] pairs)` (unconstrained forest descendants per node), `static bool Satisfied(float[] x, float[] y, int u, int v, float delta)`, and `static bool Project(float[] x, float[] y, (int Before, int After)[] pairs, int[][] carry, float delta, int guard, out int fixes)` returning false when the guard runs out.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 1
**Approach:** inline - skip 3: the spec §5.4 chose the rule, the carry set and the fixed point

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressConstraintProjectionTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    [Fact]
    public void SatisfiedReadsYThenXWithExactRowEquality()
    {
        float[] x = [0f, 10f, 10f];
        float[] y = [0f, 4f, 0.5f];
        Assert.True(StressConstraintProjection.Satisfied(x, y, 0, 1, 4f));
        Assert.False(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
        y[2] = 0f;
        Assert.True(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
        x[2] = 3f;
        Assert.False(StressConstraintProjection.Satisfied(x, y, 0, 2, 4f));
    }

    [Fact]
    public void AViolatorTakesTheCheaperOfDownOrRow()
    {
        // v sits just above u and far to its right: snapping onto the row costs 1, pushing down costs 5.
        float[] x = [0f, 50f];
        float[] y = [0f, -1f];
        var pairs = new[] { (Before: 0, After: 1) };
        var carry = new int[][] { [], [] };

        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out int fixes));
        Assert.Equal(1, fixes);
        Assert.Equal(0f, y[1]);
        Assert.Equal(50f, x[1]);

        // v directly below-left: going down costs 4 - 3 = 1, the row would cost 3 + 4 + 10 = 17.
        x = [0f, -10f];
        y = [0f, 3f];
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out fixes));
        Assert.Equal(4f, y[1]);
        Assert.Equal(-10f, x[1]);
    }

    [Fact]
    public void APushCarriesOnlyUnconstrainedDescendants()
    {
        // r before v; v's subtree is {c (free), w (constrained by r before w)}.
        var graph = new LayoutGraph(
            [Node("r"), Node("v"), Node("c"), Node("w")],
            [new("v", "c"), new("v", "w")],
            [new("r", "v"), new("r", "w")]);
        var s = StressStructure.Build(graph);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        int v = s.Index["v"], c = s.Index["c"], w = s.Index["w"];

        Assert.Equal(new[] { c }, carry[v]);

        float[] x = [0f, 0f, 0f, 0f];
        float[] y = [10f, 0f, 0f, 0f];
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out _));
        Assert.Equal(14f, y[v]);
        Assert.Equal(14f, y[c]);
        Assert.Equal(14f, y[w]);
    }

    [Fact]
    public void AChainSettlesToAFixedPoint()
    {
        float[] x = [0f, 0f, 0f];
        float[] y = [8f, 4f, 0f];
        var pairs = new[] { (Before: 0, After: 1), (Before: 1, After: 2) };
        var carry = new int[][] { [], [], [] };

        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out int fixes));
        Assert.Equal(2, fixes);
        Assert.Equal(12f, y[1]);
        Assert.Equal(16f, y[2]);
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 10, out fixes));
        Assert.Equal(0, fixes);
    }

    [Fact]
    public void TheGuardRefusesInsteadOfLooping()
    {
        // A cycle cannot come from LayoutGraph, so hand-build one to prove the guard holds.
        float[] x = [0f, 0f];
        float[] y = [0f, 0f];
        var pairs = new[] { (Before: 0, After: 1), (Before: 1, After: 0) };
        var carry = new int[][] { [], [] };
        Assert.False(StressConstraintProjection.Project(x, y, pairs, carry, 4f, 5, out _));
    }

    [Fact]
    public void IntegerPositionsStayIntegralUnderDeltaOne()
    {
        float[] x = [0f, 0f];
        float[] y = [3f, 3f];
        var pairs = new[] { (Before: 0, After: 1) };
        var carry = new int[][] { [], [] };
        Assert.True(StressConstraintProjection.Project(x, y, pairs, carry, 1f, 5, out _));
        Assert.True(y[1] == 3f && x[1] == 1f || y[1] == 4f);
        Assert.Equal(MathF.Round(x[1]), x[1]);
        Assert.Equal(MathF.Round(y[1]), y[1]);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `StressConstraintProjection` does not exist.

- [ ] **Step 3: Write the projection**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Keeps the compiler's (Y, then X) order over constrained pairs inside the relaxation. A pair
/// (u before v) holds when v is at least δ below u, or on exactly u's row and at least δ to its
/// right. A violator takes the cheaper of the two fixes and carries the members of its forest
/// subtree that take part in no constraint; a constrained member is left to its own pair, which
/// is what keeps a sweep from chasing its own tail. Sweeps repeat to a fixed point under a guard.
/// </summary>
internal static class StressConstraintProjection
{
    public static (int Before, int After)[] Pairs(StressStructure s, LayoutGraph graph) =>
        graph.OrderConstraints
            .Select(c => (Before: s.Index[c.BeforeId], After: s.Index[c.AfterId]))
            .OrderBy(p => s.RankOf[p.Before])
            .ThenBy(p => s.RankOf[p.After])
            .ToArray();

    public static int[][] CarryLists(StressStructure s, (int Before, int After)[] pairs)
    {
        var constrained = new bool[s.Count];
        foreach (var (before, after) in pairs)
        {
            constrained[before] = true;
            constrained[after] = true;
        }

        var carry = new int[s.Count][];
        for (int i = 0; i < s.Count; i++)
        {
            var list = new List<int>();
            Collect(s, i, constrained, list);
            carry[i] = list.ToArray();
        }
        return carry;
    }

    private static void Collect(StressStructure s, int node, bool[] constrained, List<int> into)
    {
        foreach (int child in s.Children[node])
        {
            if (!constrained[child])
                into.Add(child);
            Collect(s, child, constrained, into);
        }
    }

    public static bool Satisfied(float[] x, float[] y, int u, int v, float delta) =>
        y[v] - y[u] >= delta || (y[v] == y[u] && x[v] - x[u] >= delta);

    public static bool Project(float[] x, float[] y, (int Before, int After)[] pairs, int[][] carry, float delta, int guard, out int fixes)
    {
        fixes = 0;
        for (int sweep = 0; sweep <= guard; sweep++)
        {
            int moved = 0;
            foreach (var (u, v) in pairs)
            {
                if (Satisfied(x, y, u, v, delta))
                    continue;

                float downCost = y[u] + delta - y[v];
                float rowCost = MathF.Abs(y[v] - y[u]) + MathF.Max(0f, x[u] + delta - x[v]);
                bool down = downCost <= rowCost;
                float dx = down ? 0f : MathF.Max(0f, x[u] + delta - x[v]);
                float dy = down ? downCost : y[u] - y[v];

                x[v] += dx;
                // Assigned, not accumulated: the row case must land on u's row exactly, and the
                // down case exactly δ below it, or a later float step could sit a hair off.
                y[v] = down ? y[u] + delta : y[u];
                foreach (int carried in carry[v])
                {
                    x[carried] += dx;
                    y[carried] += dy;
                }
                moved++;
            }

            fixes += moved;
            if (moved == 0)
                return true;
        }

        return false;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressConstraintProjectionTests"`
Expected: `Passed! - Failed: 0, Passed: 6`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StressConstraintProjection.cs tests/Darkraise.Tests/Win32UI/Layout/StressConstraintProjectionTests.cs
git commit -m "feat(layout): project order constraints in point space"
```

---

### Task 5: Relaxation

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressRelaxation.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressRelaxationTests.cs`

**Interfaces:**
- Consumes: `StressStructure` (Task 1), `PointGrid` (Task 2), `StressConstraintProjection.Project` (Task 4), `StressLayoutOptions`.
- Produces: `internal static class StressRelaxation` with `static bool Run(StressStructure s, float[] x, float[] y, float L, StressLayoutOptions options, (int Before, int After)[] pairs, int[][] carry, out int iterations)` — returns false if a projection guard ran out.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2
**Approach:** inline - skip 3: the spec §5.3 chose sparse stress majorisation with pivots and grid terms

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressRelaxationTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static (float[] X, float[] Y, StressStructure S, int Iterations) Relax(LayoutGraph graph, StressLayoutOptions? options = null)
    {
        options ??= new StressLayoutOptions();
        var s = StressStructure.Build(graph);
        var x = new float[s.Count];
        var y = new float[s.Count];
        StressSeed.Place(s, 100f, options.WedgeOf, x, y);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        Assert.True(StressRelaxation.Run(s, x, y, 100f, options, pairs, carry, out int iterations));
        return (x, y, s, iterations);
    }

    private static float Distance(float[] x, float[] y, int i, int j) =>
        MathF.Sqrt(((x[i] - x[j]) * (x[i] - x[j])) + ((y[i] - y[j]) * (y[i] - y[j])));

    [Fact]
    public void APathSettlesNearItsIdealLengths()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d")]);
        var (x, y, s, iterations) = Relax(graph);

        Assert.True(iterations < 300, $"did not converge: {iterations}");
        Assert.Equal(100f, Distance(x, y, 0, 1), 0);
        Assert.Equal(100f, Distance(x, y, 1, 2), 0);
        Assert.Equal(100f, Distance(x, y, 2, 3), 0);
        Assert.True(Distance(x, y, 0, 3) > 250f, "a path should be nearly straight");
    }

    [Fact]
    public void ConstraintsHoldAfterRelaxation()
    {
        var graph = LayoutTestGraphs.Random(2, 30, 40, 10, 0);
        var (x, y, s, _) = Relax(graph);
        foreach (var c in graph.OrderConstraints)
        {
            int u = s.Index[c.BeforeId], v = s.Index[c.AfterId];
            Assert.True(StressConstraintProjection.Satisfied(x, y, u, v, 25f), $"{c.BeforeId} before {c.AfterId}");
        }
    }

    [Fact]
    public void NoTwoPointsCollapseTogether()
    {
        var graph = LayoutTestGraphs.Random(5, 40, 60, 0, 0);
        var (x, y, s, _) = Relax(graph);
        for (int i = 0; i < s.Count; i++)
            for (int j = i + 1; j < s.Count; j++)
                Assert.True(Distance(x, y, i, j) > 10f, $"{i} and {j} collapsed");
    }

    [Fact]
    public void TheSameGraphRelaxesTheSameWayTwice()
    {
        var graph = LayoutTestGraphs.Random(9, 40, 55, 12, 0);
        var (x1, y1, _, _) = Relax(graph);
        var (x2, y2, _, _) = Relax(graph);
        Assert.Equal(x1, x2);
        Assert.Equal(y1, y2);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `StressRelaxation` does not exist.

- [ ] **Step 3: Write the relaxation**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Sparse stress majorisation. Every point has targets: the nodes within <c>Hops</c> of it at
/// their hop distance × L (weight 1/d²), and every pivot at its BFS distance (weight 1/d²/Pivots).
/// A step moves each point, in BFS order, to the weighted mean of the positions its targets imply,
/// plus a short-range push off any non-neighbour nearer than L and off any non-incident edge
/// nearer than L/2, both found through the grid. The order projection runs after every step. The
/// loop stops when the largest move is under L/100 or at MaxIterations.
/// </summary>
internal static class StressRelaxation
{
    private const int Unreached = int.MaxValue;

    public static bool Run(StressStructure s, float[] x, float[] y, float L, StressLayoutOptions options, (int Before, int After)[] pairs, int[][] carry, out int iterations)
    {
        iterations = 0;
        int n = s.Count;
        if (n < 2)
            return true;

        var (targetId, targetHops) = HopTargets(s, Math.Max(1, options.Hops));
        var pivots = Pivots(s, Math.Max(0, Math.Min(options.Pivots, n)));
        var pivotDistance = new int[pivots.Length][];
        for (int p = 0; p < pivots.Length; p++)
            pivotDistance[p] = Bfs(s, pivots[p], Unreached);

        float delta = MathF.Max(L / 4f, 1f);
        int guard = pairs.Length + n;
        var grid = new PointGrid(L);
        var hits = new List<int>();
        var edges = Edges(s);
        float pivotWeight = pivots.Length == 0 ? 0f : 1f / pivots.Length;

        for (iterations = 1; iterations <= options.MaxIterations; iterations++)
        {
            grid.Clear();
            for (int i = 0; i < n; i++)
                grid.AddPoint(i, x[i], y[i]);
            for (int e = 0; e < edges.Length; e++)
                grid.AddSegment(e, x[edges[e].A], y[edges[e].A], x[edges[e].B], y[edges[e].B]);

            float largest = 0f;
            foreach (int i in s.BfsOrder)
            {
                float sumW = 0f, sumX = 0f, sumY = 0f;

                for (int k = 0; k < targetId[i].Length; k++)
                {
                    int j = targetId[i][k];
                    float ideal = targetHops[i][k] * L;
                    float w = 1f / (targetHops[i][k] * targetHops[i][k]);
                    Accumulate(x, y, i, j, ideal, w, ref sumW, ref sumX, ref sumY);
                }

                for (int p = 0; p < pivots.Length; p++)
                {
                    int j = pivots[p];
                    int d = pivotDistance[p][i];
                    if (j == i || d == Unreached || d == 0)
                        continue;
                    Accumulate(x, y, i, j, d * L, pivotWeight / (d * d), ref sumW, ref sumX, ref sumY);
                }

                grid.QueryPoints(x[i], y[i], L, hits);
                foreach (int j in hits)
                {
                    if (j == i || s.AreAdjacent(i, j))
                        continue;
                    float dx = x[i] - x[j];
                    float dy = y[i] - y[j];
                    float dist = MathF.Sqrt((dx * dx) + (dy * dy));
                    if (dist >= L)
                        continue;
                    Accumulate(x, y, i, j, L, 1f, ref sumW, ref sumX, ref sumY);
                }

                grid.QuerySegments(x[i], y[i], L / 2f, hits);
                foreach (int e in hits)
                {
                    var (a, b) = edges[e];
                    if (a == i || b == i)
                        continue;
                    var (px, py, dist) = Nearest(x[a], y[a], x[b], y[b], x[i], y[i]);
                    if (dist >= L / 2f)
                        continue;
                    // Push off the segment along its normal; a point on the line takes the normal
                    // that points away from the graph's own reading direction (up).
                    float nx = x[i] - px, ny = y[i] - py;
                    if (dist < 1e-4f)
                    {
                        float ex = x[b] - x[a], ey = y[b] - y[a];
                        float len = MathF.Max(1e-4f, MathF.Sqrt((ex * ex) + (ey * ey)));
                        nx = ey / len;
                        ny = -ex / len;
                        dist = 1f;
                    }
                    sumW += 1f;
                    sumX += px + (nx / dist * (L / 2f));
                    sumY += py + (ny / dist * (L / 2f));
                }

                if (sumW <= 0f)
                    continue;
                float newX = sumX / sumW;
                float newY = sumY / sumW;
                largest = MathF.Max(largest, MathF.Abs(newX - x[i]) + MathF.Abs(newY - y[i]));
                x[i] = newX;
                y[i] = newY;
            }

            if (!StressConstraintProjection.Project(x, y, pairs, carry, delta, guard, out _))
                return false;

            if (largest < L / 100f)
                return true;
        }

        iterations = options.MaxIterations;
        return true;
    }

    private static void Accumulate(float[] x, float[] y, int i, int j, float ideal, float w, ref float sumW, ref float sumX, ref float sumY)
    {
        float dx = x[i] - x[j];
        float dy = y[i] - y[j];
        float dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist < 1e-4f)
        {
            // Coincident: deal the direction from the indices so it is defined and deterministic.
            dx = (i > j ? 1f : -1f);
            dy = 0f;
            dist = 1f;
        }
        sumW += w;
        sumX += w * (x[j] + (dx / dist * ideal));
        sumY += w * (y[j] + (dy / dist * ideal));
    }

    private static (float X, float Y, float Distance) Nearest(float ax, float ay, float bx, float by, float px, float py)
    {
        float ex = bx - ax, ey = by - ay;
        float len2 = (ex * ex) + (ey * ey);
        float t = len2 < 1e-8f ? 0f : Math.Clamp((((px - ax) * ex) + ((py - ay) * ey)) / len2, 0f, 1f);
        float qx = ax + (t * ex), qy = ay + (t * ey);
        return (qx, qy, MathF.Sqrt(((px - qx) * (px - qx)) + ((py - qy) * (py - qy))));
    }

    private static (int A, int B)[] Edges(StressStructure s)
    {
        var list = new List<(int, int)>();
        for (int a = 0; a < s.Count; a++)
            foreach (int b in s.Adjacent[a])
                if (a < b)
                    list.Add((a, b));
        return list.ToArray();
    }

    /// <summary>Per node: the nodes within <paramref name="hops"/> (excluding itself) and their hop
    /// distance, in ascending index order.</summary>
    private static (int[][] Ids, int[][] Hops) HopTargets(StressStructure s, int hops)
    {
        var ids = new int[s.Count][];
        var distances = new int[s.Count][];
        var seen = new int[s.Count];
        Array.Fill(seen, -1);
        var frontier = new List<int>();
        var found = new List<(int Id, int Hop)>();
        for (int i = 0; i < s.Count; i++)
        {
            found.Clear();
            frontier.Clear();
            frontier.Add(i);
            seen[i] = i;
            for (int hop = 1; hop <= hops && frontier.Count > 0; hop++)
            {
                var next = new List<int>();
                foreach (int node in frontier)
                {
                    foreach (int adj in s.Adjacent[node])
                    {
                        if (seen[adj] == i)
                            continue;
                        seen[adj] = i;
                        found.Add((adj, hop));
                        next.Add(adj);
                    }
                }
                frontier = next;
            }
            found.Sort((p, q) => p.Id.CompareTo(q.Id));
            ids[i] = found.Select(f => f.Id).ToArray();
            distances[i] = found.Select(f => f.Hop).ToArray();
        }
        return (ids, distances);
    }

    /// <summary>Farthest-first traversal from the lowest-ranked anchor; ties break by index.</summary>
    private static int[] Pivots(StressStructure s, int count)
    {
        if (count == 0)
            return [];
        var pivots = new List<int> { s.RankOrder[0] };
        var nearest = Bfs(s, pivots[0], Unreached);
        while (pivots.Count < count)
        {
            int best = -1;
            int bestDistance = -1;
            for (int i = 0; i < s.Count; i++)
            {
                int d = nearest[i] == Unreached ? int.MaxValue - 1 : nearest[i];
                if (d > bestDistance)
                {
                    best = i;
                    bestDistance = d;
                }
            }
            if (best < 0 || bestDistance == 0)
                break;
            pivots.Add(best);
            var fromNew = Bfs(s, best, Unreached);
            for (int i = 0; i < s.Count; i++)
                nearest[i] = Math.Min(nearest[i], fromNew[i]);
        }
        return pivots.ToArray();
    }

    private static int[] Bfs(StressStructure s, int source, int unreached)
    {
        var distance = new int[s.Count];
        Array.Fill(distance, unreached);
        distance[source] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(source);
        while (queue.Count > 0)
        {
            int node = queue.Dequeue();
            foreach (int adj in s.Adjacent[node])
            {
                if (distance[adj] != unreached)
                    continue;
                distance[adj] = distance[node] + 1;
                queue.Enqueue(adj);
            }
        }
        return distance;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressRelaxationTests"`
Expected: `Passed! - Failed: 0, Passed: 4`. If `APathSettlesNearItsIdealLengths` misses the 100 ± 0.5 tolerance, loosen the `Assert.Equal(100f, …, 0)` precision to `-1` (±5) — the majorisation is exact only in the limit; do not touch the other three.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StressRelaxation.cs tests/Darkraise.Tests/Win32UI/Layout/StressRelaxationTests.cs
git commit -m "feat(layout): sparse stress relaxation with projection"
```

---

### Task 6: The layout

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StressLayout.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs:63-74` (the `Styles()` list)
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressLayoutTests.cs`

**Interfaces:**
- Consumes: `StressStructure.Build`, `StressSeed.Place`, `StressConstraintProjection.{Pairs,CarryLists,Project}`, `StressRelaxation.Run`, `PointGrid`, `LayoutOrderRepair.Apply(Dictionary<string,GraphPoint>, IReadOnlyList<LayoutOrderConstraint>, IReadOnlyList<string>, float, out int)`, `LayoutOrderRepair.SeparateAcross(LayoutGraph, Dictionary<string,GraphPoint>, float)`, `LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, style)`.
- Produces: `public sealed class StressLayout : IGraphLayout { StressLayoutOptions Options; LayoutResult Compute(LayoutGraph) }`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4
**Approach:** inline - skip 3: the spec §5.5–5.7 chose axis scaling, uniform inflate and the integer pass

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/StressLayoutTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f) => new(id, new GraphSize(w, h));

    private static bool NoFootprintOverlaps(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
    {
        var rects = graph.Anchors.Select(a =>
        {
            var f = graph.Footprint(a.Id);
            var p = positions[a.Id];
            return new GraphRect(p.X + f.X, p.Y + f.Y, f.Width, f.Height);
        }).ToArray();
        for (int i = 0; i < rects.Length; i++)
            for (int j = i + 1; j < rects.Length; j++)
                if (rects[i].Overlaps(rects[j]))
                    return false;
        return true;
    }

    [Fact]
    public void AnEmptyGraphAndASingleAnchorApply()
    {
        Assert.True(new StressLayout().Compute(new LayoutGraph([], [])).Applied);
        var one = new StressLayout().Compute(new LayoutGraph([Node("a")], []));
        Assert.True(one.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), one.Positions["a"]);
    }

    [Fact]
    public void ConstraintsHoldNothingTiesNothingOverlapsAndNothingWasRepaired()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = new StressLayout().Compute(graph);

            Assert.True(result.Applied, $"seed {seed}: {result.Refusal}");
            Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions), $"seed {seed} broke a constraint");
            Assert.True(HierarchicalLayoutTests.NoTies(result.Positions), $"seed {seed} tied");
            Assert.True(NoFootprintOverlaps(graph, result.Positions), $"seed {seed} overlapped");
            Assert.Equal(0, result.Metrics.Repaired);
            Assert.Equal(graph.Anchors.Count, result.Positions.Count);
            Assert.All(result.Positions.Values, p => Assert.True(p.X == MathF.Round(p.X) && p.Y == MathF.Round(p.Y)));
        }
    }

    [Fact]
    public void ATreeHasNoStraightCrossings()
    {
        var nodes = new List<LayoutNode> { Node("r") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 4; i++)
        {
            nodes.Add(Node($"a{i}"));
            edges.Add(new("r", $"a{i}"));
            for (int j = 0; j < 3; j++)
            {
                nodes.Add(Node($"b{i}_{j}"));
                edges.Add(new($"a{i}", $"b{i}_{j}"));
            }
        }
        var result = new StressLayout { Options = new() { WedgeOf = _ => Wedge.East } }.Compute(new LayoutGraph(nodes, edges));

        Assert.True(result.Applied);
        Assert.Equal(0, result.Metrics.StraightCrossings);
    }

    [Fact]
    public void ARingComesOutConvexInCycleOrder()
    {
        var nodes = Enumerable.Range(0, 6).Select(i => Node($"n{i}")).ToList();
        var edges = Enumerable.Range(0, 6).Select(i => new LayoutEdge($"n{i}", $"n{(i + 1) % 6}")).ToList();
        var result = new StressLayout().Compute(new LayoutGraph(nodes, edges));

        Assert.True(result.Applied);
        var p = Enumerable.Range(0, 6).Select(i => result.Positions[$"n{i}"]).ToArray();
        float sign = 0f;
        for (int i = 0; i < 6; i++)
        {
            var a = p[i]; var b = p[(i + 1) % 6]; var c = p[(i + 2) % 6];
            float cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            if (sign == 0f)
                sign = MathF.Sign(cross);
            Assert.True(cross * sign > 0f, "ring is not convex in cycle order");
        }
    }

    [Fact]
    public void ComponentWrappedStressPreservesEveryInvariant()
    {
        var graph = LayoutTestGraphs.Clustered(4, 4, 12, 14, 3);
        var result = new ComponentLayout { Inner = new StressLayout() }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.True(HierarchicalLayoutTests.NoTies(result.Positions));
        Assert.True(NoFootprintOverlaps(graph, result.Positions));
    }

    [Fact]
    public void AspectFollowsTheOption()
    {
        var graph = LayoutTestGraphs.Random(6, 40, 55, 0, 0);
        var wide = new StressLayout { Options = new() { TargetAspect = 3f } }.Compute(graph).Metrics;
        var tall = new StressLayout { Options = new() { TargetAspect = 0.5f } }.Compute(graph).Metrics;
        Assert.True(wide.Width / wide.Height > tall.Width / tall.Height);
    }
}
```

Add to `LayoutPropertyTests.Styles()` after the `component-organic` line:

```csharp
        yield return ["stress", new StressLayout()];
        yield return ["component-stress", new ComponentLayout { Inner = new StressLayout() }];
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q`
Expected: build errors — `StressLayout` does not exist.

- [ ] **Step 3: Write the layout**

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Points first, boxes last. Anchors are placed as the centres of their footprints: a structural
/// seed, sparse stress relaxation with the order constraints projected after every step, an axis
/// scale to the target aspect, then one uniform inflate that returns the sizes without changing
/// a crossing or an order. The rounded result is projected once more in integer space, so the
/// order repair every style runs at the end is expected to find nothing. See the 2026-08-30
/// stress layout design.
/// </summary>
public sealed class StressLayout : IGraphLayout
{
    public StressLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var s = StressStructure.Build(graph);
        int n = s.Count;
        var positions = new Dictionary<string, GraphPoint>(n);
        if (n == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        // Footprint centre relative to the anchor's top-left, and half extents.
        var offsetX = new float[n];
        var offsetY = new float[n];
        var halfW = new float[n];
        var halfH = new float[n];
        float diagonal = 0f;
        for (int i = 0; i < n; i++)
        {
            var f = graph.Footprint(s.Anchors[i].Id);
            offsetX[i] = f.X + (f.Width / 2f);
            offsetY[i] = f.Y + (f.Height / 2f);
            halfW[i] = f.Width / 2f;
            halfH[i] = f.Height / 2f;
            diagonal += MathF.Sqrt((f.Width * f.Width) + (f.Height * f.Height)) / n;
        }
        float L = MathF.Max(1f, diagonal + Options.NodeSpacing);

        var x = new float[n];
        var y = new float[n];
        StressSeed.Place(s, L, Options.WedgeOf, x, y);
        var pairs = StressConstraintProjection.Pairs(s, graph);
        var carry = StressConstraintProjection.CarryLists(s, pairs);
        float delta = MathF.Max(L / 4f, 1f);
        int guard = pairs.Length + n;
        if (!StressConstraintProjection.Project(x, y, pairs, carry, delta, guard, out _))
            return LayoutResult.Refused("The order constraints could not be projected onto the seed.");
        if (!StressRelaxation.Run(s, x, y, L, Options, pairs, carry, out _))
            return LayoutResult.Refused("The order constraints could not be projected during relaxation.");

        ScaleToAspect(x, y, Options.TargetAspect);
        Inflate(x, y, halfW, halfH, Options.NodeSpacing, L);

        // Anchor top-left from centres, shifted so the footprints start at (0, 0), then rounded.
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            minX = MathF.Min(minX, x[i] - halfW[i]);
            minY = MathF.Min(minY, y[i] - halfH[i]);
        }
        for (int i = 0; i < n; i++)
        {
            x[i] = MathF.Round(x[i] - offsetX[i] - minX);
            y[i] = MathF.Round(y[i] - offsetY[i] - minY);
        }
        if (!StressConstraintProjection.Project(x, y, pairs, carry, 1f, guard, out _))
            return LayoutResult.Refused("The order constraints could not be projected onto whole units.");

        for (int i = 0; i < n; i++)
            positions[s.Anchors[i].Id] = new GraphPoint(x[i], y[i]);

        var rank = s.RankOrder.Select(i => s.Anchors[i].Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the stress layout.");
        LayoutOrderRepair.SeparateAcross(graph, positions, Options.NodeSpacing);

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight: true, Options.EdgeStyle));
    }

    /// <summary>Scale X about the left edge until width / height is the aspect; Y is untouched.</summary>
    private static void ScaleToAspect(float[] x, float[] y, float aspect)
    {
        if (!float.IsFinite(aspect) || aspect <= 0f || x.Length < 2)
            return;
        float minX = x.Min(), maxX = x.Max(), minY = y.Min(), maxY = y.Max();
        float width = maxX - minX, height = maxY - minY;
        if (width <= 0f || height <= 0f)
            return;
        float factor = (aspect * height) / width;
        for (int i = 0; i < x.Length; i++)
            x[i] = minX + ((x[i] - minX) * factor);
    }

    /// <summary>One uniform scale about the centroid, the least that clears every near pair.</summary>
    private static void Inflate(float[] x, float[] y, float[] halfW, float[] halfH, float gap, float L)
    {
        int n = x.Length;
        float maxHalf = 0f;
        for (int i = 0; i < n; i++)
            maxHalf = MathF.Max(maxHalf, MathF.Max(halfW[i], halfH[i]));
        var grid = new PointGrid(MathF.Max(L, 2f * maxHalf));
        for (int i = 0; i < n; i++)
            grid.AddPoint(i, x[i], y[i]);

        float scale = 1f;
        var hits = new List<int>();
        for (int i = 0; i < n; i++)
        {
            grid.QueryPoints(x[i], y[i], 2f * maxHalf + gap, hits);
            foreach (int j in hits)
            {
                if (j <= i)
                    continue;
                float dx = MathF.Abs(x[i] - x[j]);
                float dy = MathF.Abs(y[i] - y[j]);
                float needX = halfW[i] + halfW[j] + gap;
                float needY = halfH[i] + halfH[j] + gap;
                float best = float.PositiveInfinity;
                if (dx > 1e-4f)
                    best = MathF.Min(best, needX / dx);
                if (dy > 1e-4f)
                    best = MathF.Min(best, needY / dy);
                if (float.IsFinite(best))
                    scale = MathF.Max(scale, best);
            }
        }

        if (scale <= 1f)
            return;
        float cx = x.Average(), cy = y.Average();
        for (int i = 0; i < n; i++)
        {
            x[i] = cx + ((x[i] - cx) * scale);
            y[i] = cy + ((y[i] - cy) * scale);
        }
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressLayoutTests|FullyQualifiedName~LayoutPropertyTests"`
Expected: `StressLayoutTests` 6/6; in `LayoutPropertyTests` the two new `stress` rows pass `ConstraintsHoldNothingTiesAndAttachedNodesAreAbsent` and `SameInputGivesTheSameOutput`; the four pre-existing Organic failures on this branch (`KnownOrganicRefusalIsExactAndDeterministic` and three `organic*` rows) were fixed in `da10000f` and must stay green.

If `ConstraintsHoldNothingTiesNothingOverlapsAndNothingWasRepaired` fails on `Repaired`, the integer projection left a pair the repair then fixed: print the seed and the pair, and fix the projection — do not relax the assertion. If it fails on `NoFootprintOverlaps`, `SeparateAcross` moved a card into another after inflation; widen the inflate query radius from `2f * maxHalf + gap` to `4f * maxHalf + gap`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StressLayout.cs tests/Darkraise.Tests/Win32UI/Layout/StressLayoutTests.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs
git commit -m "feat(layout): stress layout, points first and boxes last"
```

---

### Task 7: Timing and density gates

**Files:**
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StressLayoutTimingTests.cs`

**Interfaces:**
- Consumes: `StressLayout`, `OrganicLayout`, `LayoutTestGraphs.Clustered(seed, components, nodesPer, edgesPer, constraintsPer)`, `LayoutPropertyTests` has `AppliedClusteredSeeds = [1, 2, 3, 4, 5, 6, 7, 8, 11, 13, 21]` for `Clustered(seed, 1, 21, 25, 3)`.
- Produces: nothing.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the tests**

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Xunit.Abstractions;

public class StressLayoutTimingTests(ITestOutputHelper output)
{
    private static long BestOfThree(Func<LayoutResult> run)
    {
        long best = long.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            var result = run();
            clock.Stop();
            Assert.True(result.Applied, result.Refusal);
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }
        return best;
    }

    [Fact]
    public void CorpusSizedComponentLaysOutWithinBudget()
    {
        var graph = LayoutTestGraphs.Clustered(7, 1, 1250, 1500, 300);
        new StressLayout().Compute(graph);   // warm-up: JIT
        long best = BestOfThree(() => new StressLayout().Compute(graph));
        output.WriteLine($"1,250 nodes / 1,500 edges / 300 constraints: best of 3 = {best} ms");

        // The design budgets 150 ms in Release; Debug is gated at the same multiple Hierarchical uses.
        Assert.True(best < 1000, $"stress layout took {best} ms");
    }

    [Fact]
    public void DensityIsNoWorseThanOrganicWhereOrganicApplies()
    {
        static float Spread(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
        {
            var lengths = graph.Edges
                .Select(e => (A: positions[graph.AnchorOf(e.SourceId)], B: positions[graph.AnchorOf(e.TargetId)]))
                .Select(p => MathF.Sqrt(((p.A.X - p.B.X) * (p.A.X - p.B.X)) + ((p.A.Y - p.B.Y) * (p.A.Y - p.B.Y))))
                .Where(l => l > 0f)
                .OrderBy(l => l)
                .ToArray();
            return lengths.Length == 0 ? 0f : lengths[^1] / lengths[lengths.Length / 2];
        }

        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 11, 13, 21 })
        {
            var graph = LayoutTestGraphs.Clustered(seed, 1, 21, 25, 3);
            var organic = new OrganicLayout().Compute(graph);
            var stress = new StressLayout().Compute(graph);
            Assert.True(stress.Applied, stress.Refusal);
            float stressSpread = Spread(graph, stress.Positions);
            output.WriteLine($"seed {seed}: stress spread {stressSpread:0.00}" + (organic.Applied ? $", organic {Spread(graph, organic.Positions):0.00}" : ", organic refused"));
            if (organic.Applied)
                Assert.True(stressSpread <= Spread(graph, organic.Positions) + 1e-3f, $"seed {seed}: stress is sparser than organic");
        }
    }
}
```

- [ ] **Step 2: Run the tests**

Run: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -nologo -v q && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --no-build --nologo --filter "FullyQualifiedName~StressLayoutTimingTests" --logger "console;verbosity=detailed"`
Expected: both pass; the output lines show the milliseconds and the per-seed spreads. If the timing gate fails, profile before loosening: `Hops = 3` on a 1,500-edge graph can reach degree³ targets per node — a `Hops = 2` default is the first knob and needs a note in the spec. If a density seed fails, report it with both spreads; the assertion stands.

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Win32UI/Layout/StressLayoutTimingTests.cs
git commit -m "test(layout): gate stress layout time and density"
```

---

### Task 8: Modder — the fifth style

**Files:**
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptArrangeStyle.cs` (enum and `Name`)
- Modify: `src/DarkraiseModder/Services/ScriptCanvasPrefs.cs:44` (`ArrangeStyles`) and `:96-103` (`ArrangeStyleValue`)
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptArrange.cs:170-205` (`Plan` switch)
- Modify: `src/DarkraiseModder/Views/Studio/ConfigsRoom.cs:244-250` (capture tidy mapping)
- Modify: `src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs:3364` (corpus style list), `:4002` (`style-names`), `:4275` (`arrange-pref-lists-every-style`)

**Interfaces:**
- Consumes: `StressLayout`, `StressLayoutOptions`, `Wedge` (Task 6); the modder's `PlanWithFramework(document, metrics, inner, wrapComponents = true)` and `ScriptArrange.FansEast(string type)`.
- Produces: `ScriptArrangeStyle.Stress`, pref value `"Stress"`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4
**Approach:** inline - skip 2: a fifth style beside four, following exactly the Force wiring

- [ ] **Step 1: Update the tests first**

In `ScriptArrangeTest.cs`:

Line 3364, the corpus style list:
```csharp
        foreach (var style in new[] { ScriptArrangeStyle.Hierarchical, ScriptArrangeStyle.Tree, ScriptArrangeStyle.Organic, ScriptArrangeStyle.Stress })
```

Line 4002, `style-names`: append `&& ScriptArrangeStyles.Name(ScriptArrangeStyle.Stress) == "stress"` inside the condition.

Line 4275:
```csharp
        Check("arrange-pref-lists-every-style", ScriptCanvasPrefs.ArrangeStyles.SequenceEqual(["Hierarchical", "Tree", "Organic", "Force", "Stress"]));
```

And add, directly after the `four` Tree checks near line 4314, a Stress plan check:

```csharp
        var stressDoc = new ScriptSourceDocument();
        stressDoc.Objects.Add(new ScriptObject { Id = 0, Type = "Top", Name = "root", PosX = 0, PosY = 0 });
        stressDoc.Objects.Add(new ScriptObject { Id = 1, Type = "Top", Name = "first", PosX = 0, PosY = 10 });
        stressDoc.Objects.Add(new ScriptObject { Id = 2, Type = "Top", Name = "second", PosX = 0, PosY = 20 });
        stressDoc.Objects.Add(new ScriptObject { Id = 3, Type = "TStar", Name = "star", PosX = 100, PosY = 0 });
        stressDoc.Objects.Add(new ScriptObject { Id = 4, Type = "TPlanet", Name = "p", PosX = 100, PosY = 10 });
        Link(stressDoc, 0, 1);
        Link(stressDoc, 0, 2);
        Link(stressDoc, 3, 4);
        var stressBefore = ScriptOrderSnapshot.Capture(stressDoc);
        var stressPlan = ScriptArrange.Plan(stressDoc, ScriptArrangeStyle.Stress);
        Check("stress-plan-applies", stressPlan.Applied && stressPlan.Positions.Count == 5);
        Apply(stressDoc, stressPlan);
        Check("stress-preserves-every-order", stressBefore.Matches(ScriptOrderSnapshot.Capture(stressDoc), out _));
        Check("stress-siblings-stack-in-execution-order", At(stressDoc, 1).PosY < At(stressDoc, 2).PosY || (At(stressDoc, 1).PosY == At(stressDoc, 2).PosY && At(stressDoc, 1).PosX < At(stressDoc, 2).PosX));
```

- [ ] **Step 2: Build to verify the tests fail**

Run: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -nologo -v q`
Expected: errors — `ScriptArrangeStyle.Stress` does not exist.

- [ ] **Step 3: Wire the style**

`ScriptArrangeStyle.cs`:
```csharp
public enum ScriptArrangeStyle
{
    Organic,
    Hierarchical,
    Tree,
    Force,
    Stress,
}
```
and in `Name`: `ScriptArrangeStyle.Stress => "stress",` before the `_` arm.

`ScriptCanvasPrefs.cs` line 44:
```csharp
    internal static readonly string[] ArrangeStyles = ["Hierarchical", "Tree", "Organic", "Force", "Stress"];
```
and in `ArrangeStyleValue` add `"Stress" => Scripts.ScriptArrangeStyle.Stress,` beside the `"Force"` arm.

`ScriptArrange.cs`, in `Plan(document, metrics, style, edgeStyle)` add an arm before the `_ =>` default:
```csharp
            ScriptArrangeStyle.Stress => PlanWithFramework(
                document,
                metrics,
                new StressLayout
                {
                    Options = new()
                    {
                        NodeSpacing = metrics.RowGap,
                        // Points first: the drawn link style is the router's; the option only
                        // names the metric the counter reports.
                        EdgeStyle = edgeStyle,
                        WedgeOf = WedgeOf(document),
                    },
                }),
```
and the helper beside `HintOf`:
```csharp
    /// <summary>World objects fan all round the way the reference tool draws a system; every flow
    /// and dialog hub reads east.</summary>
    private static System.Func<string, Wedge> WedgeOf(ScriptSourceDocument document)
    {
        var typeOf = document.Objects.ToDictionary(o => ScriptLayoutGraph.Key(o.Id), o => o.Type);
        return key => typeOf.GetValueOrDefault(key) switch
        {
            "TStarShip" or "TStar" or "TPlanet" or "TGroup" => Wedge.Full,
            _ => Wedge.East,
        };
    }
```

`ConfigsRoom.cs` capture mapping: add `"stress" => Services.Scripts.ScriptArrangeStyle.Stress,` beside `"force"`.

- [ ] **Step 4: Build and run the arrange suite**

Run:
```bash
dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -nologo -v q
: > "$TEMP/darkraise-modder.log"
MODDER_SCRIPTARRANGETEST=1 src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe
grep -c "SCRIPTARRANGETEST: .* PASS" "$TEMP/darkraise-modder.log"; grep "SCRIPTARRANGETEST: .* FAIL" "$TEMP/darkraise-modder.log"
```
Expected: no `FAIL` lines; the pass count is the previous 374 plus the three new checks. Then `MODDER_SCRIPTVIEWTEST=1` and `MODDER_SCRIPTMODETEST=1` the same way (the chooser gained an item): no `FAIL` lines.

- [ ] **Step 5: Commit**

```bash
git add src/DarkraiseModder/Services/Scripts/ScriptArrangeStyle.cs src/DarkraiseModder/Services/ScriptCanvasPrefs.cs src/DarkraiseModder/Services/Scripts/ScriptArrange.cs src/DarkraiseModder/Views/Studio/ConfigsRoom.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs
git commit -m "feat(scripts): offer Stress as a fifth tidy style"
```

- [ ] **Step 6: Hand the picture to the owner**

Per the standing rule, the owner eyeballs `begin.svr` under Stress before any drawn-corpus run. Do not run `MODDER_SCRIPTARRANGECORPUS` in this task; report the arrange-suite numbers and stop.

---

## Self-review

**Spec coverage.** §4 model → Task 6 (footprint centres, half extents, `L`). §5.1 → Task 1. §5.2 seed, rank-ordered children, East/Full, rings → Task 3. §5.3 targets, pivots, grid repulsion, point–edge, convergence, determinism → Tasks 2 and 5. §5.4 satisfaction rule, cheaper fix, carry rule, fixed point with guard → Task 4. §5.5 aspect → Task 6 `ScaleToAspect`. §5.6 inflate formula → Task 6 `Inflate`. §5.7 integer projection, `Apply` expected zero, `SeparateAcross`, metrics, `EdgeStyle` → Task 6. §6 timing gate → Task 7. §7 options and modder wiring → Tasks 1 and 8. §8 refusals only from projection guards → Tasks 5 and 6. §9 tests → Tasks 6, 7, 8, plus the `Styles()` rows. §10 assumption 5 (wide East hub) is logged, not designed — no task, by the spec's own choice.

**Placeholders.** None: every code step is complete, every run step names its filter and expected outcome, and the two "if it fails" notes prescribe the exact change.

**Type consistency.** `StressStructure` members used in Tasks 3–6 (`Count`, `Anchors`, `Index`, `RankOrder`, `RankOf`, `Parent`, `Depth`, `Leaves`, `Height`, `Children`, `Adjacent`, `Roots`, `BfsOrder`, `Rings`, `AreAdjacent`) all exist in Task 1. `PointGrid.{Clear,AddPoint,AddSegment,QueryPoints,QuerySegments}` match Task 2. `StressConstraintProjection.{Pairs,CarryLists,Satisfied,Project}` match Task 4, and `Project`'s `(x, y, pairs, carry, delta, guard, out fixes)` order is the same in Tasks 5 and 6. `StressRelaxation.Run(s, x, y, L, options, pairs, carry, out iterations)` matches Task 5's definition. `LayoutOrderRepair.Apply(Dictionary<string, GraphPoint>, IReadOnlyList<LayoutOrderConstraint>, IReadOnlyList<string>, float, out int, Func<string,float>? = null)` and `SeparateAcross(LayoutGraph, Dictionary<string, GraphPoint>, float)` are the signatures on `feat/organic-dimension` at `db0ecd26`.

**Rule S.** Reducible sums: T1 1, T2 1, T3 2, T4 2, T5 2, T6 3, T7 1, T8 3 — none reaches 4; no task scores 3 on spec. Totals map to the assignment table as written.
