# Organic v2 — Framework Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** `ComponentLayout` packs link components as separate islands (merging only on constraint pairs that cross components, largest island first), and `OrganicLayout` lays one island as rigid bodies — fans, rings, each source's private tree laid by a column cascade with joins between their parents — placed by a force simulation over the bodies.

**Architecture:** `ComponentLayout` narrows its merge and root rules to cross-component constrained cards and sorts free bands largest-first. `OrganicCascade` returns to columns by depth with stacked subtrees, a leading parent, a clamped join move and a chain wrap. `OrganicSimulation` gains `SimulateBodies` (boxes as particles). `OrganicLayout` partitions the condensed core into bodies, lays each tree body with the cascade, simulates the bodies when there are several, separates them rigidly, opens rings and fans, and hands the bodies to the gather and tighten passes as clusters. `OrganicGather` refuses to lift a wrapped chain link onto its upstream row.

**Tech Stack:** C# / .NET 10, xUnit (`tests/Darkraise.Tests`), `Darkraise.Win32UI.Layout.Graph`, `Darkraise.Win32UI.Controls.NodeGraph`.

**Spec:** `docs/superpowers/specs/2026-08-26-win32ui-organic-v2-islands-bodies-design.md`

## Global Constraints

- Branch: `feat/organic-v2` in `D:\Repositories\Personal\darkraise-framework` (off `feat/organic-gather`; the owner merges).
- Deterministic: no randomness; ties by rank, then id; every existing property test (`LayoutPropertyTests`) keeps passing at the new defaults.
- Defaults from the spec: `MinimumGap` 32, `FoldColumns` 8 (values below 2 read as 2), `FoldDepth` removed, `AspectRatio` kept (read by the packer, not the cascade).
- Card = footprint, as today; the cascade never places attached nodes.
- **Verification order (spec §9):** each task runs only its own filtered tests plus the Organic/Component/Property filter named in its steps. The full framework suite runs only after the owner has passed the `begin.svr` pictures (modder plan, task M4). Do not run the full suite from this plan.
- Run `dotnet build-server shutdown` after every build or test run. Run every `dotnet` command from `D:\Repositories\Personal\darkraise-framework` with the absolute project path.
- Commit messages: `<type>(<scope>): <subject>`, no session trailer.

## File Structure

| File | Responsibility |
|---|---|
| `src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs` | islands: bands, merge on cross-component pairs only, largest-first packing |
| `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs` | options: `MinimumGap` added, `FoldDepth` removed |
| `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs` | the tree placer for one body: columns, stacking, joins, chain wrap |
| `src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs` | `SimulateBodies` beside the existing per-card simulation |
| `src/Darkraise.Win32UI/Layout/Graph/OrganicGather.cs` | the wrapped-link refusal |
| `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` | bodies: partition, cascade per body, simulate, separate, open, clusters |
| `tests/Darkraise.Tests/Win32UI/Layout/*Tests.cs` | one test file per class above |
| `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs` | the side-port routing regression |

---

