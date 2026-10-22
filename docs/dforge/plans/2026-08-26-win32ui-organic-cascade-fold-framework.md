# Organic Cascade Fold — Framework Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** `OrganicCascade` lays a subtree out as a block whose children wrap into rows of at most `ChildrenPerRow` (default 4), so a flow with many branches stops becoming a column.

**Architecture:** `OrganicCascade.Place` keeps its inputs and adds `childrenPerRow`; inside, depth columns are replaced by recursive blocks — a card at the top-left, its children's blocks in rows to its right — laid out twice with the sibling reorder between, as today. `OrganicLayoutOptions` gains `ChildrenPerRow`; `OrganicLayout` passes it through. Nothing after the cascade changes.

**Tech Stack:** C# / .NET 10, xUnit (`tests/Darkraise.Tests`), `Darkraise.Win32UI.Layout.Graph`.

**Spec:** `docs/superpowers/specs/2026-08-26-win32ui-organic-cascade-fold-design.md`

## Global Constraints

- Branch: `feat/organic-gather` (continues the current branch; the owner merges).
- Deterministic: no randomness; ties by rank, then id. Every existing Organic property test keeps passing.
- `ChildrenPerRow` values below 1 read as 1.
- Card = footprint, as today; the cascade never places attached nodes.
- Run `dotnet build-server shutdown` after every build or test run.
- Commit messages: `<type>(<scope>): <subject>`, no session trailer.

---

### Task 1: `ChildrenPerRow` on the options

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `OrganicLayoutOptions.ChildrenPerRow` (`int`, default 4). Task 2 passes it to the cascade; the modder plan reads it only through the default.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`, add before `AStarPutsItsLeavesOnACircleRoundTheHub`:

```csharp
    [Fact]
    public void ChildrenPerRowDefaultsToFour()
    {
        Assert.Equal(4, new OrganicLayoutOptions().ChildrenPerRow);
    }
```

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ChildrenPerRowDefaultsToFour"`
Expected: compile error — no such property.

- [ ] **Step 2: Add the option**

Replace `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs` with:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. A core deeper than <see cref="FoldDepth"/>
/// goes through the force simulation, which folds a chain every <see cref="FoldColumns"/> cards;
/// a shallower one is drawn as a cascade, where a node's children wrap into rows of
/// <see cref="ChildrenPerRow"/>. <see cref="FanOf"/> says per node id how a hub fans its
/// spokes; null fans a hub all round when its spokes all lead the same way (a star) and east when
/// they sit on both sides of the flow (the middle of a chain). Spokes of an east-fanning hub are
/// not spokes at all — they cascade with the rest, the way a flow's leaves read.
/// </summary>
public sealed record OrganicLayoutOptions
{
    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    public int FoldColumns { get; init; } = 8;

    public int FoldDepth { get; init; } = 16;

    public int TightenRounds { get; init; } = 6;

    /// <summary>How many children the cascade puts in one row before it wraps; values below 1 read as 1, which stacks them.</summary>
    public int ChildrenPerRow { get; init; } = 4;