### Task 1: Islands in `ComponentLayout`

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/ComponentLayoutTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: no signature change; `ComponentLayout.MergeBands(List<List<int>> components, HashSet<int> constrained)` keeps its signature and is now called with the cross-component constrained set.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Tests/Win32UI/Layout/ComponentLayoutTests.cs`, replace the test `ComponentsWithOverlappingConstrainedRanksMergeIntoOneBand` with:

```csharp
    [Fact]
    public void ComponentsWithOverlappingCrossConstrainedRanksMergeIntoOneBand()
    {
        // Ranks: a 0, c 1, d 2, b 3. Constraints a→d and b→c each cross the two chains, so the
        // chains' cross-constrained ranges [0, 3] and [1, 2] overlap: one band, laid out together.
        var graph = new LayoutGraph(
            [Node("a"), Node("c"), Node("d"), Node("b")],
            [new("a", "b"), new("c", "d")],
            [new("a", "d"), new("b", "c")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(0f, result.Positions["c"].X);
        Assert.Equal(36f, result.Positions["c"].Y);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
    }

    [Fact]
    public void ComponentsWithOnlyInternalConstraintsStaySeparate()
    {
        // The same ranks, but every constraint stays inside its own chain: the bands have nothing
        // to say to each other and sit side by side on the shelf.
        var graph = new LayoutGraph(
            [Node("a"), Node("c"), Node("d"), Node("b")],
            [new("a", "b"), new("c", "d")],
            [new("a", "b"), new("c", "d")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void AFreeBandIsNeverDroppedUnderAConstrainedOne()
    {
        // r and s are lone code roots, r before s; the chain c→d ranks between them but is
        // constrained only inside itself, so it is a free band: first on the shelf, top row.
        var graph = new LayoutGraph(
            [Node("r"), Node("c"), Node("d"), Node("s")],
            [new("c", "d")],
            [new("r", "s"), new("c", "d")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 600f } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["c"]);
        Assert.Equal(0f, result.Positions["r"].Y);
        Assert.True(result.Positions["r"].X > result.Positions["d"].X);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void TheLargestIslandComesFirst()
    {
        // a→b is listed first but x→y→z is the bigger island, so it leads the shelf.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("x"), Node("y"), Node("z")],
            [new("a", "b"), new("x", "y"), new("y", "z")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { ShelfWidth = 600f } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["x"]);
        Assert.Equal(new GraphPoint(232f, 0f), result.Positions["a"]);
    }
```

And replace the body of `SeparateKeepsIsolatedNodesAsBands` (the larger band now leads) with:

```csharp
    [Fact]
    public void SeparateKeepsIsolatedNodesAsBands()
    {
        var graph = new LayoutGraph([Node("p"), Node("a"), Node("b")], [new("a", "b")]);
        var result = new ComponentLayout { Inner = new HierarchicalLayout(), Options = new() { IsolatedNodes = IsolatedNodePlacement.Separate, ShelfWidth = 400f } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["p"]);
    }
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ComponentLayoutTests"`
Expected: `ComponentsWithOnlyInternalConstraintsStaySeparate` (c at (0, 36), merged), `AFreeBandIsNeverDroppedUnderAConstrainedOne`, `TheLargestIslandComesFirst` and `SeparateKeepsIsolatedNodesAsBands` fail; the rest pass. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Narrow the constrained set to cross-component cards**

In `src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs`, replace

```csharp
        var constrained = new HashSet<int>();
        foreach (var constraint in graph.OrderConstraints)
        {
            constrained.Add(index[constraint.BeforeId]);
            constrained.Add(index[constraint.AfterId]);
        }

        var components = Components(anchors.Count, adjacent);
```

with

```csharp
        // Only a constraint whose ends lie in different components says anything about where two
        // bands go; one inside a component is the inner layout's to hold, and counting it here
        // glued every island of a script into one band.
        var components = Components(anchors.Count, adjacent);
        var componentOf = new int[anchors.Count];
        for (int c = 0; c < components.Count; c++)
            foreach (int i in components[c])
                componentOf[i] = c;
        var constrained = new HashSet<int>();
        foreach (var constraint in graph.OrderConstraints)
        {
            int u = index[constraint.BeforeId];
            int v = index[constraint.AfterId];
            if (componentOf[u] == componentOf[v])
                continue;
            constrained.Add(u);
            constrained.Add(v);
        }
```

- [ ] **Step 4: Pack the largest free island first**

In the same file, replace

```csharp
        float shelfWidth = PackShelves(bands, positions);
```

with

```csharp
        // Free bands lead, the largest island first, so a script's world lands top-left and the
        // small code-root bands gather on the last shelf in their compiled order.
        var free = bands
            .Select((band, i) => (Band: band, Index: i))
            .Where(t => t.Band.Roots.Count == 0)
            .OrderByDescending(t => t.Band.Width * t.Band.Height)
            .ThenBy(t => t.Index)
            .Select(t => t.Band)
            .ToList();
        bands = free.Concat(bands.Where(band => band.Roots.Count > 0)).ToList();
        float shelfWidth = PackShelves(bands, positions);
```

and change the class summary's sentence "Components are ordered by their lowest-ranked member, and consecutive components whose constrained-node rank ranges overlap are merged into one band and laid out together — stacking those would put a later-ranked node above an earlier one; a run of one-node constrained components becomes one row." to "Components whose constraints all stay inside them are free bands, packed largest first; components joined by a constraint whose ends lie in different components are ordered by their lowest such rank, and consecutive ones whose cross-constrained rank ranges overlap are merged into one band and laid out together — stacking those would put a later-ranked node above an earlier one; a run of one-node constrained components becomes one row."

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ComponentLayoutTests|FullyQualifiedName~LayoutPropertyTests"`
Expected: all pass. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs tests/Darkraise.Tests/Win32UI/Layout/ComponentLayoutTests.cs
git commit -m "feat(layout): bands merge only on constraints that cross them"
```

---

### Task 2: `MinimumGap` on the options

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `OrganicLayoutOptions.MinimumGap` (`float`, default 32). Task 3 passes it to the cascade; Task 6 reads it. `FoldDepth` stays until Task 6 removes it with its last reader.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`, add after `AspectRatioDefaultsToOnePointSix`:

```csharp
    [Fact]
    public void MinimumGapDefaultsToOneRouterCorridor()
    {
        Assert.Equal(32f, new OrganicLayoutOptions().MinimumGap);
    }
```

- [ ] **Step 2: Run it to see it fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~MinimumGapDefaultsToOneRouterCorridor"`
Expected: compile error — no such property. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Add the option**

In `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`, add after `TightenRounds`:

```csharp
    /// <summary>The least gap before a column, whatever <see cref="LayerSpacing"/> says — one router corridor, two margins and a lane, so a link can pass between columns.</summary>
    public float MinimumGap { get; init; } = 32f;
```

and change the `FoldColumns` line to

```csharp
    /// <summary>A chain of more than this many cards wraps under its own first card; values below 2 read as 2.</summary>
    public int FoldColumns { get; init; } = 8;
```

- [ ] **Step 4: Run the test**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~MinimumGapDefaultsToOneRouterCorridor"`
Expected: 1 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "feat(layout): MinimumGap option on the organic layout"
```

---

### Task 3: The tree placer — `OrganicCascade` back to columns, with joins and a chain wrap

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs` (whole file replaced)
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs` (whole file replaced)
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` (the one `OrganicCascade.Place` call)

**Interfaces:**
- Consumes: Task 2's `OrganicLayoutOptions.MinimumGap` and `FoldColumns`. `OrganicSubstructures.Depths(List<int>, List<int>[], int[])` and the test helper `OrganicSubstructuresTests.Adjacency(int, params (int From, int To)[])` exist.
- Produces: `OrganicCascade.Place(List<int> ids, List<int>[] outgoing, List<int>[] incoming, int[] rank, Dictionary<int, int> depth, Func<int, (float W, float H)> size, float columnGap, float rowGap, float edgeSpacing, HashSet<int> pinned, int foldColumns, float minimumGap)` — the last two parameters replace `float aspectRatio`. Task 6 is its only other caller.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Replace the tests**

Replace `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs` with:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(int n, List<int>[] o, List<int>[] i, HashSet<int>? pinned = null, float edgeSpacing = 0f, int fold = 8, float minimumGap = 0f)
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(ids, o, i, Rank(n), depth, _ => (40f, 20f), 40f, 16f, edgeSpacing, pinned ?? [], fold, minimumGap);
    }

    private static (List<int>[] Outgoing, List<int>[] Incoming) Chain(int n) =>
        Adjacency(n, Enumerable.Range(0, n - 1).Select(k => (k, k + 1)).ToArray());

    private static void AssertNoOverlap(Dictionary<int, (float X, float Y)> at)
    {
        var ids = at.Keys.OrderBy(id => id).ToList();
        for (int a = 0; a < ids.Count; a++)
            for (int b = a + 1; b < ids.Count; b++)
            {
                var p = at[ids[a]];
                var q = at[ids[b]];
                bool overlap = p.X < q.X + 40f && q.X < p.X + 40f && p.Y < q.Y + 20f && q.Y < p.Y + 20f;
                Assert.False(overlap, $"{ids[a]} at {p} overlaps {ids[b]} at {q}");
            }
    }

    [Fact]
    public void AWideFanWidensTheGapForItsChannels()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        Assert.Equal(80f, Place(7, o, i)[1].X);
        Assert.Equal(96f, Place(7, o, i, edgeSpacing: 8f)[1].X);
    }

    [Fact]
    public void TheGapIsNeverNarrowerThanTheMinimum()
    {
        var (o, i) = Chain(2);
        Assert.Equal(80f, Place(2, o, i)[1].X);
        Assert.Equal(100f, Place(2, o, i, minimumGap: 60f)[1].X);
        Assert.Equal(80f, Place(2, o, i, minimumGap: 10f)[1].X);
    }

    [Fact]
    public void AChainIsOneRow()
    {
        var (o, i) = Chain(3);
        var at = Place(3, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
    }

    [Fact]
    public void ChildrenStackBesideTheirParentLevelWithTheFirst()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((80f, 72f), at[3]);
    }

    [Fact]
    public void SubtreeHeightsSumSoBranchesNeverInterleave()
    {
        // 1 has two children of its own, so its subtree is 56 tall and 2 starts below it.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (1, 3), (1, 4));
        var at = Place(5, o, i);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[3]);
        Assert.Equal((160f, 36f), at[4]);
        Assert.Equal((80f, 72f), at[2]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AJoinMovesToItsParentsMeanRow()
    {
        // 3 has parents 1 and 2 and hangs off 2, the last-ranked one; as 2's only child it is free
        // to move, and its parents' middles are 10 and 46, so it lands with its middle at 28.
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i, [1, 2]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((160f, 18f), at[3]);
    }

    [Fact]
    public void AJoinNeverPassesTheSiblingsAroundIt()
    {
        // 4 has parents 1 and 2 and hangs off 2 after 2's own child 3. Its parents' mean row is
        // above 3, but 3 comes first in 2's list, so 4 stays just below 3's subtree.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (2, 3), (2, 4), (1, 4));
        var at = Place(5, o, i, [1, 2, 3, 4]);
        Assert.Equal((160f, 36f), at[3]);
        Assert.Equal((160f, 72f), at[4]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void ALongChainWrapsUnderItself()
    {
        var (o, i) = Chain(12);
        var at = Place(12, o, i, fold: 4);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((0f, 36f), at[4]);
        Assert.Equal((240f, 36f), at[7]);
        Assert.Equal((0f, 72f), at[8]);
        Assert.Equal((240f, 72f), at[11]);
        Assert.Equal(4, at.Values.Select(p => p.X).Distinct().Count());
        AssertNoOverlap(at);
    }

    [Fact]
    public void AWrappedChainPushesTheNextSiblingBelowItsRows()
    {
        // 0 has children 1 and 2; 1 starts a chain of six that wraps after four, so 2 sits below
        // both rows of that chain.
        var (o, i) = Adjacency(8, (0, 1), (0, 2), (1, 3), (3, 4), (4, 5), (5, 6), (6, 7));
        var at = Place(8, o, i, fold: 4);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((320f, 0f), at[5]);
        Assert.Equal((80f, 36f), at[6]);
        Assert.Equal((80f, 72f), at[2]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void AFoldBelowTwoReadsAsTwo()
    {
        var (o, i) = Chain(5);
        Assert.Equal(Place(5, o, i, fold: 2), Place(5, o, i, fold: 0));
        Assert.Equal(2, Place(5, o, i, fold: 1).Values.Select(p => p.X).Distinct().Count());
    }

    [Fact]
    public void FreeSiblingsReorderTowardWhatTheyLinkToButPinnedOnesDoNot()
    {
        // Root 0 sits at the top. Root 1 has children 2 and 3; 3 leads to 4, which 0 also links
        // to, so 3's branch is pulled up toward 0 — unless the siblings are pinned.
        var (o, i) = Adjacency(5, (0, 4), (1, 2), (1, 3), (3, 4));
        var free = Place(5, o, i);
        var pinned = Place(5, o, i, [2, 3]);
        Assert.True(free[3].Y < free[2].Y, $"free: 2 at {free[2].Y}, 3 at {free[3].Y}");
        Assert.NotEqual(free[2], pinned[2]);
    }

    [Fact]
    public void EverySiblingSetKeepsRankOrderAndNothingOverlaps()
    {
        // Every sibling pinned, so the rows must hold rank order rather than the reorder's. 6 hangs
        // off 3, its deeper parent, so it is not one of 2's stacked children.
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        var at = Place(7, o, i, [1, 2, 3, 4, 5, 6]);
        AssertNoOverlap(at);
        foreach (var (parent, children) in new[] { (0, new[] { 1, 2 }), (1, new[] { 3, 4 }) })
            for (int k = 1; k < children.Length; k++)
            {
                var a = at[children[k - 1]];
                var b = at[children[k]];
                Assert.True(b.Y > a.Y || (b.Y == a.Y && b.X > a.X), $"{children[k]} does not sort after {children[k - 1]} under {parent}");
            }
    }

    [Fact]
    public void NothingOverlapsInAColumn()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        var at = Place(7, o, i);
        foreach (var column in at.GroupBy(p => p.Value.X))
        {
            var sorted = column.OrderBy(p => p.Value.Y).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Value.Y >= sorted[k - 1].Value.Y + 20f + 16f - 0.01f);
        }
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: compile error — `Place` has no twelfth parameter. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Replace `OrganicCascade`**

Replace `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs` with:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade lays one tree body: columns by link depth, every card's children stacked
/// immediately to its right in list order with subtree heights summed so no two branches
/// interleave, and a parent level with its first child, so a chain runs right along one row. A
/// chain longer than <c>foldColumns</c> cards wraps under its own first card, so a long run
/// snakes instead of running off. A join — a card with several parents — hangs off the deepest,
/// last-ranked one for its column and its stacking, then moves with its subtree to its parents'
/// mean row, never past the siblings above and below it in its parent's list, so its links leave
/// its parents sideways and every sibling set keeps its order; whatever then overlaps in a column
/// is pushed down in row order. Siblings the constraints do not pin are sorted toward what they
/// link to outside their branch, which reads a first layout, so the layout runs twice. With an
/// edge spacing, the gap before a column that two or more links enter grows to a channel per
/// link plus one; no gap is narrower than <c>minimumGap</c>.
/// </summary>
internal static class OrganicCascade
{
    internal static Dictionary<int, (float X, float Y)> Place(
        List<int> ids,
        List<int>[] outgoing,
        List<int>[] incoming,
        int[] rank,
        Dictionary<int, int> depth,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap,
        float edgeSpacing,
        HashSet<int> pinned,
        int foldColumns,
        float minimumGap)
    {
        int fold = Math.Max(2, foldColumns);
        float gapFloor = MathF.Max(columnGap, minimumGap);
        var members = ids.ToHashSet();
        var children = ids.ToDictionary(id => id, _ => new List<int>());
        var parentsOf = new Dictionary<int, List<int>>();
        var roots = new List<int>();
        foreach (int id in ids.OrderBy(id => rank[id]))
        {
            var parents = incoming[id].Where(p => members.Contains(p) && p != id && depth[p] < depth[id]).ToList();
            parentsOf[id] = parents;
            if (parents.Count == 0)
            {
                roots.Add(id);
                continue;
            }

            children[HangParent(id)].Add(id);
        }

        int HangParent(int id) => parentsOf[id].OrderByDescending(p => depth[p]).ThenByDescending(p => rank[p]).First();

        // A card's column is its depth, except inside a long chain: the k-th card of a run of
        // single children sits at the run's first column plus k modulo the fold, and the card that
        // starts a fold row goes under the run's first card instead of beside its parent.
        var column = new Dictionary<int, int>(ids.Count);
        var wraps = new HashSet<int>();
        void Assign(int id, int col, int runStart, int run)
        {
            column[id] = col;
            foreach (int child in children[id])
            {
                if (children[id].Count != 1)
                {
                    Assign(child, col + 1, child, 0);
                    continue;
                }

                int next = run + 1;
                int start = run == 0 ? id : runStart;
                if (next % fold == 0)
                {
                    wraps.Add(child);
                    Assign(child, column[start], start, next);
                }
                else
                {
                    Assign(child, col + 1, start, next);
                }
            }
        }

        foreach (int root in roots)
            Assign(root, 0, root, 0);

        int columns = column.Values.Max() + 1;
        var columnWidth = new float[columns];
        var arriving = new int[columns];
        foreach (int id in ids)
        {
            columnWidth[column[id]] = MathF.Max(columnWidth[column[id]], size(id).W);
            foreach (int target in outgoing[id])
                if (members.Contains(target) && target != id)
                    arriving[column[target]]++;
        }

        // Orthogonal edges want a channel each in the gap before a column they enter; every gap
        // is at least the floor, so the router has a corridor between columns.
        var x = new float[columns];
        for (int c = 1; c < columns; c++)
        {
            float gap = edgeSpacing > 0f && arriving[c] > 1 ? MathF.Max(gapFloor, (arriving[c] + 1) * edgeSpacing) : gapFloor;
            x[c] = x[c - 1] + columnWidth[c - 1] + gap;
        }

        var height = new Dictionary<int, float>();
        float Height(int id)
        {
            if (height.TryGetValue(id, out float h))
                return h;
            float own = size(id).H;
            var kids = children[id];
            float stacked;
            if (kids.Count == 1 && wraps.Contains(kids[0]))
                stacked = own + rowGap + Height(kids[0]);
            else
                stacked = kids.Count == 0 ? 0f : kids.Sum(Height) + ((kids.Count - 1) * rowGap);
            return height[id] = MathF.Max(own, stacked);
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            height.Clear();
            placed.Clear();
            LayOut();
        }

        return placed;

        float Middle(int id) => placed[id].Y + (size(id).H / 2f);

        void ReorderSiblings()
        {
            foreach (int parent in ids.Where(id => children[id].Count > 1 && !children[id].Any(pinned.Contains)))
            {
                var list = children[parent];
                var branch = new Dictionary<int, HashSet<int>>();
                foreach (int child in list)
                {
                    var own = new HashSet<int>();
                    var stack = new Stack<int>([child]);
                    while (stack.Count > 0)
                    {
                        int node = stack.Pop();
                        if (!own.Add(node))
                            continue;
                        foreach (int grandchild in children[node])
                            stack.Push(grandchild);
                    }

                    branch[child] = own;
                }

                var key = new Dictionary<int, (float Y, float X)>();
                foreach (int child in list)
                {
                    var outside = branch[child]
                        .OrderBy(node => node)
                        .SelectMany(node => outgoing[node].Concat(incoming[node]))
                        .Where(n => members.Contains(n) && n != parent && !branch[child].Contains(n))
                        .ToList();
                    key[child] = outside.Count == 0
                        ? (Middle(child), placed[child].X)
                        : (outside.Average(Middle), outside.Average(n => placed[n].X));
                }

                children[parent] = list.OrderBy(child => key[child].Y).ThenBy(child => key[child].X).ThenBy(child => rank[child]).ToList();
            }
        }

        void MoveSubtree(int id, float delta)
        {
            var stack = new Stack<int>([id]);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                placed[node] = (placed[node].X, placed[node].Y + delta);
                foreach (int child in children[node])
                    stack.Push(child);
            }
        }

        void LayOut()
        {
            void Put(int id, float top)
            {
                placed[id] = (x[column[id]] + ((columnWidth[column[id]] - size(id).W) / 2f), top);
                var kids = children[id];
                if (kids.Count == 1 && wraps.Contains(kids[0]))
                {
                    Put(kids[0], top + size(id).H + rowGap);
                    return;
                }

                float cursor = top;
                foreach (int child in kids)
                {
                    Put(child, cursor);
                    cursor += Height(child) + rowGap;
                }
            }

            float band = 0f;
            foreach (int root in roots)
            {
                Put(root, band);
                band += Height(root) + rowGap;
            }

            // A join moves with its subtree to its parents' mean row — but never past the sibling
            // above or below it in its parent's list, so every ordered set keeps its order.
            foreach (int id in ids.Where(id => parentsOf[id].Count > 1).OrderBy(id => rank[id]))
            {
                var siblings = children[HangParent(id)];
                int at = siblings.IndexOf(id);
                float lowest = at > 0 ? placed[siblings[at - 1]].Y + size(siblings[at - 1]).H + rowGap : float.NegativeInfinity;
                float highest = at + 1 < siblings.Count ? placed[siblings[at + 1]].Y - rowGap - size(id).H : float.PositiveInfinity;
                float mean = parentsOf[id].Average(Middle) - (size(id).H / 2f);
                float target = MathF.Max(lowest, MathF.Min(highest, mean));
                MoveSubtree(id, target - placed[id].Y);
            }

            // Whatever now overlaps in a column is pushed down, in row order.
            foreach (var col in ids.GroupBy(id => column[id]).OrderBy(g => g.Key))
            {
                float bottom = float.NegativeInfinity;
                foreach (int id in col.OrderBy(id => placed[id].Y).ThenBy(id => rank[id]))
                {
                    if (!float.IsNegativeInfinity(bottom) && placed[id].Y < bottom + rowGap)
                        placed[id] = (placed[id].X, bottom + rowGap);
                    bottom = placed[id].Y + size(id).H;
                }
            }
        }
    }
}
```

- [ ] **Step 4: Update the call site**

In `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`, change

```csharp
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC, Options.AspectRatio);
```

to

```csharp
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC, Options.FoldColumns, Options.MinimumGap);
```

- [ ] **Step 5: Run the cascade tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: 14 passed, 0 failed. If `AJoinMovesToItsParentsMeanRow` reports 3 at a Y other than 18, print the positions: the parents' middles must be 10 and 46 (1 at row 0, 2 at row 36) and the join, 2's only child, has no sibling clamps. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Run the Organic layout tests that still exist**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicLayoutTests|FullyQualifiedName~LayoutPropertyTests"`
Expected: `AWideFlowFoldsTowardTheAspect` fails (the fold is gone; Task 6 removes the test) and everything else passes. Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs
git commit -m "feat(layout): cascade returns to columns with joins and a chain wrap"
```

---

### Task 4: `SimulateBodies`

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs`

**Interfaces:**
- Consumes: the constants already in `OrganicSimulation` (`Iterations`, `SpringStrength`, `RepulsionRangeInSprings`, `RepulsionCap`, `FlowStrength`, `GravityStrength`, `InitialStep`).
- Produces: `OrganicSimulation.SimulateBodies(List<int> ids, List<(int A, int B)> links, int[] rank, Func<int, (float W, float H)> size, float springLength, float repulsionStrength)` returning top-left corners per id. Task 6 calls it.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs`, add before the closing brace of the class:

```csharp
    private static (float W, float H) Box(int id) => id == 0 ? (200f, 40f) : (40f, 40f);

    [Fact]
    public void TwoLinkedBodiesRestAboutASpringApartEdgeToEdgeAndDeterministic()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var a = OrganicSimulation.SimulateBodies([0, 1], [(0, 1)], Rank(2), Box, spring, repulsion);
        var b = OrganicSimulation.SimulateBodies([0, 1], [(0, 1)], Rank(2), Box, spring, repulsion);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[1], b[1]);
        Assert.True(a[1].X > a[0].X + 200f, $"flow bias: the target's box sits right of the source's; {a[0]} → {a[1]}");
        float gap = a[1].X - (a[0].X + 200f);
        Assert.InRange(gap, spring * 0.5f, spring * 2f);
    }

    [Fact]
    public void ABodyLinkedToTwoOthersLandsBetweenThemAndRightOfBoth()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var at = OrganicSimulation.SimulateBodies([0, 1, 2], [(0, 2), (1, 2)], Rank(3), _ => (40f, 40f), spring, repulsion);
        float lo = MathF.Min(at[0].Y, at[1].Y) - 40f;
        float hi = MathF.Max(at[0].Y, at[1].Y) + 40f;
        Assert.InRange(at[2].Y, lo, hi);
        Assert.True(at[2].X > at[0].X && at[2].X > at[1].X, $"{at[0]}, {at[1]}, {at[2]}");
    }

    [Fact]
    public void SeparatedBodiesNeverOverlap()
    {
        float spring = 80f;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        var ids = Enumerable.Range(0, 6).ToList();
        var links = new List<(int A, int B)> { (0, 1), (0, 2), (1, 3), (2, 3), (3, 4), (3, 5) };
        var at = OrganicSimulation.SimulateBodies(ids, links, Rank(6), Box, spring, repulsion);
        OrganicSimulation.Separate(at, Rank(6), Box, 40f, 16f);
        for (int a = 0; a < 6; a++)
            for (int b = a + 1; b < 6; b++)
            {
                var (aw, ah) = Box(a);
                var (bw, bh) = Box(b);
                bool overlap = at[a].X < at[b].X + bw && at[b].X < at[a].X + aw && at[a].Y < at[b].Y + bh && at[b].Y < at[a].Y + ah;
                Assert.False(overlap, $"{a} at {at[a]} overlaps {b} at {at[b]}");
            }
    }
```

- [ ] **Step 2: Run them to see them fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicSimulationTests"`
Expected: compile error — no `SimulateBodies`. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Add `SimulateBodies`**

In `src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs`, add after the `Simulate` method (before `Separate`):

```csharp
    /// <summary>
    /// Force simulation over rigid bodies: each id is a box whose centre is the particle. A spring
    /// per link rests at the spring length plus the two boxes' half-extents along it, so linked
    /// boxes settle a spring apart edge to edge; repulsion acts on the gap between two boxes, with
    /// the local cutoff widened by the widest box; gravity toward the centroid; the flow bias keeps
    /// a link's source box left of its target box by the spring length. Seeded on a diagonal in
    /// rank order, boxes end to end, so there is no randomness. Returns top-left corners.
    /// </summary>
    internal static Dictionary<int, (float X, float Y)> SimulateBodies(
        List<int> ids,
        List<(int A, int B)> links,
        int[] rank,
        Func<int, (float W, float H)> size,
        float springLength,
        float repulsionStrength)
    {
        var order = ids.OrderBy(id => rank[id]).ThenBy(id => id).ToArray();
        int n = order.Length;
        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[order[i]] = i;

        var w = new float[n];
        var h = new float[n];
        var x = new float[n];
        var y = new float[n];
        float seedX = 0f, seedY = 0f;
        for (int i = 0; i < n; i++)
        {
            (w[i], h[i]) = size(order[i]);
            x[i] = seedX + (w[i] / 2f);
            y[i] = seedY + (h[i] / 2f);
            seedX += w[i] + springLength;
            seedY += h[i] + springLength;
        }

        var pairs = new List<(int A, int B)>();
        foreach (var (a, b) in links)
            if (index.TryGetValue(a, out int ia) && index.TryGetValue(b, out int ib) && ia != ib)
                pairs.Add((ia, ib));

        float widest = 0f;
        for (int i = 0; i < n; i++)
            widest = MathF.Max(widest, MathF.Max(w[i], h[i]));
        float range = (RepulsionRangeInSprings * springLength) + widest;
        float range2 = range * range;

        // Half of a box's extent along a unit direction: its width's share horizontally, its
        // height's share vertically.
        float Half(int i, float ux, float uy) => (MathF.Abs(ux) * w[i] / 2f) + (MathF.Abs(uy) * h[i] / 2f);

        var fx = new float[n];
        var fy = new float[n];
        for (int step = 0; step < Iterations; step++)
        {
            float cooling = InitialStep * (1f - ((float)step / Iterations));
            Array.Clear(fx);
            Array.Clear(fy);

            float cx = 0f, cy = 0f;
            for (int i = 0; i < n; i++)
            {
                cx += x[i];
                cy += y[i];
            }

            cx /= n;
            cy /= n;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    float dx = x[j] - x[i];
                    float dy = y[j] - y[i];
                    float d2 = MathF.Max((dx * dx) + (dy * dy), 1f);
                    if (d2 > range2)
                        continue;
                    float d = MathF.Sqrt(d2);
                    float gap = MathF.Max(d - Half(i, dx / d, dy / d) - Half(j, dx / d, dy / d), 1f);
                    float push = MathF.Min(repulsionStrength / (gap * gap), RepulsionCap) / d;
                    fx[i] -= push * dx;
                    fy[i] -= push * dy;
                    fx[j] += push * dx;
                    fy[j] += push * dy;
                }

                fx[i] += (cx - x[i]) * GravityStrength;
                fy[i] += (cy - y[i]) * GravityStrength;
            }

            foreach (var (a, b) in pairs)
            {
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float d = MathF.Max(MathF.Sqrt((dx * dx) + (dy * dy)), 1f);
                float rest = springLength + Half(a, dx / d, dy / d) + Half(b, dx / d, dy / d);
                float pull = (d - rest) * SpringStrength / d;
                fx[a] += pull * dx;
                fy[a] += pull * dy;
                fx[b] -= pull * dx;
                fy[b] -= pull * dy;

                float shortfall = (x[a] + (w[a] / 2f) + springLength + (w[b] / 2f)) - x[b];
                if (shortfall > 0f)
                {
                    fx[b] += shortfall * FlowStrength;
                    fx[a] -= shortfall * FlowStrength;
                }
            }

            for (int i = 0; i < n; i++)
            {
                float len = MathF.Max(MathF.Sqrt((fx[i] * fx[i]) + (fy[i] * fy[i])), 1e-3f);
                float scale = MathF.Min(len, cooling) / len;
                x[i] += fx[i] * scale;
                y[i] += fy[i] * scale;
            }
        }

        var placed = new Dictionary<int, (float X, float Y)>(n);
        for (int i = 0; i < n; i++)
            placed[order[i]] = (MathF.Round(x[i] - (w[i] / 2f)), MathF.Round(y[i] - (h[i] / 2f)));
        return placed;
    }
```

Then change the class summary's first sentence to: "The force side of the organic layout, and the geometry it shares with the cascade path: a deterministic spring–repulsion simulation over cards (for consumers of the old path) and over rigid bodies, overlap separation, shrink-wrap compaction, rings, and the spokes on their hubs' fans."

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicSimulationTests"`
Expected: all pass. If `TwoLinkedBodiesRestAboutASpringApartEdgeToEdgeAndDeterministic` reports a gap outside 40–160, print `a[0]` and `a[1]`: the rest length for two boxes 200 and 40 wide along a horizontal link is 80 + 100 + 20 = 200 centre to centre, i.e. a gap of 80 edge to edge; the flow bias holds the same. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs
git commit -m "feat(layout): force simulation over rigid bodies"
```

---

### Task 5: The gather never lifts a wrapped link onto its upstream row

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicGather.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicGatherTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: no signature change.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicGatherTests.cs`, add before the closing brace of the class:

```csharp
    [Fact]
    public void AWrappedLinkIsNeverLiftedOntoItsUpstreamRow()
    {
        // 0 → 1 runs right; 1 → 2 is a wrapped chain link: 2 sits left of and below 1. Nothing
        // stands above 2, so the gather would lift it level with 1 — and then the two ends of a
        // backward link share a row and the router has no way between them. It may rise, but not
        // onto 1's row.
        var (o, _) = Adjacency(3, (0, 1), (1, 2));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (200f, 0f), [2] = (100f, 300f) };
        OrganicGather.Run(at, Size, o, [], Rank(3), 40f, 16f, null);
        Assert.True(at[2].Y >= at[1].Y + 20f, $"2 at {at[2]} shares 1's row at {at[1]}");
        Assert.True(at[2].Y < 300f, $"2 did not move at all: {at[2]}");
    }
```

- [ ] **Step 2: Run it to see it fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~AWrappedLinkIsNeverLiftedOntoItsUpstreamRow"`
Expected: FAIL — 2 ends on row 0 beside 1. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Add the refusal**

In `src/Darkraise.Win32UI/Layout/Graph/OrganicGather.cs`, replace

```csharp
        // A pair the placement already violates is the order repair's to fix; a move is refused
        // only when it breaks a pair that held before it.
        var held = new bool[ordered.Count + links.Count];

        void Snapshot()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                held[j] = py[v] > py[u] || (py[v] == py[u] && px[v] > px[u]);
            }

            for (int j = 0; j < links.Count; j++)
                held[ordered.Count + j] = flow[j] == 0 || Flow(links[j].A, links[j].B) == flow[j];
        }

        bool Sorted()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                if (held[j] && !(py[v] > py[u] || (py[v] == py[u] && px[v] > px[u])))
                    return false;
            }

            for (int j = 0; j < links.Count; j++)
                if (held[ordered.Count + j] && flow[j] != 0 && Flow(links[j].A, links[j].B) != flow[j])
                    return false;
            return true;
        }
```

with

```csharp
        // A wrapped chain link — its downstream end left of its upstream end — keeps its ends on
        // separate rows: lifted level, a backward link has no way between the two cards.
        bool Apart(int j)
        {
            var (a, b) = links[j];
            return py[a] + h[a] <= py[b] || py[b] + h[b] <= py[a];
        }

        // A pair the placement already violates is the order repair's to fix; a move is refused
        // only when it breaks a pair that held before it.
        var held = new bool[ordered.Count + links.Count];
        var heldApart = new bool[links.Count];

        void Snapshot()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                held[j] = py[v] > py[u] || (py[v] == py[u] && px[v] > px[u]);
            }

            for (int j = 0; j < links.Count; j++)
            {
                held[ordered.Count + j] = flow[j] == 0 || Flow(links[j].A, links[j].B) == flow[j];
                heldApart[j] = flow[j] < 0 && Apart(j);
            }
        }

        bool Sorted()
        {
            for (int j = 0; j < ordered.Count; j++)
            {
                var (u, v) = ordered[j];
                if (held[j] && !(py[v] > py[u] || (py[v] == py[u] && px[v] > px[u])))
                    return false;
            }

            for (int j = 0; j < links.Count; j++)
            {
                if (held[ordered.Count + j] && flow[j] != 0 && Flow(links[j].A, links[j].B) != flow[j])
                    return false;
                if (heldApart[j] && !Apart(j))
                    return false;
            }

            return true;
        }
```

and add to the class summary, after "so a chain ends two gaps behind what it flows from and the cascade's columns survive.": " A wrapped chain link's ends stay on separate rows: lifted level, a backward link has no way between them."

- [ ] **Step 4: Run the gather tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicGatherTests"`
Expected: 7 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicGather.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicGatherTests.cs
git commit -m "fix(layout): the gather keeps a wrapped link off its upstream row"
```

---

### Task 6: Bodies in `OrganicLayout`

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` (whole file replaced)
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs` (`FoldDepth` removed, summary rewritten)
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: Task 3's `OrganicCascade.Place(…, int foldColumns, float minimumGap)`, Task 4's `OrganicSimulation.SimulateBodies`, Task 2's `MinimumGap`; `OrganicSimulation.Separate/LayRing/RingRadius/RingBox/PlaceSpokes`, `OrganicSubstructures.*`, `OrganicGather.Run`, `OrganicTighten.Run` as they exist.
- Produces: `OrganicLayout.Compute` with the same public signature; `OrganicLayoutOptions` without `FoldDepth`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Rewrite the layout tests**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`:

Delete `AWideFlowFoldsTowardTheAspect` whole.

Replace `AnOrderRepairNeverLeavesTwoCardsOnOneSpot` with:

```csharp
    [Fact]
    public void ConstrainedSharedCardsEndInOrderWithoutOverlap()
    {
        // Two sources p and q; j is shared, c is q's alone, d is p's alone — three bodies through
        // the simulation, with the four cards order-constrained in rank order. Whatever the
        // springs do, the repair leaves every pair sorted and no two cards on one spot.
        var nodes = new List<LayoutNode> { Node("p"), Node("q"), Node("j"), Node("c"), Node("d") };
        var edges = new List<LayoutEdge> { new("p", "j"), new("q", "j"), new("q", "c"), new("p", "d") };
        var constraints = new List<LayoutOrderConstraint> { new("p", "q"), new("q", "j"), new("j", "c"), new("c", "d") };
        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        Assert.True(result.Applied, result.Refusal);
        var ids = nodes.Select(n => n.Id).ToList();
        for (int i = 0; i < ids.Count; i++)
            for (int k = i + 1; k < ids.Count; k++)
            {
                var a = result.Positions[ids[i]];
                var b = result.Positions[ids[k]];
                bool overlap = a.X < b.X + 40f && b.X < a.X + 40f && a.Y < b.Y + 20f && b.Y < a.Y + 20f;
                Assert.False(overlap, $"{ids[i]} at {a} overlaps {ids[k]} at {b}");
            }

        foreach (var c in constraints)
        {
            var u = result.Positions[c.BeforeId];
            var v = result.Positions[c.AfterId];
            Assert.True(v.Y > u.Y || (v.Y == u.Y && v.X > u.X), $"{c.AfterId} does not sort after {c.BeforeId}");
        }
    }
```

Add after `AChainCascadesIntoARow`:

```csharp
    [Fact]
    public void AnIslandOfOneBodyIsTheCascadeAlone()
    {
        // One source, everything private to it: the cascade's columns and rows, untouched by any
        // simulation — a at r's row a column right, b below a, c a column right of a.
        var graph = new LayoutGraph(
            [Node("r"), Node("a"), Node("b"), Node("c"), Node("d")],
            [new("r", "a"), new("r", "b"), new("a", "c"), new("b", "d")]);
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.Equal(p["r"].Y, p["a"].Y);
        Assert.Equal(p["a"].X, p["b"].X);
        Assert.True(p["b"].Y > p["a"].Y);
        Assert.True(p["a"].X >= p["r"].X + 40f + 32f - 0.01f, $"a at {p["a"].X}, r at {p["r"].X}");
        Assert.True(p["c"].X >= p["a"].X + 40f + 32f - 0.01f);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ASharedCardStandsRightOfAndBetweenItsParents()
    {
        // p and q are sources; j is reached from both, so it is a body of its own, pulled between
        // them by its two springs and right of both by the flow bias.
        var graph = new LayoutGraph([Node("p"), Node("q"), Node("j")], [new("p", "j"), new("q", "j")]);
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.True(p["j"].X > p["p"].X && p["j"].X > p["q"].X, $"p {p["p"]}, q {p["q"]}, j {p["j"]}");
        float lo = MathF.Min(p["p"].Y, p["q"].Y) - 20f;
        float hi = MathF.Max(p["p"].Y, p["q"].Y) + 20f;
        Assert.InRange(p["j"].Y, lo, hi);
    }

    [Fact]
    public void ATreeBodyStaysRigidThroughTheGatherAndTighten()
    {
        // r → a, r → b and s → a: a is shared, b is r's own, so the bodies are {r, b}, {s} and {a}.
        // Whatever the passes do to the bodies, b keeps its column and row against r.
        var graph = new LayoutGraph([Node("r"), Node("s"), Node("a"), Node("b")], [new("r", "a"), new("r", "b"), new("s", "a")]);
        var result = new OrganicLayout { Options = new() { FanOf = _ => FanSpan.East } }.Compute(graph);
        Assert.True(result.Applied);
        var p = result.Positions;
        Assert.Equal(40f + 32f, p["b"].X - p["r"].X);
        Assert.Equal(p["r"].Y, p["b"].Y);
    }

    [Fact]
    public void AFanInsideATreeBodyKeepsItsCircle()
    {
        // r links to h and to x, so r is a hub of its own rather than a spoke of h; h's six leaves
        // fan round h, and the body {r, h} puts h a column right of r.
        var nodes = new List<LayoutNode> { Node("r"), Node("h"), Node("x") };
        var edges = new List<LayoutEdge> { new("r", "h"), new("r", "x") };
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        var hub = Centre(result, "h");
        var radii = Enumerable.Range(0, 6).Select(i => Distance(hub, Centre(result, $"l{i}"))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(result.Positions["r"].X < result.Positions["h"].X);
    }
```

Change `ADeepChainFoldsInsteadOfRunningOff`'s width assertion from `result.Metrics.Width < 40 * 80f` to `result.Metrics.Width < 16 * 80f` (eight columns of cards plus the fan boxes of the chain's two end hubs — the first and last card are spokes of their neighbours); it now proves the chain wrap. `TighteningKeepsTheCascadesColumns` stays as it is.

The three tests below set `FanOf = _ => FanSpan.East` so that no card with a single neighbour is taken for a fan spoke (a spoke leaves the core and would sit on a circle, not in a column).

- [ ] **Step 2: Run the tests to see the new ones fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicLayoutTests"`
Expected: `AnIslandOfOneBodyIsTheCascadeAlone` may already pass; `ASharedCardStandsRightOfAndBetweenItsParents`, `ATreeBodyStaysRigidThroughTheGatherAndTighten` fail (today's cascade hangs `a` off `s` in one drawing; today's tighten moves cards singly). Then `dotnet build-server shutdown`.

- [ ] **Step 3: Remove `FoldDepth` and rewrite the options summary**

Replace `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs` with:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. An island is cut into rigid bodies —
/// fans, rings, each source's private tree — and a tree body is drawn as a cascade: columns by
/// depth, siblings stacked, a chain longer than <see cref="FoldColumns"/> wrapping under itself;
/// several bodies are placed by the force simulation. The gap before a column is never narrower
/// than <see cref="MinimumGap"/>, so the router has a corridor between columns.
/// <see cref="FanOf"/> says per node id how a hub fans its spokes; null fans a hub all round when
/// its spokes all lead the same way (a star) and east when they sit on both sides of the flow
/// (the middle of a chain). Spokes of an east-fanning hub are not spokes at all — they cascade
/// with the rest, the way a flow's leaves read. <see cref="AspectRatio"/> is not read here; it is
/// carried for the consumer that packs the islands.
/// </summary>
public sealed record OrganicLayoutOptions
{
    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    /// <summary>A chain of more than this many cards wraps under its own first card; values below 2 read as 2.</summary>
    public int FoldColumns { get; init; } = 8;

    public int TightenRounds { get; init; } = 6;

    /// <summary>The least gap before a column, whatever <see cref="LayerSpacing"/> says — one router corridor, two margins and a lane, so a link can pass between columns.</summary>
    public float MinimumGap { get; init; } = 32f;

    /// <summary>Width over height the consumer's island packer aims at; the layout itself does not read it.</summary>
    public float AspectRatio { get; init; } = 1.6f;

    public Func<string, FanSpan>? FanOf { get; init; }
}
```

- [ ] **Step 4: Replace `OrganicLayout`**

Replace `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` with:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout of one island. Spokes sit out the placement and go on a circle round their
/// hub afterwards; every loop is condensed to one node; what is left is cut into rigid bodies —
/// each source's private descendants as one tree body drawn by the cascade, every card that two
/// sources reach standing alone — and a single body is the whole drawing while several are placed
/// by the force simulation over their boxes, then separated rigidly. Loops open as rings in the
/// slot the cascade gave them; the gather and the tightening passes move bodies as units; the
/// float order repair runs last and reports through <see cref="LayoutMetrics.Repaired"/>. Run it
/// inside a <see cref="ComponentLayout"/> for a graph of many islands. Deterministic: no
/// randomness, ids always in list order.
/// </summary>
public sealed class OrganicLayout : IGraphLayout
{
    private const int RepairRounds = 32;

    public OrganicLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var anchors = graph.Anchors;
        int n = anchors.Count;
        var positions = new Dictionary<string, GraphPoint>(n);
        if (n == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        var index = new Dictionary<string, int>(n);
        var w = new float[n];
        var h = new float[n];
        var boxX = new float[n];
        var boxY = new float[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            var footprint = graph.Footprint(anchors[i].Id);
            w[i] = footprint.Width;
            h[i] = footprint.Height;
            boxX[i] = footprint.X;
            boxY[i] = footprint.Y;
        }

        var outgoing = new List<int>[n];
        var incoming = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            outgoing[i] = [];
            incoming[i] = [];
        }

        foreach (var edge in graph.Edges)
        {
            int u = index[graph.AnchorOf(edge.SourceId)];
            int v = index[graph.AnchorOf(edge.TargetId)];
            if (u == v)
                continue;
            if (!outgoing[u].Contains(v))
                outgoing[u].Add(v);
            if (!incoming[v].Contains(u))
                incoming[v].Add(u);
        }

        for (int i = 0; i < n; i++)
        {
            outgoing[i].Sort();
            incoming[i].Sort();
        }

        var constrained = new bool[n];
        var pairs = new List<(int U, int V)>(graph.OrderConstraints.Count);
        foreach (var c in graph.OrderConstraints)
        {
            int u = index[c.BeforeId];
            int v = index[c.AfterId];
            constrained[u] = constrained[v] = true;
            pairs.Add((u, v));
        }

        var rank = Enumerable.Range(0, n).ToArray();
        float columnGap = Options.LayerSpacing;
        float rowGap = Options.NodeSpacing;
        float spring = (w.Sum() / n) + columnGap;
        float repulsion = OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring;
        (float W, float H) SizeOf(int i) => (w[i], h[i]);

        // Without a consumer's rule, a hub whose spokes all lead the same way is a star and fans
        // all round; a hub with spokes on both sides of the flow — the middle of a chain — has
        // them cascade, or a chain of three would stand on end.
        var hubOf = OrganicSubstructures.Spokes(n, outgoing, incoming);
        var spanOf = new FanSpan[n];
        for (int hub = 0; hub < n; hub++)
        {
            if (Options.FanOf is { } fanOf)
            {
                spanOf[hub] = fanOf(anchors[hub].Id);
                continue;
            }

            bool leads = false, follows = false;
            for (int i = 0; i < n; i++)
            {
                if (hubOf[i] != hub)
                    continue;
                if (outgoing[hub].Contains(i))
                    leads = true;
                else
                    follows = true;
            }

            spanOf[hub] = leads && follows ? FanSpan.East : FanSpan.Full;
        }

        FanSpan Span(int i) => spanOf[i];

        // Only a hub that fans all round takes spokes; an east hub's leaves cascade like the rest.
        for (int i = 0; i < n; i++)
            if (hubOf[i] >= 0 && Span(hubOf[i]) == FanSpan.East)
                hubOf[i] = -1;
        var inCore = new bool[n];
        var core = new List<int>();
        for (int i = 0; i < n; i++)
        {
            inCore[i] = hubOf[i] < 0;
            if (inCore[i])
                core.Add(i);
        }

        var fans = OrganicSubstructures.Fans(n, hubOf, inCore, outgoing, incoming, constrained, SizeOf, Span, columnGap, rowGap, spring);
        (float W, float H) Footprint(int i) => fans[i] is { } fan ? (2f * fan.Extent, 2f * fan.Extent) : SizeOf(i);

        var loops = OrganicSubstructures.StronglyConnected(core, outgoing).Where(l => l.Count > 1).ToList();
        var condensed = OrganicSubstructures.Condense(core, loops, outgoing);
        var condensedIds = Enumerable.Range(0, condensed.Count).ToList();
        (float W, float H) FootprintC(int node) =>
            condensed.Members[node].Count == 1
                ? Footprint(condensed.Members[node][0])
                : OrganicSimulation.RingBox(OrganicSubstructures.RingOrder(condensed.Members[node], outgoing), Footprint, columnGap, rowGap, spring);
        var pinnedC = condensedIds.Where(node => condensed.Members[node].Any(m => constrained[m])).ToHashSet();
        float channels = Options.EdgeStyle == LayoutEdgeStyle.Orthogonal ? Options.EdgeSpacing : 0f;

        // The bodies: every source's private descendants form a tree body; a node two sources
        // reach stands alone. A ring or a hub is a leaf block inside the body that owns it.
        var sources = condensedIds.Where(node => condensed.Incoming[node].Count == 0).ToList();
        var owners = new int[condensed.Count];
        var ownerOf = new int[condensed.Count];
        Array.Fill(ownerOf, -1);
        foreach (int source in sources)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>([source]);
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                if (!seen.Add(node))
                    continue;
                owners[node]++;
                ownerOf[node] = source;
                foreach (int next in condensed.Outgoing[node])
                    stack.Push(next);
            }
        }

        var bodyOf = new int[condensed.Count];
        var bodies = new List<List<int>>();
        foreach (int source in sources)
        {
            var members = condensedIds.Where(node => owners[node] == 1 && ownerOf[node] == source).ToList();
            foreach (int node in members)
                bodyOf[node] = bodies.Count;
            bodies.Add(members);
        }

        foreach (int node in condensedIds.Where(node => owners[node] != 1))
        {
            bodyOf[node] = bodies.Count;
            bodies.Add([node]);
        }

        // Each body laid on its own by the cascade, then measured.
        var relative = new Dictionary<int, (float X, float Y)>(condensed.Count);
        var bodyBox = new (float W, float H)[bodies.Count];
        for (int b = 0; b < bodies.Count; b++)
        {
            var members = bodies[b];
            var depthB = OrganicSubstructures.Depths(members, condensed.Outgoing, condensed.Rank);
            var placedB = OrganicCascade.Place(members, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthB, FootprintC, columnGap, rowGap, channels, pinnedC, Options.FoldColumns, Options.MinimumGap);
            float minX = members.Min(m => placedB[m].X);
            float minY = members.Min(m => placedB[m].Y);
            float maxX = members.Max(m => placedB[m].X + FootprintC(m).W);
            float maxY = members.Max(m => placedB[m].Y + FootprintC(m).H);
            foreach (int m in members)
                relative[m] = (placedB[m].X - minX, placedB[m].Y - minY);
            bodyBox[b] = (maxX - minX, maxY - minY);
        }

        // One body is the drawing; several are placed by the springs between them, then pushed
        // apart rigidly.
        var bodyIds = Enumerable.Range(0, bodies.Count).ToList();
        var bodyRank = bodies.Select(members => members.Min(m => condensed.Rank[m])).ToArray();
        Dictionary<int, (float X, float Y)> bodyAt;
        if (bodies.Count == 1)
        {
            bodyAt = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f) };
        }
        else
        {
            var bodyLinks = new List<(int A, int B)>();
            foreach (int node in condensedIds)
                foreach (int target in condensed.Outgoing[node])
                    if (bodyOf[node] != bodyOf[target] && !bodyLinks.Contains((bodyOf[node], bodyOf[target])))
                        bodyLinks.Add((bodyOf[node], bodyOf[target]));
            bodyAt = OrganicSimulation.SimulateBodies(bodyIds, bodyLinks, bodyRank, b => bodyBox[b], spring, repulsion);
            OrganicSimulation.Separate(bodyAt, bodyRank, b => bodyBox[b], columnGap, rowGap);
        }

        // Cards from bodies: a lone card at its offset, a ring opened in its slot.
        var placed = new Dictionary<int, (float X, float Y)>(core.Count);
        foreach (int node in condensedIds)
        {
            var at = (X: bodyAt[bodyOf[node]].X + relative[node].X, Y: bodyAt[bodyOf[node]].Y + relative[node].Y);
            var members = condensed.Members[node];
            if (members.Count == 1)
            {
                placed[members[0]] = at;
                continue;
            }

            var order = OrganicSubstructures.RingOrder(members, outgoing);
            var (bw, bh) = FootprintC(node);
            OrganicSimulation.LayRing(placed, order, at.X + (bw / 2f), at.Y + (bh / 2f), OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
        }

        // A hub was placed as its fan's box; the card sits at the box's centre.
        for (int hub = 0; hub < n; hub++)
        {
            if (fans[hub] is null || !placed.ContainsKey(hub))
                continue;
            var (fw, fh) = Footprint(hub);
            var (hw, hh) = SizeOf(hub);
            placed[hub] = (placed[hub].X + ((fw - hw) / 2f), placed[hub].Y + ((fh - hh) / 2f));
        }

        OrganicSimulation.PlaceSpokes(placed, hubOf, fans, outgoing, incoming, constrained, rank, SizeOf, Span);
        OrganicSimulation.Separate(placed, rank, SizeOf, columnGap, rowGap);

        // Every body, expanded to its cards — a ring to its members, a hub to itself and its
        // spokes — is a unit the gather and the tightening pass move as one.
        var clusters = new List<List<int>>(bodies.Count);
        foreach (var body in bodies)
        {
            var cards = new List<int>();
            foreach (int node in body)
            {
                foreach (int member in condensed.Members[node])
                {
                    cards.Add(member);
                    if (fans[member] is not null)
                        cards.AddRange(Enumerable.Range(0, n).Where(i => hubOf[i] == member));
                }
            }

            clusters.Add(cards);
        }

        // The fans were reserved as squares; take the slack out between the units before the
        // tightening pass, which only nudges.
        OrganicGather.Run(placed, SizeOf, outgoing, pairs, rank, columnGap, rowGap, clusters);
        float minXAll = placed.Values.Min(p => p.X);
        float minYAll = placed.Values.Min(p => p.Y);
        foreach (int i in Enumerable.Range(0, n))
            placed[i] = (placed[i].X - minXAll, placed[i].Y - minYAll);

        OrganicTighten.Run(placed, SizeOf, outgoing, pairs, rank, columnGap, rowGap, clusters, Options.TightenRounds);

        for (int i = 0; i < n; i++)
            positions[anchors[i].Id] = new GraphPoint(placed[i].X - boxX[i], placed[i].Y - boxY[i]);

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(graph, positions, true, Options.NodeSpacing, Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f, StraightOcclusionPass.DefaultPasses);

        // The repair drops a violator onto the row below its predecessor, where it may land on a
        // card; the separation then pushes the later-ranked card of every overlapping pair down —
        // always down, by a reference ordered by rank, so pushes never ping-pong and every order
        // holds — and the repair runs again in case a push carried a card above a predecessor.
        var rankIds = anchors.Select(a => a.Id).ToList();
        float RowStep(string id) => h[index[id]] + rowGap;
        var downward = Enumerable.Range(0, n).ToDictionary(i => i, i => (0f, (float)rank[i]));
        int repaired = 0;
        for (int round = 0; ; round++)
        {
            if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rankIds, 1f, out int moved, RowStep))
                return LayoutResult.Refused("The order constraints could not be satisfied by the organic layout.");
            repaired += moved;
            if (moved == 0 || round == RepairRounds)
                break;
            for (int i = 0; i < n; i++)
                placed[i] = (positions[anchors[i].Id].X + boxX[i], positions[anchors[i].Id].Y + boxY[i]);
            OrganicSimulation.Separate(placed, rank, SizeOf, columnGap, rowGap, alongX: (_, _) => false, reference: downward);
            for (int i = 0; i < n; i++)
                positions[anchors[i].Id] = new GraphPoint(placed[i].X - boxX[i], placed[i].Y - boxY[i]);
        }

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle));
    }
}
```

- [ ] **Step 5: Run the Organic, component and property tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Organic|FullyQualifiedName~LayoutProperty|FullyQualifiedName~ComponentLayout"`
Expected: all pass, including `TighteningKeepsTheCascadesColumns` (one body: the tighten moves nothing inside it), `TwoLinkedHubsSitAGapApartNotTwoRadii` (one body of two hub boxes a column apart), `ADeepChainFoldsInsteadOfRunningOff` (eight columns), `ACycleOpensAsARing`, `ConstrainedSpokesSortInRankOrder`, `AttachedNodesRideAlongAndCountAsFootprint`, `StraightStyleLeavesNoCardOnALine`, and `OrganicOnAScriptShapedGraphStaysWithinBudget` under 900 ms.

If `ATreeBodyStaysRigidThroughTheGatherAndTighten` fails on `b`'s row: the repair loop's downward separation runs per card and may have pushed `b`; check `result.Metrics.Repaired` is 0 for that graph (it has no constraints) and then look at `Separate` after `PlaceSpokes` — it too runs per card; with no fans and no overlaps it must be a no-op, so print the positions before and after the gather. If `AnIslandOfOneBodyIsTheCascadeAlone` fails on `a`'s X: `LayerSpacing` is 40 and `MinimumGap` 32, so the column gap is 40 and the assertion's `+ 32f` is the floor, not the gap; the assertion is a lower bound and must hold.

Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "feat(layout): organic lays an island as rigid bodies"
```

---

### Task 7: The side-port routing regression

**Files:**
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`

**Interfaces:**
- Consumes: the test class's `RunsUnder(NodeGraph, string edgeId, string nodeId)` helper; `NodeGraph.EnsureEdgesRouted`, `LastRoutingMetrics`.
- Produces: nothing.

**Implementer:** dcc-superpower-companions:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`, add after `APortInsideItsOwnBoxIsNotWalledIn`:

```csharp
    [Fact]
    public void ALinkOneColumnOverAndSixRowsDownRoutesWithSidePorts()
    {
        // Two columns of eight 232 × 58 cards, two-gap spacing (32 / 16), a link from the top-left
        // card to the seventh card of the right column, out the right edge and in the left edge:
        // the corridor between the columns carries it. Attached at the outline instead, the same
        // link leaves through the bottom edge into a 16-px row gap and the router gives up.
        var graph = Graph();
        for (int c = 0; c < 2; c++)
            for (int r = 0; r < 8; r++)
            {
                var node = new GraphNode { Id = $"n{c}{r}", X = 100f + (c * (232f + 32f)), Y = 100f + (r * (58f + 16f)), Width = 232f, Height = 58f };
                node.Handles.Add(new GraphHandle { Id = "in", Kind = HandleKind.Target, Side = HandleSide.Left });
                node.Handles.Add(new GraphHandle { Id = "out", Kind = HandleKind.Source, Side = HandleSide.Right });
                graph.Nodes.Add(node);
            }

        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "n00", TargetId = "n16", SourceHandleId = "out", TargetHandleId = "in", Routing = GraphEdgeRouting.SmoothStep });
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Occluded);
        Assert.False(RunsUnder(graph, "e", "n01"));
        Assert.False(RunsUnder(graph, "e", "n15"));
    }
```

- [ ] **Step 2: Run it**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ALinkOneColumnOverAndSixRowsDownRoutesWithSidePorts"`
Expected: 1 passed (the router already does this with side ports; the test pins it). If it fails on `Occluded`, the `Graph()` helper's 800 × 600 arrange is smaller than the cards; the corridor map is built from the nodes' bounds plus its own padding, so the size is irrelevant — print `LastRoutingMetrics.WalledIn` and `OccludedEdges` before changing anything. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs
git commit -m "test(nodegraph): a long drop between columns routes with side ports"
```

---

## Plan self-review

- **Spec coverage.** §4 islands (merge on cross-component pairs, roots from the same set, largest-first, Hierarchical/Tree inherit): Task 1. §5 bodies (fans, rings unchanged; tree bodies by private reach; lone cards; a fan or ring as a leaf block of its owner): Task 6. §6 tree placer (columns by depth, gap channels and the `MinimumGap` floor, heights summed, parent leading, chain wrap with `FoldColumns`, join to the mean row clamped by its siblings, free-sibling reorder, push-down, fold removed): Tasks 2 and 3. §7 bodies placed (simulation over boxes, seed on the diagonal, one body skips it, `Separate` rigid, gather refusal, gather/tighten with bodies as clusters, repair loop, `FoldDepth` removed): Tasks 4, 5, 6. §2.4's router finding: Task 7 pins the side-port route. §8 and §9 are the modder plan. §9's "no full suite before the visual gate": Global Constraints.
- **Placeholder scan.** None: every code step carries the code; the two "if it fails" notes name the value to print and the invariant to check, not work to invent.
- **Type consistency.** `OrganicCascade.Place(…, HashSet<int> pinned, int foldColumns, float minimumGap)` — Task 3 defines, Tasks 3 and 6 call. `OrganicSimulation.SimulateBodies(List<int>, List<(int A, int B)>, int[], Func<int, (float W, float H)>, float, float)` — Task 4 defines, Task 6 calls with `bodyIds`, `bodyLinks`, `bodyRank`, `b => bodyBox[b]`, `spring`, `repulsion`. `OrganicLayoutOptions.MinimumGap` — Task 2 defines, Tasks 3 and 6 read; `FoldDepth` — last read in `OrganicLayout` until Task 6 replaces the file that reads it and removes the option in the same commit. `OrganicGather.Run` — unchanged signature.
- **Rule S.** T1 1+0+0 = 1; T2 1+0+2 = 3; T3 1+0+2 = 3; T4 1+0+2 = 3; T5 1+0+0 = 1; T6 1+0+1 = 2; T7 0. All clear; no task scores 3 on spec.
- **Build stays green between tasks.** T2 adds only; T3 changes `Place`'s signature and its one caller together; T4 and T5 add; T6 removes `FoldDepth` and its only reader in one commit.