    public Func<string, FanSpan>? FanOf { get; init; }
}
```

- [ ] **Step 3: Run the test**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ChildrenPerRowDefaultsToFour"`
Expected: 1 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "feat(layout): ChildrenPerRow option on the organic layout"
```

---

### Task 2: Blocks in `OrganicCascade`

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs` (whole file replaced)
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs` (whole file replaced)
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` (the `OrganicCascade.Place` call and the class summary)
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs` (one test added)

**Interfaces:**
- Consumes: Task 1's `OrganicLayoutOptions.ChildrenPerRow`. `OrganicSubstructures.Depths(List<int>, List<int>[], int[])` and the test helper `OrganicSubstructuresTests.Adjacency(int, params (int From, int To)[])` exist.
- Produces: `OrganicCascade.Place(List<int> ids, List<int>[] outgoing, List<int>[] incoming, int[] rank, Dictionary<int, int> depth, Func<int, (float W, float H)> size, float columnGap, float rowGap, float edgeSpacing, HashSet<int> pinned, int childrenPerRow)` — one parameter added at the end; `OrganicLayout` is its only caller.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Replace the tests**

Replace `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs` with:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(int n, List<int>[] o, List<int>[] i, HashSet<int>? pinned = null, float edgeSpacing = 0f, int childrenPerRow = 4)
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(ids, o, i, Rank(n), depth, _ => (40f, 20f), 40f, 16f, edgeSpacing, pinned ?? [], childrenPerRow);
    }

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
    public void AChainIsOneRow()
    {
        var (o, i) = Adjacency(3, (0, 1), (1, 2));
        var at = Place(3, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
    }

    [Fact]
    public void SixLeavesFoldIntoRowsOfFourAndTwo()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        var at = Place(7, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((320f, 0f), at[4]);
        Assert.Equal((80f, 36f), at[5]);
        Assert.Equal((160f, 36f), at[6]);
    }

    [Fact]
    public void AChildsSubtreePushesTheNextRowDown()
    {
        // Five children: a row of four and a row of one. The first child has two children of its
        // own, which stack (one per row here), so the first row is 56 tall and the fifth child
        // sits at 56 + 16.
        var (o, i) = Adjacency(8, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (1, 6), (1, 7));
        var at = Place(8, o, i, childrenPerRow: 1);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[6]);
        Assert.Equal((160f, 36f), at[7]);
        Assert.Equal((80f, 72f), at[2]);
        AssertNoOverlap(at);

        at = Place(8, o, i);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[6]);
        Assert.Equal((240f, 0f), at[7]);
        Assert.Equal((320f, 0f), at[2]);
        Assert.Equal((80f, 36f), at[5]);
        AssertNoOverlap(at);
    }

    [Fact]
    public void OneChildPerRowStacksAndTheParentIsLevelWithItsFirstChild()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i, childrenPerRow: 1);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((80f, 72f), at[3]);
    }

    [Fact]
    public void ValuesBelowOneReadAsOne()
    {
        var (o, i) = Adjacency(3, (0, 1), (0, 2));
        Assert.Equal(Place(3, o, i, childrenPerRow: 1), Place(3, o, i, childrenPerRow: 0));
        Assert.Equal(Place(3, o, i, childrenPerRow: 1), Place(3, o, i, childrenPerRow: -3));
    }

    [Fact]
    public void AJoinStaysInItsLastParentsBlock()
    {
        // 3 has parents 1 and 2; it hangs off 2, the deepest last-ranked one, so 2's block is
        // 2 then 3, and that block follows 1's in the row.
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((160f, 0f), at[2]);
        Assert.Equal((240f, 0f), at[3]);

        at = Place(4, o, i, childrenPerRow: 1);
        Assert.Equal((80f, 0f), at[1]);
        Assert.Equal((80f, 36f), at[2]);
        Assert.Equal((160f, 36f), at[3]);
    }

    [Fact]
    public void RootsFoldLikeChildren()
    {
        var (o, i) = Adjacency(6);
        var at = Place(6, o, i);
        Assert.Equal((0f, 0f), at[0]);
        Assert.Equal((240f, 0f), at[3]);
        Assert.Equal((0f, 36f), at[4]);
        Assert.Equal((80f, 36f), at[5]);
    }

    [Fact]
    public void FreeSiblingsReorderTowardWhatTheyLinkToButPinnedOnesDoNot()
    {
        // Root 0 sits at the top. Root 1 has children 2 and 3; 3 leads to 4, which 0 also links
        // to, so 3's branch is pulled up toward 0 — unless the siblings are pinned. One child per
        // row so that "toward 0" is a row above, as the reorder measures.
        var (o, i) = Adjacency(5, (0, 4), (1, 2), (1, 3), (3, 4));
        var free = Place(5, o, i, childrenPerRow: 1);
        var pinned = Place(5, o, i, [2, 3], childrenPerRow: 1);
        Assert.True(free[3].Y < free[2].Y, $"free: 2 at {free[2].Y}, 3 at {free[3].Y}");
        Assert.NotEqual(free[2], pinned[2]);
    }

    [Fact]
    public void EveryRowSortsAndNothingOverlaps()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (1, 3), (1, 4), (2, 5), (2, 6), (3, 6));
        foreach (int perRow in new[] { 1, 2, 4 })
        {
            var at = Place(7, o, i, childrenPerRow: perRow);
            AssertNoOverlap(at);
            // Siblings sort by (Y, then X) in rank order.
            foreach (var (parent, children) in new[] { (0, new[] { 1, 2 }), (1, new[] { 3, 4 }), (2, new[] { 5, 6 }) })
                for (int k = 1; k < children.Length; k++)
                {
                    var a = at[children[k - 1]];
                    var b = at[children[k]];
                    Assert.True(b.Y > a.Y || (b.Y == a.Y && b.X > a.X), $"perRow {perRow}: {children[k]} does not sort after {children[k - 1]} under {parent}");
                }
        }
    }
}
```

Note on `RootsFoldLikeChildren`: `Adjacency(6)` with no links gives six roots; the virtual root has no card, so the first row starts at x = 0.

Note on `AJoinStaysInItsLastParentsBlock` at N = 1: 3 hangs off 2 and is not a child of 1, so 1's block is its card alone and 2's row is 36 below.

- [ ] **Step 2: Run the tests to see them fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: compile error — `Place` has no eleventh parameter.

- [ ] **Step 3: Replace `OrganicCascade`**

Replace `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs` with:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade: every subtree is a block — the node's card at the top-left, its children's blocks
/// to the right in rows of at most <c>childrenPerRow</c>, rank order left to right, rows top to
/// bottom, each row as tall as its tallest block — so siblings read like text and the order
/// (Y, then X) holds by construction. The code roots are the children of a virtual root at the
/// left. A join — a node with several parents — hangs off the deepest, last-ranked one and stays
/// in that block. Siblings the constraints do not pin are sorted toward what they link to outside
/// their branch, so those links need not cross; that reads the rows of a first layout, so the
/// layout runs twice. With an edge spacing, the gap before a card's children grows to a channel
/// per link plus one.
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
        int childrenPerRow)
    {
        int perRow = Math.Max(1, childrenPerRow);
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

            int parent = parents.OrderByDescending(p => depth[p]).ThenByDescending(p => rank[p]).First();
            children[parent].Add(id);
        }

        // Orthogonal edges want a channel each in the gap before a card's children.
        float ChildGap(int id) =>
            edgeSpacing > 0f && children[id].Count > 1 ? MathF.Max(columnGap, (children[id].Count + 1) * edgeSpacing) : columnGap;

        var blockSize = new Dictionary<int, (float W, float H)>();

        (float W, float H) RowsSize(List<int> list)
        {
            float width = 0f, height = 0f;
            for (int start = 0; start < list.Count; start += perRow)
            {
                float rowWidth = 0f, rowHeight = 0f;
                for (int k = start; k < Math.Min(start + perRow, list.Count); k++)
                {
                    var (bw, bh) = BlockSize(list[k]);
                    rowWidth += (k > start ? columnGap : 0f) + bw;
                    rowHeight = MathF.Max(rowHeight, bh);
                }

                width = MathF.Max(width, rowWidth);
                height += (start > 0 ? rowGap : 0f) + rowHeight;
            }

            return (width, height);
        }

        (float W, float H) BlockSize(int id)
        {
            if (blockSize.TryGetValue(id, out var cached))
                return cached;
            var (w, h) = size(id);
            if (children[id].Count == 0)
                return blockSize[id] = (w, h);
            var (rw, rh) = RowsSize(children[id]);
            return blockSize[id] = (w + ChildGap(id) + rw, MathF.Max(h, rh));
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
            blockSize.Clear();
            placed.Clear();
            PutRows(roots, 0f, 0f);
        }

        return placed;

        void PutRows(List<int> list, float x, float top)
        {
            float cursor = top;
            for (int start = 0; start < list.Count; start += perRow)
            {
                float cx = x, rowHeight = 0f;
                for (int k = start; k < Math.Min(start + perRow, list.Count); k++)
                {
                    Put(list[k], cx, cursor);
                    var (bw, bh) = BlockSize(list[k]);
                    cx += bw + columnGap;
                    rowHeight = MathF.Max(rowHeight, bh);
                }

                cursor += rowHeight + rowGap;
            }
        }

        void Put(int id, float x, float top)
        {
            placed[id] = (x, top);
            if (children[id].Count > 0)
                PutRows(children[id], x + size(id).W + ChildGap(id), top);
        }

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

                var key = new Dictionary<int, float>();
                for (int i = 0; i < list.Count; i++)
                {
                    int child = list[i];
                    var outside = branch[child]
                        .OrderBy(node => node)
                        .SelectMany(node => outgoing[node].Concat(incoming[node]))
                        .Where(n => members.Contains(n) && n != parent && !branch[child].Contains(n))
                        .ToList();
                    key[child] = outside.Count == 0 ? Middle(list[i]) : outside.Average(Middle);
                }

                children[parent] = list.OrderBy(child => key[child]).ThenBy(child => rank[child]).ToList();
            }
        }
    }
}
```

Note: `ReorderSiblings` is the existing method verbatim. The roots keep rank order (the roots list is built in rank order and is never reordered), which is what the code-root chain needs.

- [ ] **Step 4: Pass the option through**

In `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`, change the cascade call from

```csharp
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC);
```

to

```csharp
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC, Options.ChildrenPerRow);
```

and in the class summary replace "drawn as a cascade (root at the left, children stacked beside it)" with "drawn as a cascade (root at the left, children in rows beside it)".

- [ ] **Step 5: Run the cascade tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: 10 passed, 0 failed.

- [ ] **Step 6: Add the layout-level test**

In `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`, add after `ChildrenPerRowDefaultsToFour`:

```csharp
    [Fact]
    public void AWideFlowFoldsIntoRowsAtTheDefaultAndStacksAtOne()
    {
        // A root with eight branches of three cards each. Folded, the drawing is wider than
        // tall; stacked one per row, taller than wide.
        var nodes = new List<LayoutNode> { Node("r") };
        var edges = new List<LayoutEdge>();
        for (int b = 0; b < 8; b++)
        {
            nodes.Add(Node($"b{b}"));
            nodes.Add(Node($"c{b}"));
            nodes.Add(Node($"d{b}"));
            edges.Add(new("r", $"b{b}"));
            edges.Add(new($"b{b}", $"c{b}"));
            edges.Add(new($"c{b}", $"d{b}"));
        }

        var graph = new LayoutGraph(nodes, edges);
        var folded = new OrganicLayout().Compute(graph);
        var stacked = new OrganicLayout { Options = new() { ChildrenPerRow = 1 } }.Compute(graph);
        Assert.True(folded.Applied && stacked.Applied);
        Assert.True(folded.Metrics.Width > folded.Metrics.Height, $"folded {folded.Metrics.Width} × {folded.Metrics.Height}");
        Assert.True(stacked.Metrics.Height > stacked.Metrics.Width, $"stacked {stacked.Metrics.Width} × {stacked.Metrics.Height}");
        Assert.True(folded.Metrics.Height < stacked.Metrics.Height);
    }
```

- [ ] **Step 7: Run the layout and property tests, then the whole suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Organic|FullyQualifiedName~LayoutProperty|FullyQualifiedName~ComponentLayout"`
Expected: all pass, including `TighteningKeepsTheCascadesColumns`, `TwoLinkedHubsSitAGapApartNotTwoRadii`, `AnOrderRepairNeverLeavesTwoCardsOnOneSpot` and the property tests.

Then: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: only the three pre-existing `CalendarRangeFocusTests` failures (and possibly `ClipboardTests.SetHtml…`, which fails only while the clipboard is in use).

If `AnOrderRepairNeverLeavesTwoCardsOnOneSpot` fails on `Repaired > 0`: the fixture (p→j, q→j, q→c, p→d with p<q<j<c<d) puts d at x = 80 on the roots' row and c at x = 320 on the same row, so c<d is violated and the repair must move d; if the row layout differs from this, print the positions and adjust the fixture so one constrained pair is placed out of order — the test's point is that the repair separates, not the exact shape.

Then `dotnet build-server shutdown`.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "feat(layout): cascade lays blocks with children in rows"
```

---

## Plan self-review

- **Spec coverage.** §4 blocks (card top-left, rows of N, block size, first row level with the card, virtual root for the roots, columns and the column push removed): Task 2. §5 order by construction, pinned/unpinned reorder with two passes, join stays in its parent's block (the join re-centre and child-levelling passes are gone from the new file), rings and hubs as leaf blocks (their footprints come in through `size`, unchanged): Task 2. §6 child gap: `ChildGap` in Task 2. §7 option default 4: Task 1; values below 1 read as 1: `perRow` in Task 2. §8 framework tests: Task 2 (rows of four and two, subtree pushes the next row, N = 1 stacking, join, roots, order and overlap, fold vs stack at the layout level, existing property and Organic tests) and Task 1 (the default). §8 modder gates: the modder plan.
- **Placeholder scan.** None. Every code step carries the code.
- **Type consistency.** `OrganicLayoutOptions.ChildrenPerRow` — Task 1 defines, Task 2 reads. `Place(..., HashSet<int> pinned, int childrenPerRow)` — Task 2 defines and calls. Test helper `Place(n, o, i, pinned, edgeSpacing, childrenPerRow)` — Task 2 only.
- **Rule S.** T1 files 1 + spec 0 + coupling 0 = 1; T2 2 + 0 + 1 = 3. Both clear.

## Execution ledger (2026-08-26, branch `feat/organic-gather`)

Both tasks executed inline, then the spec was revised twice on the modder's `begin.svr` before the picture held:

- **Task 1** `dd61f8ad` — `ChildrenPerRow` option. **Task 2** `12bbeb41` — blocks with children in rows of N; the join and roots fixtures needed pinned siblings (the reorder swaps free siblings whose branches link back), and one fixture's "sibling" was a join hanging off its deeper parent.
- `0e510ca2` — the sibling reorder keys by row, then column: in a row every sibling ties on the row (found by the modder's `free-siblings-sort-toward-what-they-link-to`).
- **Revision 1** `7ec350c9` — a fixed count folded siblings but not chains; `begin.svr` went 13,480 wide in Standard mode. The cascade now lays every block's sequence cards and child blocks as items in rows that wrap at `sqrt(subtree area × AspectRatio)`; `AspectRatio` (1.6) replaces `ChildrenPerRow`; the modder passes its canvas aspect.
- **Revision 2** `8cb0f9ab` — the four-item floor applied to blocks compounded at every level (16,178 wide); it now holds cards only.
- `d6c44616`, `70c687b8` — the repair loop runs until nothing moves, and its separation pushes only downward by a rank-ordered reference: pushing a later-ranked card up when it sat above ping-ponged until `Separate` gave up, leaving 16 over 33 on `begin.svr` (traced stage by stage).

Suite: 11,208 passed / 3 pre-existing Calendar failures / 1 skipped (plus the clipboard flake). `begin.svr` through the modder, before this plan → after: Simple 2,829 × 5,160 → 1,979 × 3,315 (fit zoom 0.17 → 0.26); Standard 4,409 × 5,187 → 3,837 × 4,294 (0.17 → 0.20); overlaps 0 in both. The revised spec §4 describes what was built.

### Follow-ups after the owner's second look (2026-08-26, same branch)

- `9ed922c8` — a wrapped row's gap holds a channel per link entering it (the chain's return and the head's links), so the router has room under a folded row.
- `191bede6` — **router fix, found through the fold:** with link style Auto or Straight the modder attaches links to the card's *perimeter*, and a Standard card's shape puts that port inside the node box; `CorridorMap.PortCell` probed 1.5 margins past the port, inside the port's own grown obstacle, found no cell and walled the link. The probe now starts from the obstacle's box edge on the port's side. Found by replaying the app's dumped nodes and links in a framework test (0 occluded) against the app (59), then reading `HandlePosition`'s perimeter branch. `begin.svr` Standard: 59 → 0 occluded. Regression test `APortInsideItsOwnBoxIsNotWalledIn`.
- Suite after both: 11,211 passed / 3 pre-existing Calendar failures / 1 skipped.
