# NodeGraph Spec 4b — Edge Routing, Bundling, Organic (framework) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **Implementer assignments:** each task names its implementer agent in an
> `**Implementer:**` line. When executing with
> superpowers:subagent-driven-development, REQUIRED SUB-SKILL:
> dcc-superpower-companions:dispatching-tiered-implementers. Under
> superpowers:executing-plans these lines are inert; ignore them.

**Goal:** A live obstacle-avoiding orthogonal edge router in `NodeGraph` with opt-in fan-in bundling, `OrganicLayout` with substructure detection in `Darkraise.Win32UI.Layout.Graph`, a `LayoutEdgeStyle` option that tunes every layout to the edge style, and the demo page — milestones M1–M5 of Spec 4b. M6 (the modder consumer) is a separate plan in the modder repo.

**Architecture:** `CorridorMap` carves the free space between grown node rectangles into vertical and horizontal cells (two per-axis decompositions, adjacent where they overlap); `CorridorRouter` gives every eligible edge the plain smooth-step polyline first and searches the cell graph only when that polyline hits a card, then assigns every run a distinct lane inside its cell (`LaneSpacing`, shared with `BuildStepChannels`); `NodeGraph.CorridorRouting.cs` builds the map from live geometry on the first paint after any change, caches per edge, and hands the polyline to the existing fillet emitter. `OrganicLayout` ports the modder's `ScriptForceArrange` step by step onto the `LayoutGraph` model: spokes and rings, a cascade for shallow cores and a force simulation for deep ones, a tightening pass, then the float order repair.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), implicit usings on, xUnit 2.9 headless tests. No new packages.

**Spec:** `docs/superpowers/specs/2026-08-26-win32ui-nodegraph-spec4b-routing-organic-design.md` (commits `a76dbaad`, `9c64ef6d`).

## Global Constraints

- **Namespaces:** router files live in `src/Darkraise.Win32UI/Controls/NodeGraph/` under `namespace Darkraise.Win32UI.Controls;` and may use `Darkraise.Win32UI.Layout.Graph` for `GraphRect` and `LayoutMetricsCounter.SegmentHitsRect`. Layout files live in `src/Darkraise.Win32UI/Layout/Graph/` under `namespace Darkraise.Win32UI.Layout.Graph;` with `using Darkraise.Win32UI.Controls;` and reference no control.
- **Determinism:** order-affecting iteration goes over lists and arrays, never over a `Dictionary` or `HashSet`. Rank is list order; every tiebreak is "lower index first"; edges are processed in ordinal id order; `PriorityQueue` priorities are `(float, int)` tuples so equal costs break on index.
- **Spec correction carried here:** the router's margin is a new `NodeGraph.CorridorMargin = 6f` (graph units) rather than the spec's `ChannelMargin` (1f): one unit is the least a step channel needs on each side, not a readable distance from a card. `ChannelMargin` keeps its meaning for `SpreadStepEdges`.
- **DRUI020:** the theme-literal analyzer gates `Controls/` and `Builder/`. Constants in `Controls/` carry `[ThemeExempt("...")]` as `NodeGraph.EdgeRendering.cs` does; record structs with primary-constructor defaults use the `#pragma warning disable DRUI020` bracket as `IEdgeRouter.cs` does.
- **Test baseline (last measured 2026-08-26 on framework master `9232fa20`):** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug` → **11,082 passed, 3 failed, 1 skipped**; `eb53cdc0` added one test since. Re-measure before Task 1 and record the number in the ledger. The three failures are `CalendarRangeFocusTests.RangeBand_MultiRow_OneFillPerRowRun_NoPerCellFills`, `HomeEnd_JumpToWeekFirstAndLast`, `RangePreview_BandToHoveredDay_WithBorderFocusOutline_TracksInstantly`; they predate this plan and must not be joined. Passed count must only rise.
- **Build:** `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj -c Debug` must report 0 errors and no new warnings. Run `dotnet build-server shutdown` after every build or test session.
- **Tests:** router tests under `tests/Darkraise.Tests/Win32UI/`, layout tests under `tests/Darkraise.Tests/Win32UI/Layout/`, namespace `Darkraise.Tests.Win32UI`. Pure-data tests need no `ThemeManager`; tests that build a `NodeGraph` follow `NodeGraphStepChannelTests` (`[Collection("ThemeManager")]`, `ThemeManager.Initialize()` in the constructor, `IsVisualNode = true`, `ArrangeOverride(new Rectangle(0, 0, 800, 600))`). Run one class with `--filter "FullyQualifiedName~<ClassName>"`.
- **Commits:** `<type>(<scope>): <subject>`, scope `nodegraph` for the router and its wiring, `layout` for the library, `demo` for the sample. One commit per task, only the task's files. `docs/superpowers` is git-ignored; plan files are force-added (`git add -f`). No session trailer.
- **Coordinates:** graph space throughout. `LayoutResult.Positions` holds anchors only, as top-left corners; algorithms place the anchor's footprint box and convert back with `position = boxTopLeft - (footprint.X, footprint.Y)`, as Tree does.

---

## File Structure

| File | Responsibility | Task |
|---|---|---|
| `Controls/NodeGraph/RectGrid.cs` | Uniform grid over rectangles: overlap queries | 1 |
| `Controls/NodeGraph/CorridorMap.cs` | Grown obstacles, per-axis free-space cells, cell lookup, obstacle hit test, adjacency, ports | 1, 2 |
| `Controls/NodeGraph/LaneSpacing.cs` | Even spread and separated lane assignment; `BuildStepChannels` calls `Spread` | 3 |
| `Controls/NodeGraph/EdgeRoutingMetrics.cs` | Public metrics record | 4 |
| `Controls/NodeGraph/CorridorRouter.cs` | Requests → runs: fast path, A*, lanes, bundling, polylines, metrics | 4, 5, 6 |
| `Controls/NodeGraph/NodeGraph.CorridorRouting.cs` | Properties, build, `EnsureEdgesRouted`, eligibility, gesture rule | 7 |
| `Controls/NodeGraph/NodeGraph.EdgeRendering.cs`, `NodeGraph.Viewport.cs`, `NodeGraph.cs`, `NodeGraph.NodeDrag.cs`, `NodeGraph.Resize.cs` | `PathFor` branch; invalidation at every geometry hook | 7, 8 |
| `Controls/NodeGraph/SmoothStepEdgeRouter.cs` | `Polyline`, `Simplify`, `Emit` made internal | 7 |
| `tests/Win32UI/NodeGraphPerformanceTests.cs` | Router timing gate | 9 |
| `Layout/Graph/LayoutEdgeStyle.cs`, three option records, `TreeLayout.cs`, `LayoutMetricsCounter.cs` | Edge style, Tree channel gaps, counter modes | 10 |
| `Layout/Graph/StraightOcclusionPass.cs`, `HierarchicalLayout.cs`, `TreeLayout.cs` | Straight and curved occlusion pass | 11 |
| `Layout/Graph/FanSpan.cs`, `OrganicLayoutOptions.cs`, `OrganicSubstructures.cs` | Options, spokes, fan radius, rings, condensation | 12 |
| `Layout/Graph/OrganicCascade.cs` | The cascade | 13 |
| `Layout/Graph/OrganicSimulation.cs` | Force simulation, separation, compaction, rings, spoke placement | 14 |
| `Layout/Graph/OrganicTighten.cs` | The tightening pass | 15 |
| `Layout/Graph/OrganicLayout.cs`, `tests/Win32UI/Layout/LayoutPropertyTests.cs` | The pipeline; property and timing tests | 16 |
| `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs` | Organic, edge-style chooser, router toggles, routing metrics | 17 |

---

### Task 1: `RectGrid` and `CorridorMap` cells

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/RectGrid.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/CorridorMap.cs`
- Test: `tests/Darkraise.Tests/Win32UI/CorridorMapTests.cs`

**Interfaces:**
- Consumes: `GraphRect` (`Layout.Graph`), `LayoutMetricsCounter.SegmentHitsRect` (internal).
- Produces: `RectGrid(IReadOnlyList<GraphRect> rects, GraphRect bounds)`, `void Query(GraphRect area, List<int> into)` (unique ascending indices). `CorridorMap.Build(IReadOnlyList<GraphRect> rects, float margin)`; `CorridorMap.Cell(GraphRect Rect, bool Vertical)`; `Cells`, `Obstacles` (grown), `Margin`, `Bounds`; `int CellAt(GraphPoint p, bool vertical)`; `int CellOfRun(GraphPoint a, GraphPoint b)`; `bool SegmentHitsObstacle(GraphPoint a, GraphPoint b, int skipA, int skipB)`; `static GraphRect Grow(GraphRect r, float by)`; `static bool Contains(GraphRect r, GraphPoint p)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2
**Approach:** best-of-3 - corridor decomposition vs detour repair vs sparse visibility graph (spec §2.7)

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/CorridorMapTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class CorridorMapTests
{
    private static GraphRect Card(float x, float y) => new(x, y, 100f, 40f);

    /// <summary>Three columns of three cards, 200 apart in x and 100 in y.</summary>
    private static List<GraphRect> Grid()
    {
        var rects = new List<GraphRect>();
        for (int c = 0; c < 3; c++)
            for (int r = 0; r < 3; r++)
                rects.Add(Card(c * 200f, r * 100f));
        return rects;
    }

    [Fact]
    public void RectGrid_FindsEveryRectangleOverlappingTheArea()
    {
        var rects = Grid();
        var grid = new RectGrid(rects, new GraphRect(-50f, -50f, 700f, 400f));
        var hits = new List<int>();
        grid.Query(new GraphRect(190f, 90f, 20f, 20f), hits);
        Assert.Equal(new[] { 4 }, hits);
        grid.Query(new GraphRect(90f, 30f, 120f, 80f), hits);
        Assert.Equal(new[] { 0, 1, 3, 4 }, hits);
        grid.Query(new GraphRect(1000f, 1000f, 5f, 5f), hits);
        Assert.Empty(hits);
    }

    [Fact]
    public void GrownObstaclesAndBoundsCoverTheDrawingWithPadding()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        Assert.Equal(9, map.Obstacles.Count);
        Assert.Equal(new GraphRect(-6f, -6f, 112f, 52f), map.Obstacles[0]);
        Assert.Equal(-6f - CorridorMap.OuterPadding, map.Bounds.X);
        Assert.Equal(506f + CorridorMap.OuterPadding, map.Bounds.Right);
    }

    [Fact]
    public void NoCellOverlapsAnObstacle()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        Assert.NotEmpty(map.Cells);
        foreach (var cell in map.Cells)
            foreach (var obstacle in map.Obstacles)
                Assert.False(Overlaps(cell.Rect, obstacle), $"{cell} overlaps {obstacle}");
    }

    [Fact]
    public void TheGapBetweenTwoColumnsIsOneVerticalCell()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        var gap = map.CellAt(new GraphPoint(150f, 120f), vertical: true);
        Assert.True(gap >= 0);
        var rect = map.Cells[gap].Rect;
        Assert.True(map.Cells[gap].Vertical);
        Assert.Equal(106f, rect.X, 0.01f);
        Assert.Equal(194f, rect.Right, 0.01f);
        // The column gap runs the whole height of the drawing: nothing sits in it.
        Assert.True(rect.Y <= map.Bounds.Y + 0.01f && rect.Bottom >= map.Bounds.Bottom - 0.01f);
    }

    [Fact]
    public void TheGapBetweenTwoRowsIsOneHorizontalCell()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        var gap = map.CellAt(new GraphPoint(250f, 70f), vertical: false);
        Assert.True(gap >= 0);
        var rect = map.Cells[gap].Rect;
        Assert.False(map.Cells[gap].Vertical);
        Assert.Equal(46f, rect.Y, 0.01f);
        Assert.Equal(94f, rect.Bottom, 0.01f);
        Assert.True(rect.X <= map.Bounds.X + 0.01f && rect.Right >= map.Bounds.Right - 0.01f);
    }

    [Fact]
    public void JitteredRowsStillMergeIntoOneCell()
    {
        var rects = Grid();
        // Nudge every card by up to 1.5 units: the boundaries no longer line up exactly.
        for (int i = 0; i < rects.Count; i++)
            rects[i] = new GraphRect(rects[i].X + ((i * 7) % 4) - 1.5f, rects[i].Y + ((i * 5) % 4) - 1.5f, rects[i].Width, rects[i].Height);
        var aligned = CorridorMap.Build(Grid(), 6f);
        var jittered = CorridorMap.Build(rects, 6f);
        Assert.Equal(aligned.Cells.Count, jittered.Cells.Count);
        foreach (var cell in jittered.Cells)
            foreach (var obstacle in jittered.Obstacles)
                Assert.False(Overlaps(cell.Rect, obstacle));
    }

    [Fact]
    public void CellsNarrowerThanTwoMarginsAreDropped()
    {
        // Two cards 8 units apart with a margin of 6: the grown rectangles overlap, so no
        // vertical cell lies between them.
        var map = CorridorMap.Build([Card(0f, 0f), Card(108f, 0f)], 6f);
        Assert.Equal(-1, map.CellAt(new GraphPoint(104f, 20f), vertical: true));
    }

    [Fact]
    public void CellOfRun_FindsTheCellHoldingAFreeRunAndRejectsAnObstructedOne()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        int gap = map.CellOfRun(new GraphPoint(150f, 20f), new GraphPoint(150f, 220f));
        Assert.Equal(map.CellAt(new GraphPoint(150f, 120f), vertical: true), gap);
        Assert.Equal(-1, map.CellOfRun(new GraphPoint(50f, 20f), new GraphPoint(50f, 220f)));
        int row = map.CellOfRun(new GraphPoint(0f, 70f), new GraphPoint(500f, 70f));
        Assert.Equal(map.CellAt(new GraphPoint(250f, 70f), vertical: false), row);
    }

    [Fact]
    public void SegmentHitsObstacle_SkipsTheTwoEndpointsOnly()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        // From card 0 (column 0, row 0) straight through card 3 (column 1, row 0) to card 6.
        Assert.True(map.SegmentHitsObstacle(new GraphPoint(100f, 20f), new GraphPoint(400f, 20f), 0, 6));
        Assert.False(map.SegmentHitsObstacle(new GraphPoint(100f, 20f), new GraphPoint(200f, 20f), 0, 3));
        Assert.False(map.SegmentHitsObstacle(new GraphPoint(150f, -40f), new GraphPoint(150f, 300f), -1, -1));
    }

    private static bool Overlaps(GraphRect a, GraphRect b) =>
        a.X < b.Right - 0.001f && b.X < a.Right - 0.001f && a.Y < b.Bottom - 0.001f && b.Y < a.Bottom - 0.001f;
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorMapTests"`
Expected: build error — `RectGrid` and `CorridorMap` do not exist.

- [ ] **Step 3: Write `RectGrid`**

`src/Darkraise.Win32UI/Controls/NodeGraph/RectGrid.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A uniform grid over a fixed set of rectangles, for "which rectangles overlap this area" in
/// far less than a linear scan. Results are unique and ascending, so a caller that takes the
/// first hit gets the same one every time.
/// </summary>
internal sealed class RectGrid
{
    private readonly IReadOnlyList<GraphRect> _rects;

    private readonly List<int>[] _bins;

    private readonly int _columns;

    private readonly int _rows;

    private readonly float _x0;

    private readonly float _y0;

    private readonly float _binWidth;

    private readonly float _binHeight;

    private readonly int[] _stamp;

    private int _stampValue;

    internal RectGrid(IReadOnlyList<GraphRect> rects, GraphRect bounds)
    {
        _rects = rects;
        int side = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(MathF.Max(1, rects.Count))), 1, 256);
        _columns = side;
        _rows = side;
        _x0 = bounds.X;
        _y0 = bounds.Y;
        _binWidth = MathF.Max(bounds.Width / _columns, 0.001f);
        _binHeight = MathF.Max(bounds.Height / _rows, 0.001f);
        _bins = new List<int>[_columns * _rows];
        for (int i = 0; i < _bins.Length; i++)
            _bins[i] = [];
        _stamp = new int[rects.Count];

        for (int i = 0; i < rects.Count; i++)
        {
            var (c0, c1, r0, r1) = Range(rects[i]);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    _bins[(r * _columns) + c].Add(i);
        }
    }

    private (int C0, int C1, int R0, int R1) Range(GraphRect area)
    {
        int c0 = Math.Clamp((int)MathF.Floor((area.X - _x0) / _binWidth), 0, _columns - 1);
        int c1 = Math.Clamp((int)MathF.Floor((area.Right - _x0) / _binWidth), 0, _columns - 1);
        int r0 = Math.Clamp((int)MathF.Floor((area.Y - _y0) / _binHeight), 0, _rows - 1);
        int r1 = Math.Clamp((int)MathF.Floor((area.Bottom - _y0) / _binHeight), 0, _rows - 1);
        return (c0, c1, r0, r1);
    }

    /// <summary>Indices of every rectangle whose closed box overlaps <paramref name="area"/>, ascending.</summary>
    internal void Query(GraphRect area, List<int> into)
    {
        into.Clear();
        if (_rects.Count == 0)
            return;
        _stampValue++;
        var (c0, c1, r0, r1) = Range(area);
        for (int r = r0; r <= r1; r++)
        {
            for (int c = c0; c <= c1; c++)
            {
                foreach (int i in _bins[(r * _columns) + c])
                {
                    if (_stamp[i] == _stampValue)
                        continue;
                    _stamp[i] = _stampValue;
                    var rect = _rects[i];
                    if (rect.X <= area.Right && area.X <= rect.Right && rect.Y <= area.Bottom && area.Y <= rect.Bottom)
                        into.Add(i);
                }
            }
        }

        into.Sort();
    }
}
```

- [ ] **Step 4: Write `CorridorMap` (cells, lookup, hit test; adjacency and ports come in Task 2)**

`src/Darkraise.Win32UI/Controls/NodeGraph/CorridorMap.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The free space between the node rectangles, as two decompositions: vertical cells (one per
/// free interval of a strip between consecutive x boundaries, merged across strips while the
/// interval stays the same within the margin) hold vertical runs, horizontal cells hold
/// horizontal runs. A merged cell takes the intersection of the intervals it merged, so it never
/// enters an obstacle. Cells too narrow to hold a lane are dropped. Obstacles are the rectangles
/// grown by the margin; nothing routed comes closer to a card than that.
/// </summary>
internal sealed class CorridorMap
{
    /// <summary>Free space is kept this far beyond the outermost obstacle so a route can go round the drawing.</summary>
    internal const float OuterPadding = 64f;

    internal readonly record struct Cell(GraphRect Rect, bool Vertical);

    private readonly RectGrid _cellGrid;

    private readonly RectGrid _obstacleGrid;

    private readonly List<int> _scratch = [];

    private CorridorMap(IReadOnlyList<GraphRect> obstacles, float margin, GraphRect bounds, IReadOnlyList<Cell> cells)
    {
        Obstacles = obstacles;
        Margin = margin;
        Bounds = bounds;
        Cells = cells;
        _cellGrid = new RectGrid(cells.Select(c => c.Rect).ToList(), bounds);
        _obstacleGrid = new RectGrid(obstacles, bounds);
        Adjacent = BuildAdjacency();
    }

    /// <summary>The input rectangles grown by <see cref="Margin"/>; the index is the obstacle id.</summary>
    internal IReadOnlyList<GraphRect> Obstacles { get; }

    internal float Margin { get; }

    internal GraphRect Bounds { get; }

    /// <summary>Vertical cells first, then horizontal; the index is the cell id.</summary>
    internal IReadOnlyList<Cell> Cells { get; }

    internal static GraphRect Grow(GraphRect r, float by) => new(r.X - by, r.Y - by, r.Width + (2f * by), r.Height + (2f * by));

    internal static bool Contains(GraphRect r, GraphPoint p) => p.X >= r.X && p.X <= r.Right && p.Y >= r.Y && p.Y <= r.Bottom;

    internal static CorridorMap Build(IReadOnlyList<GraphRect> rects, float margin)
    {
        ArgumentNullException.ThrowIfNull(rects);
        var grown = new List<GraphRect>(rects.Count);
        foreach (var r in rects)
            grown.Add(Grow(r, margin));

        GraphRect bounds;
        if (grown.Count == 0)
        {
            bounds = new GraphRect(-OuterPadding, -OuterPadding, 2f * OuterPadding, 2f * OuterPadding);
        }
        else
        {
            bounds = grown[0];
            foreach (var r in grown)
                bounds = bounds.Union(r);
            bounds = Grow(bounds, OuterPadding);
        }

        var cells = new List<Cell>();
        foreach (var rect in Sweep(grown, bounds, margin))
            cells.Add(new Cell(rect, true));
        var transposed = grown.Select(Transpose).ToList();
        foreach (var rect in Sweep(transposed, Transpose(bounds), margin))
            cells.Add(new Cell(Transpose(rect), false));
        return new CorridorMap(grown, margin, bounds, cells);
    }

    private static GraphRect Transpose(GraphRect r) => new(r.Y, r.X, r.Height, r.Width);

    /// <summary>
    /// Vertical cells of <paramref name="rects"/>: the sorted distinct x boundaries cut the plane
    /// into strips; a strip's free y intervals are the complement of the obstacles covering it;
    /// an interval that matches an open cell's original interval within the margin extends that
    /// cell (taking the intersection), otherwise it opens a new one.
    /// </summary>
    private static List<GraphRect> Sweep(List<GraphRect> rects, GraphRect bounds, float margin)
    {
        var xs = new SortedSet<float> { bounds.X, bounds.Right };
        foreach (var r in rects)
        {
            xs.Add(r.X);
            xs.Add(r.Right);
        }

        var boundaries = xs.ToArray();
        var byLeft = Enumerable.Range(0, rects.Count).OrderBy(i => rects[i].X).ThenBy(i => i).ToList();
        var active = new List<int>();
        var open = new List<(float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left)>();
        var result = new List<GraphRect>();
        var blocked = new List<(float Top, float Bottom)>();
        var free = new List<(float Top, float Bottom)>();
        int next = 0;

        void Close((float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left) cell, float right)
        {
            float width = right - cell.Left;
            float height = cell.Bottom - cell.Top;
            if (width >= 2f * margin && height > 0f)
                result.Add(new GraphRect(cell.Left, cell.Top, width, height));
        }

        for (int i = 0; i + 1 < boundaries.Length; i++)
        {
            float left = boundaries[i];
            float right = boundaries[i + 1];
            if (right - left <= 0f)
                continue;

            while (next < byLeft.Count && rects[byLeft[next]].X <= left)
                active.Add(byLeft[next++]);
            active.RemoveAll(r => rects[r].Right <= left);

            blocked.Clear();
            foreach (int r in active)
                blocked.Add((rects[r].Y, rects[r].Bottom));
            blocked.Sort();

            free.Clear();
            float cursor = bounds.Y;
            foreach (var (top, bottom) in blocked)
            {
                if (top > cursor)
                    free.Add((cursor, top));
                cursor = MathF.Max(cursor, bottom);
            }

            if (cursor < bounds.Bottom)
                free.Add((cursor, bounds.Bottom));

            var stillOpen = new List<(float Top, float Bottom, float OriginalTop, float OriginalBottom, float Left)>();
            foreach (var (top, bottom) in free)
            {
                int match = -1;
                for (int o = 0; o < open.Count; o++)
                {
                    if (MathF.Abs(open[o].OriginalTop - top) <= margin && MathF.Abs(open[o].OriginalBottom - bottom) <= margin)
                    {
                        match = o;
                        break;
                    }
                }

                if (match >= 0)
                {
                    var cell = open[match];
                    open.RemoveAt(match);
                    stillOpen.Add((MathF.Max(cell.Top, top), MathF.Min(cell.Bottom, bottom), cell.OriginalTop, cell.OriginalBottom, cell.Left));
                }
                else
                {
                    stillOpen.Add((top, bottom, top, bottom, left));
                }
            }

            foreach (var cell in open)
                Close(cell, left);
            open = stillOpen;
        }

        foreach (var cell in open)
            Close(cell, boundaries[^1]);
        return result;
    }

    /// <summary>The lowest-indexed cell of the given axis whose rectangle contains <paramref name="p"/>, or -1.</summary>
    internal int CellAt(GraphPoint p, bool vertical)
    {
        _cellGrid.Query(new GraphRect(p.X, p.Y, 0f, 0f), _scratch);
        foreach (int i in _scratch)
            if (Cells[i].Vertical == vertical && Contains(Cells[i].Rect, p))
                return i;
        return -1;
    }

    /// <summary>
    /// The cell of the run's own axis that holds the whole run: its cross coordinate strictly
    /// inside the cell and both ends inside along the axis, allowing the margin a merge may have
    /// trimmed. -1 when no cell does — the run touches an obstacle or straddles two cells.
    /// </summary>
    internal int CellOfRun(GraphPoint a, GraphPoint b)
    {
        bool vertical = MathF.Abs(a.X - b.X) < MathF.Abs(a.Y - b.Y);
        var box = new GraphRect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
        _cellGrid.Query(box, _scratch);
        foreach (int i in _scratch)
        {
            if (Cells[i].Vertical != vertical)
                continue;
            var rect = Cells[i].Rect;
            bool inside = vertical
                ? a.X > rect.X && a.X < rect.Right && box.Y >= rect.Y - Margin && box.Bottom <= rect.Bottom + Margin
                : a.Y > rect.Y && a.Y < rect.Bottom && box.X >= rect.X - Margin && box.Right <= rect.Right + Margin;
            if (inside)
                return i;
        }

        return -1;
    }

    /// <summary>Whether the segment passes through any grown obstacle other than the two skipped ids.</summary>
    internal bool SegmentHitsObstacle(GraphPoint a, GraphPoint b, int skipA, int skipB)
    {
        var box = new GraphRect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
        _obstacleGrid.Query(box, _scratch);
        foreach (int i in _scratch)
            if (i != skipA && i != skipB && LayoutMetricsCounter.SegmentHitsRect(a, b, Obstacles[i]))
                return true;
        return false;
    }

    internal IReadOnlyList<int>[] Adjacent { get; }

    private IReadOnlyList<int>[] BuildAdjacency()
    {
        var lists = new IReadOnlyList<int>[Cells.Count];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];
        return lists;
    }
}
```

The last two members are a stub that Task 2 replaces.

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorMapTests"`
Expected: 9 passed. Then `dotnet build-server shutdown`.

If `JitteredRowsStillMergeIntoOneCell` fails on the count: a jitter of ±1.5 keeps every boundary within the 6-unit merge tolerance, so the counts must match exactly; a mismatch means the match loop compared against the current (already trimmed) interval rather than the original one.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/RectGrid.cs src/Darkraise.Win32UI/Controls/NodeGraph/CorridorMap.cs tests/Darkraise.Tests/Win32UI/CorridorMapTests.cs
git commit -m "feat(nodegraph): corridor map cells over grown obstacles"
```

---

### Task 2: `CorridorMap` adjacency and ports

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/CorridorMap.cs` (replace the Task 1 stub)
- Test: `tests/Darkraise.Tests/Win32UI/CorridorMapTests.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `IReadOnlyList<int>[] Adjacent` (per cell, ascending, always the other axis); `GraphRect Overlap(int a, int b)`; `int PortCell(GraphPoint port, HandleSide side)`; `static bool IsHorizontalSide(HandleSide side)`; `bool HoldsCoordinate(int cell, float coordinate)` (the coordinate lies at least a margin inside the cell's extent along its run axis — a vertical cell's y range, a horizontal cell's x range).

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Add the failing tests**

Append to `CorridorMapTests`:

```csharp
    [Fact]
    public void AdjacencyJoinsAVerticalCellToTheHorizontalCellsItOverlaps()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        int gap = map.CellAt(new GraphPoint(150f, 120f), vertical: true);
        int row = map.CellAt(new GraphPoint(250f, 70f), vertical: false);
        Assert.Contains(row, map.Adjacent[gap]);
        Assert.Contains(gap, map.Adjacent[row]);
        Assert.All(map.Adjacent[gap], other => Assert.False(map.Cells[other].Vertical));
        var overlap = map.Overlap(gap, row);
        Assert.Equal(106f, overlap.X, 0.01f);
        Assert.Equal(46f, overlap.Y, 0.01f);
        Assert.Equal(88f, overlap.Width, 0.01f);
        Assert.Equal(48f, overlap.Height, 0.01f);
    }

    [Fact]
    public void AdjacencyIsSortedAndSymmetric()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        for (int i = 0; i < map.Cells.Count; i++)
        {
            var list = map.Adjacent[i];
            for (int k = 1; k < list.Count; k++)
                Assert.True(list[k] > list[k - 1]);
            foreach (int other in list)
                Assert.Contains(i, map.Adjacent[other]);
        }
    }

    [Fact]
    public void PortCell_IsTheCellJustOutsideThePortOnItsSide()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        // Card 3 sits at (200, 0); its right port is at (300, 20), its bottom port at (250, 40).
        int right = map.PortCell(new GraphPoint(300f, 20f), HandleSide.Right);
        Assert.True(right >= 0);
        Assert.False(map.Cells[right].Vertical);
        Assert.True(CorridorMap.Contains(map.Cells[right].Rect, new GraphPoint(320f, 20f)));

        int bottom = map.PortCell(new GraphPoint(250f, 40f), HandleSide.Bottom);
        Assert.True(bottom >= 0);
        Assert.True(map.Cells[bottom].Vertical);
        Assert.True(CorridorMap.Contains(map.Cells[bottom].Rect, new GraphPoint(250f, 60f)));
    }

    [Fact]
    public void PortCell_IsMinusOneWhenAnotherCardSitsAgainstThePort()
    {
        var map = CorridorMap.Build([Card(0f, 0f), Card(104f, 0f)], 6f);
        Assert.Equal(-1, map.PortCell(new GraphPoint(100f, 20f), HandleSide.Right));
    }

    [Fact]
    public void HoldsCoordinate_IsTrueAnywhereAlongTheRunAxis()
    {
        var map = CorridorMap.Build(Grid(), 6f);
        int row = map.CellAt(new GraphPoint(250f, 70f), vertical: false);
        Assert.True(map.HoldsCoordinate(row, 250f));
        Assert.True(map.HoldsCoordinate(row, map.Bounds.X + 2f));
        Assert.False(map.HoldsCoordinate(row, map.Bounds.X - 2f));
        int gap = map.CellAt(new GraphPoint(150f, 120f), vertical: true);
        Assert.True(map.HoldsCoordinate(gap, 120f));
        Assert.False(map.HoldsCoordinate(gap, map.Bounds.Bottom + 2f));
        // A vertical cell that stops short of a row still holds a port on that row's edge.
        int upper = map.CellAt(new GraphPoint(50f, 70f), vertical: true);
        Assert.True(map.HoldsCoordinate(upper, 46f));
        Assert.False(map.HoldsCoordinate(upper, 20f));
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorMapTests"`
Expected: build errors on `Overlap`, `PortCell`, `HoldsCoordinate`, `IsHorizontalSide`.

- [ ] **Step 3: Replace the stub**

Replace the `Adjacent` property and `BuildAdjacency` stub at the bottom of `CorridorMap` with:

```csharp
    /// <summary>Per cell, the cells of the other axis it overlaps by at least two margins both ways, ascending.</summary>
    internal IReadOnlyList<int>[] Adjacent { get; }

    private IReadOnlyList<int>[] BuildAdjacency()
    {
        var lists = new List<int>[Cells.Count];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = [];

        float least = 2f * Margin;
        var hits = new List<int>();
        for (int v = 0; v < Cells.Count; v++)
        {
            if (!Cells[v].Vertical)
                continue;
            _cellGrid.Query(Cells[v].Rect, hits);
            foreach (int h in hits)
            {
                if (Cells[h].Vertical)
                    continue;
                var o = Overlap(v, h);
                if (o.Width >= least && o.Height >= least)
                {
                    lists[v].Add(h);
                    lists[h].Add(v);
                }
            }
        }

        var result = new IReadOnlyList<int>[Cells.Count];
        for (int i = 0; i < lists.Length; i++)
        {
            lists[i].Sort();
            result[i] = lists[i];
        }

        return result;
    }

    /// <summary>The intersection of two cells' rectangles; negative width or height when they do not overlap.</summary>
    internal GraphRect Overlap(int a, int b)
    {
        var p = Cells[a].Rect;
        var q = Cells[b].Rect;
        float x = MathF.Max(p.X, q.X);
        float y = MathF.Max(p.Y, q.Y);
        return new GraphRect(x, y, MathF.Min(p.Right, q.Right) - x, MathF.Min(p.Bottom, q.Bottom) - y);
    }

    internal static bool IsHorizontalSide(HandleSide side) => side is HandleSide.Left or HandleSide.Right;

    /// <summary>
    /// The cell a port's first run lies in: the cell of the run's axis containing the point half
    /// a margin beyond the port's own grown rectangle. -1 when another obstacle covers that point
    /// — the port is walled in.
    /// </summary>
    internal int PortCell(GraphPoint port, HandleSide side)
    {
        float reach = 1.5f * Margin;
        var probe = side switch
        {
            HandleSide.Left => new GraphPoint(port.X - reach, port.Y),
            HandleSide.Right => new GraphPoint(port.X + reach, port.Y),
            HandleSide.Top => new GraphPoint(port.X, port.Y - reach),
            _ => new GraphPoint(port.X, port.Y + reach),
        };
        return CellAt(probe, vertical: !IsHorizontalSide(side));
    }

    /// <summary>
    /// Whether a run at <paramref name="coordinate"/> along the cell's run axis lies inside it.
    /// The cell edge is already a margin from any card (the obstacles are grown), so a port on a
    /// card's own row turns into the cell that ends at that row.
    /// </summary>
    internal bool HoldsCoordinate(int cell, float coordinate)
    {
        var rect = Cells[cell].Rect;
        return Cells[cell].Vertical
            ? coordinate >= rect.Y && coordinate <= rect.Bottom
            : coordinate >= rect.X && coordinate <= rect.Right;
    }
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorMapTests"`
Expected: 14 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/CorridorMap.cs tests/Darkraise.Tests/Win32UI/CorridorMapTests.cs
git commit -m "feat(nodegraph): corridor adjacency and port cells"
```

---
### Task 3: `LaneSpacing`, shared with `BuildStepChannels`

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/LaneSpacing.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs:108-109` (the channel formula in `BuildStepChannels`)
- Test: `tests/Darkraise.Tests/Win32UI/LaneSpacingTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `LaneSpacing.Spread(float lo, float hi, int index, int count) → float`; `LaneSpacing.Lane(float? Fixed, float? Preferred, float UsableLo, float UsableHi)`; `LaneSpacing.Assign(IReadOnlyList<Lane> lanes, float lo, float hi, float spacing) → float[]` (positions in the input order: free lanes in their input order get ascending positions; a fixed lane keeps its coordinate; a lone free lane with a preferred coordinate inside its usable range keeps it; every pair of positions differs).

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 2

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/LaneSpacingTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class LaneSpacingTests
{
    private static LaneSpacing.Lane Free(float lo = 0f, float hi = 100f, float? preferred = null) => new(null, preferred, lo, hi);

    private static LaneSpacing.Lane Fixed(float at) => new(at, null, at, at);

    [Fact]
    public void Spread_MatchesTheStepChannelFormula()
    {
        Assert.Equal(25f, LaneSpacing.Spread(0f, 100f, 0, 3));
        Assert.Equal(50f, LaneSpacing.Spread(0f, 100f, 1, 3));
        Assert.Equal(75f, LaneSpacing.Spread(0f, 100f, 2, 3));
        Assert.Equal(50f, LaneSpacing.Spread(0f, 100f, 0, 1));
    }

    [Fact]
    public void FreeLanesAreSpreadEvenlyInInputOrder()
    {
        var positions = LaneSpacing.Assign([Free(), Free(), Free()], 0f, 100f, 6f);
        Assert.Equal(new[] { 25f, 50f, 75f }, positions);
    }

    [Fact]
    public void ALoneFreeLaneKeepsItsPreferredCoordinateWhenUsable()
    {
        Assert.Equal(new[] { 37f }, LaneSpacing.Assign([Free(preferred: 37f)], 0f, 100f, 6f));
        Assert.Equal(new[] { 50f }, LaneSpacing.Assign([Free(lo: 40f, hi: 60f, preferred: 37f)], 0f, 100f, 6f));
    }

    [Fact]
    public void AFixedLaneKeepsItsCoordinateAndPushesFreeLanesAway()
    {
        var positions = LaneSpacing.Assign([Free(), Fixed(50f), Free()], 0f, 100f, 6f);
        Assert.Equal(50f, positions[1]);
        Assert.True(positions[0] <= 44f);
        Assert.True(positions[2] >= 56f);
    }

    [Fact]
    public void ANarrowCorridorCompressesTheSpacingButKeepsLanesDistinct()
    {
        var lanes = Enumerable.Range(0, 8).Select(_ => Free(0f, 20f)).ToList();
        var positions = LaneSpacing.Assign(lanes, 0f, 20f, 6f);
        Assert.Equal(8, positions.Distinct().Count());
        Assert.All(positions, p => Assert.InRange(p, 0f, 20f));
        for (int i = 1; i < positions.Length; i++)
            Assert.True(positions[i] > positions[i - 1]);
    }

    [Fact]
    public void UsableRangesAreHonoured()
    {
        var positions = LaneSpacing.Assign([Free(0f, 30f), Free(60f, 100f)], 0f, 100f, 6f);
        Assert.InRange(positions[0], 0f, 30f);
        Assert.InRange(positions[1], 60f, 100f);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LaneSpacingTests"`
Expected: build error — `LaneSpacing` does not exist.

- [ ] **Step 3: Write `LaneSpacing`**

`src/Darkraise.Win32UI/Controls/NodeGraph/LaneSpacing.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Where parallel runs sit across a corridor. <see cref="Spread"/> is the even spacing
/// <c>SpreadStepEdges</c> has always used; <see cref="Assign"/> adds what the router needs:
/// fixed lanes (a port run stays at its port), a usable sub-range per lane (the part of the
/// corridor its neighbours also cover), a preferred coordinate for a lone run, and a guarantee
/// that no two lanes coincide — the spacing halves until the runs fit, and as a last resort
/// consecutive lanes differ by a hundredth of a unit.
/// </summary>
internal static class LaneSpacing
{
    internal readonly record struct Lane(float? Fixed, float? Preferred, float UsableLo, float UsableHi);

    private const int Halvings = 6;

    private const float LastResort = 0.01f;

    internal static float Spread(float lo, float hi, int index, int count) => lo + ((hi - lo) * (index + 1) / (count + 1));

    internal static float[] Assign(IReadOnlyList<Lane> lanes, float lo, float hi, float spacing)
    {
        int n = lanes.Count;
        var positions = new float[n];
        if (n == 0)
            return positions;

        int free = 0;
        for (int i = 0; i < n; i++)
            if (lanes[i].Fixed is null)
                free++;

        if (free == 1 && n == 1 && lanes[0].Preferred is { } preferred && preferred >= lanes[0].UsableLo && preferred <= lanes[0].UsableHi)
        {
            positions[0] = preferred;
            return positions;
        }

        // Desired coordinates: fixed lanes at their own, free lanes spread over the corridor in
        // input order; then everything is handled in coordinate order.
        var desired = new float[n];
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            if (lanes[i].Fixed is { } at)
                desired[i] = at;
            else
                desired[i] = Math.Clamp(Spread(lo, hi, k++, free), lanes[i].UsableLo, lanes[i].UsableHi);
        }

        var order = Enumerable.Range(0, n).OrderBy(i => desired[i]).ThenBy(i => i).ToArray();
        var pos = new float[n];
        float s = spacing;
        for (int attempt = 0; attempt < Halvings; attempt++)
        {
            for (int o = 0; o < n; o++)
                pos[o] = desired[order[o]];

            for (int o = 1; o < n; o++)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Max(pos[o], pos[o - 1] + s), lane.UsableLo, lane.UsableHi);
            }

            for (int o = n - 2; o >= 0; o--)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Min(pos[o], pos[o + 1] - s), lane.UsableLo, lane.UsableHi);
            }

            for (int o = 1; o < n; o++)
            {
                var lane = lanes[order[o]];
                if (lane.Fixed is not null)
                    continue;
                pos[o] = Math.Clamp(MathF.Max(pos[o], pos[o - 1] + s), lane.UsableLo, lane.UsableHi);
            }

            bool apart = true;
            for (int o = 1; o < n && apart; o++)
                apart = pos[o] - pos[o - 1] >= s * 0.999f;
            if (apart)
                break;
            s /= 2f;
        }

        for (int o = 1; o < n; o++)
            if (lanes[order[o]].Fixed is null && pos[o] <= pos[o - 1])
                pos[o] = pos[o - 1] + LastResort;

        for (int o = 0; o < n; o++)
            positions[order[o]] = pos[o];
        return positions;
    }
}
```

- [ ] **Step 4: Make `BuildStepChannels` use `Spread`**

In `NodeGraph.EdgeRendering.cs`, replace

```csharp
            for (int i = 0; i < ordered.Count; i++)
                channels[ordered[i].Edge.Id] = nearest + (direction * width * (i + 1) / (ordered.Count + 1));
```

with

```csharp
            float lo = MathF.Min(nearest, targetAlong);
            float hi = MathF.Max(nearest, targetAlong);
            for (int i = 0; i < ordered.Count; i++)
                channels[ordered[i].Edge.Id] = LaneSpacing.Spread(lo, hi, direction > 0 ? i : ordered.Count - 1 - i, ordered.Count);
```

- [ ] **Step 5: Run the new and the existing channel tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~LaneSpacingTests|FullyQualifiedName~NodeGraphStepChannelTests"`
Expected: 6 + 6 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/LaneSpacing.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/LaneSpacingTests.cs
git commit -m "feat(nodegraph): lane spacing shared with step channels"
```

---

### Task 4: `CorridorRouter` — requests, fast path, search

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs` (`Polyline`, `Simplify`, `Emit` become `internal static`)
- Test: `tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs`

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces: `public sealed record EdgeRoutingMetrics(int Routed, int Searched, int Occluded, int Crossings, int Bends, long ElapsedMs)`. `CorridorRouter.Request(string EdgeId, GraphPoint Source, HandleSide SourceSide, int SourceObstacle, GraphPoint Target, HandleSide TargetSide, int TargetObstacle)`; `CorridorRouter.Route(string EdgeId, IReadOnlyList<GraphPoint> Points, bool Searched, bool Occluded)`; `CorridorRouter.Result(IReadOnlyList<Route> Routes, EdgeRoutingMetrics Metrics)`; `CorridorRouter.Compute(CorridorMap map, IReadOnlyList<Request> requests, bool bundleFanIn) → Result` (routes in ordinal id order). Internal `Run` and `Plan` classes that Tasks 5 and 6 extend; `AssignLanes(CorridorMap, List<Plan>)` which this task writes provisionally (centre of the usable range) and Task 5 replaces.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class CorridorRouterTests
{
    private const float Margin = 6f;

    private static GraphRect Card(float x, float y) => new(x, y, 100f, 40f);

    /// <summary>Three columns of three cards, 200 apart in x and 100 in y; card index = column * 3 + row.</summary>
    internal static List<GraphRect> Grid()
    {
        var rects = new List<GraphRect>();
        for (int c = 0; c < 3; c++)
            for (int r = 0; r < 3; r++)
                rects.Add(Card(c * 200f, r * 100f));
        return rects;
    }

    private static GraphPoint RightPort(GraphRect r) => new(r.Right, r.Y + (r.Height / 2f));

    private static GraphPoint LeftPort(GraphRect r) => new(r.X, r.Y + (r.Height / 2f));

    internal static CorridorRouter.Request LeftToRight(string id, List<GraphRect> rects, int from, int to) =>
        new(id, RightPort(rects[from]), HandleSide.Right, from, LeftPort(rects[to]), HandleSide.Left, to);

    internal static void AssertClear(CorridorMap map, CorridorRouter.Route route, CorridorRouter.Request request)
    {
        var points = route.Points;
        Assert.True(points.Count >= 2);
        Assert.Equal(request.Source, points[0]);
        Assert.Equal(request.Target, points[^1]);
        for (int i = 1; i < points.Count; i++)
        {
            Assert.True(MathF.Abs(points[i].X - points[i - 1].X) < 0.001f || MathF.Abs(points[i].Y - points[i - 1].Y) < 0.001f, "not axis-aligned");
            Assert.False(map.SegmentHitsObstacle(points[i - 1], points[i], request.SourceObstacle, request.TargetObstacle), $"segment {i} of {route.EdgeId} runs under a card");
        }
    }

    [Fact]
    public void AnAlignedPairIsOneStraightRun()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 3);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.False(route.Searched);
        Assert.False(route.Occluded);
        Assert.Equal(2, route.Points.Count);
        Assert.Equal(1, result.Metrics.Routed);
        Assert.Equal(0, result.Metrics.Bends);
    }

    [Fact]
    public void TheFastPathKeepsThePlainPolylineWhenNothingIsInTheWay()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 4);
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        Assert.False(route.Searched);
        AssertClear(map, route, request);
        Assert.Equal(4, route.Points.Count);
        Assert.Equal(150f, route.Points[1].X, 0.01f);
        Assert.Equal(150f, route.Points[2].X, 0.01f);
    }

    [Fact]
    public void AnObstructedEdgeIsSearchedRoundTheCard()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Card 0 to card 6: the straight line runs through card 3.
        var request = LeftToRight("e", rects, 0, 6);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.True(route.Searched);
        Assert.False(route.Occluded);
        AssertClear(map, route, request);
        Assert.Equal(1, result.Metrics.Searched);
        Assert.True(result.Metrics.Bends >= 2);
    }

    [Fact]
    public void ADiagonalNeighbourIsSearchedWhenTheMidpointRunIsBlocked()
    {
        var rects = Grid();
        // A card parked exactly in the column gap where the plain route would turn.
        rects.Add(Card(120f, 30f));
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 4);
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        Assert.True(route.Searched);
        AssertClear(map, route, request);
    }

    [Fact]
    public void AWalledInPortFallsBackToThePlainPathAndIsCounted()
    {
        var rects = new List<GraphRect> { Card(0f, 0f), Card(104f, 0f), Card(300f, 0f) };
        var map = CorridorMap.Build(rects, Margin);
        var request = LeftToRight("e", rects, 0, 2);
        var result = CorridorRouter.Compute(map, [request], bundleFanIn: false);
        var route = Assert.Single(result.Routes);
        Assert.True(route.Occluded);
        Assert.Equal(1, result.Metrics.Occluded);
        var plain = SmoothStepEdgeRouter.Polyline(new EdgeRouteContext(request.Source, HandleSide.Right, request.Target, HandleSide.Left));
        Assert.Equal(plain, route.Points);
    }

    [Fact]
    public void RoutesComeBackInOrdinalIdOrderWhateverTheInputOrder()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var a = LeftToRight("a", rects, 0, 6);
        var b = LeftToRight("b", rects, 1, 4);
        var forward = CorridorRouter.Compute(map, [a, b], bundleFanIn: false);
        var reversed = CorridorRouter.Compute(map, [b, a], bundleFanIn: false);
        Assert.Equal(new[] { "a", "b" }, forward.Routes.Select(r => r.EdgeId));
        Assert.Equal(forward.Routes.Select(r => r.Points), reversed.Routes.Select(r => r.Points));
        Assert.Equal(forward.Metrics with { ElapsedMs = 0 }, reversed.Metrics with { ElapsedMs = 0 });
    }

    [Fact]
    public void ATopPortRoutesDownwardsFirst()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Card 0's bottom port to card 4's top port.
        var request = new CorridorRouter.Request("e", new GraphPoint(50f, 40f), HandleSide.Bottom, 0, new GraphPoint(250f, 100f), HandleSide.Top, 4);
        var route = Assert.Single(CorridorRouter.Compute(map, [request], bundleFanIn: false).Routes);
        AssertClear(map, route, request);
        Assert.True(route.Points[1].Y > 40f && MathF.Abs(route.Points[1].X - 50f) < 0.001f);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: build error — `CorridorRouter`, `EdgeRoutingMetrics` do not exist; `SmoothStepEdgeRouter.Polyline` is private.

- [ ] **Step 3: Open the smooth-step internals**

In `SmoothStepEdgeRouter.cs` change `private static List<GraphPoint> Polyline(in EdgeRouteContext context)` to `internal static List<GraphPoint> Polyline(in EdgeRouteContext context)`, `private static List<GraphPoint> Simplify(List<GraphPoint> points)` to `internal static List<GraphPoint> Simplify(List<GraphPoint> points)`, and `private static EdgePath Emit(List<GraphPoint> points, float radius)` to `internal static EdgePath Emit(List<GraphPoint> points, float radius)`.

- [ ] **Step 4: Write `EdgeRoutingMetrics`**

`src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// What the obstacle-avoiding router did on its last build: <see cref="Routed"/> eligible edges,
/// of which <see cref="Searched"/> needed the corridor search because the plain path ran under a
/// card and <see cref="Occluded"/> had no route at all and kept the plain path;
/// <see cref="Crossings"/> between the routed polylines, <see cref="Bends"/> over all of them,
/// and the build time.
/// </summary>
public sealed record EdgeRoutingMetrics(int Routed, int Searched, int Occluded, int Crossings, int Bends, long ElapsedMs);
```

- [ ] **Step 5: Write `CorridorRouter`**

`src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Routes every eligible edge through a <see cref="CorridorMap"/>. Each edge first takes the plain
/// smooth-step polyline; if no segment runs under a foreign card it stands, and its runs are only
/// mapped to their cells so they can share the corridor. Otherwise an A* over the cell graph
/// finds a path from the source port's cell to the target port's, costing length, bends and the
/// edges already through a cell. A port with no free cell beside it is walled in: the edge keeps
/// the plain path and is counted. Runs then get lanes (<see cref="LaneSpacing"/>), fan-in trunks
/// merge when asked, and every route comes back as an axis-aligned polyline in ordinal id order.
/// </summary>
internal static class CorridorRouter
{
    [ThemeExempt("routing cost: graph units a turn is worth, not themed chrome")]
    internal const float BendPenalty = 40f;

    [ThemeExempt("routing cost: graph units per edge already through a cell, not themed chrome")]
    internal const float OccupancyPenalty = 12f;

    internal readonly record struct Request(
        string EdgeId,
        GraphPoint Source,
        HandleSide SourceSide,
        int SourceObstacle,
        GraphPoint Target,
        HandleSide TargetSide,
        int TargetObstacle
    );

    internal sealed record Route(string EdgeId, IReadOnlyList<GraphPoint> Points, bool Searched, bool Occluded);

    internal sealed record Result(IReadOnlyList<Route> Routes, EdgeRoutingMetrics Metrics);

    /// <summary>One axis-aligned segment of a route, in one cell, at one coordinate across the cell.</summary>
    internal sealed class Run
    {
        public int Cell { get; init; } = -1;

        public bool Vertical { get; init; }

        /// <summary>A port run's coordinate: it leaves the port where the port is.</summary>
        public float? Fixed { get; init; }

        /// <summary>A fast-path run's own coordinate, kept when the run is alone in its cell.</summary>
        public float? Preferred { get; init; }

        public float UsableLo { get; set; }

        public float UsableHi { get; set; }

        public float Position { get; set; }
    }

    internal sealed class Plan
    {
        public required Request Request { get; init; }

        public required IReadOnlyList<GraphPoint> Plain { get; init; }

        public List<Run> Runs { get; set; } = [];

        public bool Searched { get; set; }

        public bool Occluded { get; set; }
    }

    internal static Result Compute(CorridorMap map, IReadOnlyList<Request> requests, bool bundleFanIn)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(requests);

        var ordered = requests.OrderBy(r => r.EdgeId, StringComparer.Ordinal).ToList();
        var uses = new int[map.Cells.Count];
        var plans = new List<Plan>(ordered.Count);
        int searched = 0, occluded = 0;
        foreach (var request in ordered)
        {
            var plain = SmoothStepEdgeRouter.Polyline(new EdgeRouteContext(request.Source, request.SourceSide, request.Target, request.TargetSide));
            var plan = new Plan { Request = request, Plain = plain };
            int c0 = map.PortCell(request.Source, request.SourceSide);
            int ck = map.PortCell(request.Target, request.TargetSide);
            if (c0 >= 0 && ck >= 0 && TryFastPath(map, plan, c0, ck))
            {
                // Kept as it is.
            }
            else if (c0 >= 0 && ck >= 0 && TrySearch(map, plan, c0, ck, uses))
            {
                searched++;
            }
            else
            {
                plan.Occluded = true;
                plan.Runs = [];
                occluded++;
            }

            foreach (var run in plan.Runs)
                if (run.Cell >= 0)
                    uses[run.Cell]++;
            plans.Add(plan);
        }

        AssignLanes(map, plans);
        if (bundleFanIn)
            Bundle(plans);

        var routes = new List<Route>(plans.Count);
        int bends = 0;
        foreach (var plan in plans)
        {
            var points = plan.Occluded ? plan.Plain : Polyline(plan);
            bends += Math.Max(0, points.Count - 2);
            routes.Add(new Route(plan.Request.EdgeId, points, plan.Searched, plan.Occluded));
        }

        int crossings = CountCrossings(routes);
        return new Result(routes, new EdgeRoutingMetrics(ordered.Count, searched, occluded, crossings, bends, 0));
    }

    /// <summary>
    /// The plain polyline stands when none of its segments runs under a foreign card and every
    /// interior run lies in one cell that its neighbours reach.
    /// </summary>
    private static bool TryFastPath(CorridorMap map, Plan plan, int c0, int ck)
    {
        var points = plan.Plain;
        var r = plan.Request;
        if (points.Count < 2)
            return false;

        var runs = new List<Run>(points.Count - 1);
        for (int i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (map.SegmentHitsObstacle(a, b, r.SourceObstacle, r.TargetObstacle))
                return false;

            bool vertical = MathF.Abs(a.X - b.X) < MathF.Abs(a.Y - b.Y);
            bool first = i == 1;
            bool last = i == points.Count - 1;
            if (first || last)
            {
                float fixedAt = vertical ? a.X : a.Y;
                runs.Add(new Run { Cell = first ? c0 : ck, Vertical = vertical, Fixed = fixedAt });
                continue;
            }

            int cell = map.CellOfRun(a, b);
            if (cell < 0)
                return false;
            runs.Add(new Run { Cell = cell, Vertical = vertical, Preferred = vertical ? a.X : a.Y });
        }

        if (!SetUsable(map, runs))
            return false;
        plan.Runs = runs;
        return true;
    }

    /// <summary>The usable cross range of every interior run: its cell's, narrowed to what the two neighbouring cells also cover, less a margin.</summary>
    private static bool SetUsable(CorridorMap map, List<Run> runs)
    {
        float m = map.Margin;
        for (int i = 1; i + 1 < runs.Count; i++)
        {
            var rect = map.Cells[runs[i].Cell].Rect;
            var p = map.Cells[runs[i - 1].Cell].Rect;
            var q = map.Cells[runs[i + 1].Cell].Rect;
            float lo, hi;
            if (runs[i].Vertical)
            {
                lo = MathF.Max(rect.X, MathF.Max(p.X, q.X)) + m;
                hi = MathF.Min(rect.Right, MathF.Min(p.Right, q.Right)) - m;
            }
            else
            {
                lo = MathF.Max(rect.Y, MathF.Max(p.Y, q.Y)) + m;
                hi = MathF.Min(rect.Bottom, MathF.Min(p.Bottom, q.Bottom)) - m;
            }

            if (lo > hi)
                return false;
            runs[i].UsableLo = lo;
            runs[i].UsableHi = hi;
        }

        return true;
    }

    private static float Manhattan(GraphPoint a, GraphPoint b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y);

    private static GraphPoint Centre(GraphRect r) => new(r.X + (r.Width / 2f), r.Y + (r.Height / 2f));

    /// <summary>Where a port run turns into a neighbouring cell: the port's own coordinate along the run, the overlap's centre across it.</summary>
    private static GraphPoint Turn(CorridorMap map, int portCell, int other, GraphPoint port, bool portHorizontal)
    {
        var centre = Centre(map.Overlap(portCell, other));
        return portHorizontal ? new GraphPoint(centre.X, port.Y) : new GraphPoint(port.X, centre.Y);
    }

    private static bool FacesForward(in Request r) =>
        (r.SourceSide, r.TargetSide) switch
        {
            (HandleSide.Right, HandleSide.Left) => r.Target.X > r.Source.X,
            (HandleSide.Left, HandleSide.Right) => r.Target.X < r.Source.X,
            (HandleSide.Bottom, HandleSide.Top) => r.Target.Y > r.Source.Y,
            (HandleSide.Top, HandleSide.Bottom) => r.Target.Y < r.Source.Y,
            _ => false,
        };

    private static bool IsAdjacent(CorridorMap map, int a, int b)
    {
        var list = map.Adjacent[a];
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (list[mid] == b)
                return true;
            if (list[mid] < b)
                lo = mid + 1;
            else
                hi = mid - 1;
        }

        return false;
    }

    /// <summary>
    /// A* from the source port's cell to the target port's over the cell adjacency. The
    /// state is a cell; its entry point is where the route turned into it (the centre of the
    /// overlap with the previous cell — the lanes are not known yet); cost is Manhattan length
    /// plus a bend per cell and an occupancy charge per edge already through it; the heuristic is
    /// the Manhattan distance to the target. Two direct shapes skip the search: a straight run
    /// between facing ports in one cell, and an L between two adjacent port cells.
    /// </summary>
    private static bool TrySearch(CorridorMap map, Plan plan, int c0, int ck, int[] uses)
    {
        var r = plan.Request;
        bool sourceHorizontal = CorridorMap.IsHorizontalSide(r.SourceSide);
        bool targetHorizontal = CorridorMap.IsHorizontalSide(r.TargetSide);
        float sourceCoord = sourceHorizontal ? r.Source.Y : r.Source.X;
        float targetCoord = targetHorizontal ? r.Target.Y : r.Target.X;
        float m = map.Margin;
        var cells = map.Cells;

        if (c0 == ck && sourceHorizontal == targetHorizontal && MathF.Abs(sourceCoord - targetCoord) < 0.001f && FacesForward(r))
        {
            plan.Runs = [new Run { Cell = c0, Vertical = !sourceHorizontal, Fixed = sourceCoord }];
            plan.Searched = true;
            return true;
        }

        if (sourceHorizontal != targetHorizontal && IsAdjacent(map, c0, ck))
        {
            var corner = sourceHorizontal ? new GraphPoint(r.Target.X, r.Source.Y) : new GraphPoint(r.Source.X, r.Target.Y);
            var o = map.Overlap(c0, ck);
            if (corner.X >= o.X + m && corner.X <= o.Right - m && corner.Y >= o.Y + m && corner.Y <= o.Bottom - m)
            {
                plan.Runs =
                [
                    new Run { Cell = c0, Vertical = !sourceHorizontal, Fixed = sourceCoord },
                    new Run { Cell = ck, Vertical = !targetHorizontal, Fixed = targetCoord },
                ];
                plan.Searched = true;
                return true;
            }
        }

        int n = cells.Count;
        var g = new float[n];
        Array.Fill(g, float.PositiveInfinity);
        var came = new int[n];
        Array.Fill(came, -1);
        var entry = new GraphPoint[n];
        var closed = new bool[n];
        var open = new PriorityQueue<int, (float F, int Cell)>();

        foreach (int first in map.Adjacent[c0])
        {
            if (!map.HoldsCoordinate(first, sourceCoord))
                continue;
            var turn = Turn(map, c0, first, r.Source, sourceHorizontal);
            float cost = Manhattan(r.Source, turn) + (OccupancyPenalty * uses[first]);
            if (cost < g[first])
            {
                g[first] = cost;
                entry[first] = turn;
                open.Enqueue(first, (cost + Manhattan(turn, r.Target), first));
            }
        }

        int goal = -1;
        float best = float.PositiveInfinity;
        while (open.TryDequeue(out int cell, out var key))
        {
            if (closed[cell])
                continue;
            if (key.F >= best)
                break;
            closed[cell] = true;

            if (cells[cell].Vertical != cells[ck].Vertical && IsAdjacent(map, ck, cell) && map.HoldsCoordinate(cell, targetCoord))
            {
                var last = Turn(map, ck, cell, r.Target, targetHorizontal);
                float finish = g[cell] + Manhattan(entry[cell], last) + Manhattan(last, r.Target);
                if (finish < best)
                {
                    best = finish;
                    goal = cell;
                }
            }

            foreach (int next in map.Adjacent[cell])
            {
                if (closed[next])
                    continue;
                var turn = Centre(map.Overlap(cell, next));
                float cost = g[cell] + Manhattan(entry[cell], turn) + BendPenalty + (OccupancyPenalty * uses[next]);
                if (cost < g[next])
                {
                    g[next] = cost;
                    entry[next] = turn;
                    came[next] = cell;
                    open.Enqueue(next, (cost + Manhattan(turn, r.Target), next));
                }
            }
        }

        if (goal < 0)
            return false;

        var path = new List<int>();
        for (int c = goal; c >= 0; c = came[c])
            path.Add(c);
        path.Reverse();

        var runs = new List<Run>(path.Count + 2) { new Run { Cell = c0, Vertical = !sourceHorizontal, Fixed = sourceCoord } };
        foreach (int c in path)
            runs.Add(new Run { Cell = c, Vertical = cells[c].Vertical });
        runs.Add(new Run { Cell = ck, Vertical = !targetHorizontal, Fixed = targetCoord });
        if (!SetUsable(map, runs))
            return false;
        plan.Runs = runs;
        plan.Searched = true;
        return true;
    }

    /// <summary>Provisional until Task 5: a free run sits at its preferred coordinate when usable, else mid-range.</summary>
    private static void AssignLanes(CorridorMap map, List<Plan> plans)
    {
        foreach (var plan in plans)
        {
            foreach (var run in plan.Runs)
            {
                if (run.Fixed is { } at)
                    run.Position = at;
                else if (run.Preferred is { } preferred && preferred >= run.UsableLo && preferred <= run.UsableHi)
                    run.Position = preferred;
                else
                    run.Position = (run.UsableLo + run.UsableHi) / 2f;
            }
        }
    }

    /// <summary>Provisional until Task 6.</summary>
    private static void Bundle(List<Plan> plans)
    {
    }

    /// <summary>Source, one corner per pair of consecutive runs (the vertical run's x, the horizontal run's y), target — collinear points dropped.</summary>
    private static List<GraphPoint> Polyline(Plan plan)
    {
        var r = plan.Request;
        var runs = plan.Runs;
        var points = new List<GraphPoint>(runs.Count + 1) { r.Source };
        for (int i = 0; i + 1 < runs.Count; i++)
        {
            float x = runs[i].Vertical ? runs[i].Position : runs[i + 1].Position;
            float y = runs[i].Vertical ? runs[i + 1].Position : runs[i].Position;
            points.Add(new GraphPoint(x, y));
        }

        points.Add(r.Target);
        return SmoothStepEdgeRouter.Simplify(points);
    }

    /// <summary>
    /// Proper crossings between a vertical segment of one route and a horizontal segment of
    /// another: horizontals sorted by y, each vertical scanning the ones inside its y span.
    /// Touching at an endpoint is not a crossing, so a route's own corners never count.
    /// </summary>
    private static int CountCrossings(List<Route> routes)
    {
        var horizontals = new List<(float Y, float X1, float X2, int Route)>();
        var verticals = new List<(float X, float Y1, float Y2, int Route)>();
        for (int k = 0; k < routes.Count; k++)
        {
            if (routes[k].Occluded)
                continue;
            var p = routes[k].Points;
            for (int i = 1; i < p.Count; i++)
            {
                if (MathF.Abs(p[i].Y - p[i - 1].Y) < 0.001f)
                    horizontals.Add((p[i].Y, MathF.Min(p[i].X, p[i - 1].X), MathF.Max(p[i].X, p[i - 1].X), k));
                else if (MathF.Abs(p[i].X - p[i - 1].X) < 0.001f)
                    verticals.Add((p[i].X, MathF.Min(p[i].Y, p[i - 1].Y), MathF.Max(p[i].Y, p[i - 1].Y), k));
            }
        }

        horizontals.Sort((a, b) => a.Y.CompareTo(b.Y));
        var ys = horizontals.Select(h => h.Y).ToArray();
        int crossings = 0;
        foreach (var v in verticals)
        {
            int at = Array.BinarySearch(ys, v.Y1);
            if (at < 0)
                at = ~at;
            while (at < ys.Length && ys[at] <= v.Y1)
                at++;
            for (; at < horizontals.Count && horizontals[at].Y < v.Y2; at++)
            {
                var h = horizontals[at];
                if (h.Route != v.Route && v.X > h.X1 + 0.001f && v.X < h.X2 - 0.001f)
                    crossings++;
            }
        }

        return crossings;
    }
}
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: 7 passed. Then `dotnet build-server shutdown`.

If `AnObstructedEdgeIsSearchedRoundTheCard` reports a segment under a card: check the port cells (`PortCell` must return a horizontal cell right of card 0 and left of card 6) and that `HoldsCoordinate` is tested on the first and last interior cells with the port's own coordinate.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs
git commit -m "feat(nodegraph): corridor router fast path and search"
```

---

### Task 5: Lanes

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs` (`AssignLanes`)
- Test: `tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs`

**Interfaces:**
- Consumes: Task 3 `LaneSpacing.Assign`, Task 4 `Run`/`Plan`.
- Produces: `AssignLanes` places every run in a cell with `LaneSpacing.Assign` — free runs ordered by the route's across coordinates (a vertical run: source y, target y, id; a horizontal run: source x, target x, id), fixed port runs pinned, spacing `map.Margin`, corridor range the cell's cross range less a margin each side.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 2

- [ ] **Step 1: Add the failing tests**

Append to `CorridorRouterTests`:

```csharp
    private static float VerticalRunX(CorridorRouter.Route route)
    {
        var p = route.Points;
        for (int i = 1; i < p.Count; i++)
            if (MathF.Abs(p[i].X - p[i - 1].X) < 0.001f && MathF.Abs(p[i].Y - p[i - 1].Y) > 1f)
                return p[i].X;
        return float.NaN;
    }

    [Fact]
    public void AFanThroughOneGapGetsDistinctLanesOrderedBySourceRow()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        // Rows 0, 1, 2 of column 0 into rows 1, 0, 0 of column 1: three verticals in the gap.
        var requests = new[] { LeftToRight("e1", rects, 0, 4), LeftToRight("e2", rects, 1, 3), LeftToRight("e3", rects, 2, 3) };
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        var xs = result.Routes.Select(VerticalRunX).ToArray();
        Assert.All(xs, x => Assert.InRange(x, 106f + Margin, 194f - Margin));
        Assert.Equal(3, xs.Distinct().Count());
        Assert.True(xs[0] < xs[1] && xs[1] < xs[2]);
        foreach (var (route, request) in result.Routes.Zip(requests))
            AssertClear(map, route, request);
    }

    [Fact]
    public void ALoneRunKeepsThePlainCoordinate()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var route = Assert.Single(CorridorRouter.Compute(map, [LeftToRight("e", rects, 0, 4)], bundleFanIn: false).Routes);
        Assert.Equal(150f, VerticalRunX(route), 0.01f);
    }

    [Fact]
    public void ANarrowGapCompressesTheLanesAndKeepsThemDistinct()
    {
        // Column gap of 40: the grown rectangles leave 28, the lanes 16.
        var rects = new List<GraphRect>();
        for (int r = 0; r < 5; r++)
            rects.Add(Card(0f, r * 60f));
        rects.Add(Card(140f, 120f));
        var map = CorridorMap.Build(rects, Margin);
        var requests = Enumerable.Range(0, 5).Select(r => LeftToRight($"e{r}", rects, r, 5)).ToList();
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        var xs = result.Routes.Select(VerticalRunX).ToArray();
        Assert.Equal(5, xs.Distinct().Count());
        Assert.All(xs, x => Assert.InRange(x, 106f, 134f));
        Assert.Equal(0, result.Metrics.Occluded);
    }

    [Fact]
    public void ASearchedRunSharesTheGapWithFastPathRuns()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var requests = new[] { LeftToRight("a", rects, 0, 6), LeftToRight("b", rects, 1, 4), LeftToRight("c", rects, 2, 5) };
        var result = CorridorRouter.Compute(map, requests, bundleFanIn: false);
        foreach (var (route, request) in result.Routes.Zip(requests))
            AssertClear(map, route, request);
        var verticals = result.Routes
            .SelectMany(r => r.Points.Zip(r.Points.Skip(1)))
            .Where(s => MathF.Abs(s.First.X - s.Second.X) < 0.001f)
            .Select(s => (X: s.First.X, Y1: MathF.Min(s.First.Y, s.Second.Y), Y2: MathF.Max(s.First.Y, s.Second.Y)))
            .ToList();
        // No two vertical runs share an x while overlapping in y.
        for (int i = 0; i < verticals.Count; i++)
            for (int j = i + 1; j < verticals.Count; j++)
                Assert.False(MathF.Abs(verticals[i].X - verticals[j].X) < 0.001f && verticals[i].Y1 < verticals[j].Y2 && verticals[j].Y1 < verticals[i].Y2);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: `AFanThroughOneGap…` and `ANarrowGap…` fail (all three verticals sit at the same x); the rest pass.

- [ ] **Step 3: Replace `AssignLanes`**

```csharp
    /// <summary>
    /// Per cell: every run through it, fixed port runs pinned, free runs in across order — the
    /// route's source coordinate across the run, then its target's, then the id — spread over the
    /// cell's cross range less a margin each side and kept a margin apart.
    /// </summary>
    private static void AssignLanes(CorridorMap map, List<Plan> plans)
    {
        var byCell = new Dictionary<int, List<(Plan Plan, Run Run)>>();
        var cellsInOrder = new List<int>();
        foreach (var plan in plans)
        {
            foreach (var run in plan.Runs)
            {
                if (run.Fixed is { } at)
                    run.Position = at;
                if (run.Cell < 0)
                    continue;
                if (!byCell.TryGetValue(run.Cell, out var list))
                {
                    byCell[run.Cell] = list = [];
                    cellsInOrder.Add(run.Cell);
                }

                list.Add((plan, run));
            }
        }

        foreach (int cell in cellsInOrder)
        {
            var members = byCell[cell];
            bool vertical = map.Cells[cell].Vertical;
            var rect = map.Cells[cell].Rect;
            float lo = (vertical ? rect.X : rect.Y) + map.Margin;
            float hi = (vertical ? rect.Right : rect.Bottom) - map.Margin;

            float Across(GraphPoint p) => vertical ? p.Y : p.X;
            var ordered = members
                .OrderBy(m => m.Run.Fixed is null ? 1 : 0)
                .ThenBy(m => Across(m.Plan.Request.Source))
                .ThenBy(m => Across(m.Plan.Request.Target))
                .ThenBy(m => m.Plan.Request.EdgeId, StringComparer.Ordinal)
                .ToList();
            var lanes = ordered
                .Select(m => m.Run.Fixed is { } at
                    ? new LaneSpacing.Lane(at, null, at, at)
                    : new LaneSpacing.Lane(null, m.Run.Preferred, m.Run.UsableLo, m.Run.UsableHi))
                .ToList();
            var positions = LaneSpacing.Assign(lanes, lo, hi, map.Margin);
            for (int i = 0; i < ordered.Count; i++)
                if (ordered[i].Run.Fixed is null)
                    ordered[i].Run.Position = positions[i];
        }
    }
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: 11 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs
git commit -m "feat(nodegraph): lanes per corridor cell"
```

---

### Task 6: Fan-in bundling

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs` (`Bundle`)
- Test: `tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs`

**Interfaces:**
- Consumes: Task 5.
- Produces: `Bundle(List<Plan>)` — routes sharing `(TargetObstacle, TargetSide, last interior cell)` collapse that run to the group's median lane where their usable ranges allow.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Add the failing tests**

```csharp
    [Fact]
    public void BundlingMergesTheLastRunOfAFanInAndLeavesOtherEdgesAlone()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var fan = new[] { LeftToRight("e1", rects, 0, 4), LeftToRight("e2", rects, 1, 4), LeftToRight("e3", rects, 2, 4), LeftToRight("e4", rects, 0, 3) };
        var apart = CorridorRouter.Compute(map, fan, bundleFanIn: false);
        var bundled = CorridorRouter.Compute(map, fan, bundleFanIn: true);

        var apartXs = apart.Routes.Take(3).Select(VerticalRunX).ToArray();
        Assert.Equal(3, apartXs.Distinct().Count());

        var trunkXs = bundled.Routes.Take(3).Select(VerticalRunX).ToArray();
        Assert.Single(trunkXs.Distinct());
        Assert.Equal(apartXs.OrderBy(x => x).ElementAt(1), trunkXs[0], 0.01f);

        // e4 goes to a different card: untouched.
        Assert.Equal(VerticalRunX(apart.Routes[3]), VerticalRunX(bundled.Routes[3]), 0.01f);
        foreach (var (route, request) in bundled.Routes.Zip(fan))
            AssertClear(map, route, request);
    }

    [Fact]
    public void AGroupOfOneIsNotBundled()
    {
        var rects = Grid();
        var map = CorridorMap.Build(rects, Margin);
        var single = LeftToRight("e", rects, 0, 4);
        var apart = Assert.Single(CorridorRouter.Compute(map, [single], bundleFanIn: false).Routes);
        var bundled = Assert.Single(CorridorRouter.Compute(map, [single], bundleFanIn: true).Routes);
        Assert.Equal(apart.Points, bundled.Points);
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: `BundlingMerges…` fails (three distinct trunks).

- [ ] **Step 3: Replace `Bundle`**

```csharp
    /// <summary>
    /// Fan-in trunks: routes into the same obstacle side whose last interior run lies in the same
    /// cell share one lane there — the group's median — so the lines arrive as one and diverge
    /// only where their sources differ. A member whose usable range does not reach the median
    /// keeps its own lane rather than enter a card.
    /// </summary>
    private static void Bundle(List<Plan> plans)
    {
        var groups = new Dictionary<(int Obstacle, HandleSide Side, int Cell), List<Run>>();
        var keys = new List<(int Obstacle, HandleSide Side, int Cell)>();
        foreach (var plan in plans)
        {
            if (plan.Occluded || plan.Runs.Count < 3)
                continue;
            var last = plan.Runs[^2];
            var key = (plan.Request.TargetObstacle, plan.Request.TargetSide, last.Cell);
            if (!groups.TryGetValue(key, out var members))
            {
                groups[key] = members = [];
                keys.Add(key);
            }

            members.Add(last);
        }

        foreach (var key in keys)
        {
            var members = groups[key];
            if (members.Count < 2)
                continue;
            var sorted = members.Select(r => r.Position).OrderBy(p => p).ToList();
            float trunk = sorted[sorted.Count / 2];
            foreach (var run in members)
                if (trunk >= run.UsableLo && trunk <= run.UsableHi)
                    run.Position = trunk;
        }
    }
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~CorridorRouterTests"`
Expected: 13 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/CorridorRouter.cs tests/Darkraise.Tests/Win32UI/CorridorRouterTests.cs
git commit -m "feat(nodegraph): fan-in trunk bundling"
```

---
### Task 7: `NodeGraph.RouteAroundObstacles` — build, cache, paint

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs` (`StepChannelFor`, `PathFor`, `InvalidateEdgeGeometry`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`

**Interfaces:**
- Consumes: Tasks 4–6 (`CorridorMap.Build`, `CorridorRouter.Route`, `EdgeRoutingMetrics`), `SmoothStepEdgeRouter.Emit`.
- Produces: `public bool RouteAroundObstacles`, `public bool BundleFanIn`, `public EdgeRoutingMetrics? LastRoutingMetrics`, `public void EnsureEdgesRouted()`, `internal const float CorridorMargin = 6f`, `internal int CorridorBuildCountForTests`; private `bool RouterEligible(GraphEdge)`, `bool GeometryGestureActive`, `bool MovingInGesture(string nodeId)`, `IReadOnlyList<GraphPoint>? CorridorRouteFor(GraphEdge)`, `void BuildCorridorRoutes()`, `void InvalidateEdgeGeometryAround(GraphNode)` (Task 8 wires the last one in).

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCorridorRoutingTests
{
    public NodeGraphCorridorRoutingTests() => ThemeManager.Initialize();

    internal static NodeGraph Graph(bool route = true)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            RouteAroundObstacles = route,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    internal static GraphNode Node(string id, float x, float y) => new() { Id = id, X = x, Y = y, Width = 100f, Height = 40f };

    internal static GraphEdge Edge(string id, string from, string to) =>
        new() { Id = id, SourceId = from, TargetId = to, Routing = GraphEdgeRouting.SmoothStep };

    /// <summary>a → c in a row with b between them.</summary>
    internal static NodeGraph Row(bool route = true)
    {
        var graph = Graph(route);
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 200f, 0f));
        graph.Nodes.Add(Node("c", 400f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        return graph;
    }

    internal static bool RunsUnder(NodeGraph graph, string edgeId, string nodeId)
    {
        var node = graph.Nodes[nodeId]!;
        var line = graph.PolylineFor(graph.Edges[edgeId]!);
        for (int i = 1; i < line.Count; i++)
        {
            var mid = new GraphPoint((line[i - 1].X + line[i].X) / 2f, (line[i - 1].Y + line[i].Y) / 2f);
            foreach (var p in new[] { line[i - 1], line[i], mid })
                if (p.X > node.X && p.X < node.X + node.EffectiveWidth && p.Y > node.Y && p.Y < node.Y + node.EffectiveHeight)
                    return true;
        }

        return false;
    }

    internal static float VerticalRunX(NodeGraph graph, string edgeId)
    {
        var line = graph.PolylineFor(graph.Edges[edgeId]!);
        for (int i = 1; i < line.Count; i++)
            if (MathF.Abs(line[i].X - line[i - 1].X) < 0.01f && MathF.Abs(line[i].Y - line[i - 1].Y) > 1f)
                return line[i].X;
        return float.NaN;
    }

    [Fact]
    public void OffByDefault_ThePlainPathRunsUnderTheCardBetween()
    {
        var graph = Row(route: false);
        Assert.True(RunsUnder(graph, "e", "b"));
        Assert.Null(graph.LastRoutingMetrics);
        graph.EnsureEdgesRouted();
        Assert.Null(graph.LastRoutingMetrics);
    }

    [Fact]
    public void RoutesRoundTheCardThePlainPathWouldCross()
    {
        var graph = Row();
        Assert.False(RunsUnder(graph, "e", "b"));
        var metrics = graph.LastRoutingMetrics;
        Assert.NotNull(metrics);
        Assert.Equal(1, metrics.Routed);
        Assert.Equal(1, metrics.Searched);
        Assert.Equal(0, metrics.Occluded);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
    }

    [Fact]
    public void AnUnobstructedEdgeAloneKeepsItsPath()
    {
        var plain = Graph(route: false);
        plain.Nodes.Add(Node("a", 0f, 0f));
        plain.Nodes.Add(Node("b", 200f, 100f));
        plain.Edges.Add(Edge("e", "a", "b"));
        var routed = Graph();
        routed.Nodes.Add(Node("a", 0f, 0f));
        routed.Nodes.Add(Node("b", 200f, 100f));
        routed.Edges.Add(Edge("e", "a", "b"));
        Assert.Equal(plain.PolylineFor(plain.Edges["e"]!), routed.PolylineFor(routed.Edges["e"]!));
        Assert.Equal(0, routed.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void AWalledInEdgeKeepsThePlainPathAndIsCounted()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 104f, 0f));
        graph.Nodes.Add(Node("c", 300f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        graph.EnsureEdgesRouted();
        Assert.Equal(1, graph.LastRoutingMetrics!.Occluded);
        var plain = Graph(route: false);
        plain.Nodes.Add(Node("a", 0f, 0f));
        plain.Nodes.Add(Node("b", 104f, 0f));
        plain.Nodes.Add(Node("c", 300f, 0f));
        plain.Edges.Add(Edge("e", "a", "c"));
        Assert.Equal(plain.PolylineFor(plain.Edges["e"]!), graph.PolylineFor(graph.Edges["e"]!));
    }

    [Fact]
    public void AHiddenNodeIsNotAnObstacle()
    {
        var graph = Row();
        graph.Nodes["b"]!.Visible = false;
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void WaypointBezierAndSelfLoopEdgesAreNotRouted()
    {
        var graph = Row();
        graph.Edges["e"]!.Waypoints.Add(new GraphPoint(250f, 100f));
        graph.Edges.Add(Edge("loop", "a", "a"));
        graph.Edges.Add(new GraphEdge { Id = "bez", SourceId = "a", TargetId = "c", Routing = GraphEdgeRouting.Bezier });
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Routed);
    }

    [Fact]
    public void ParallelEdgesGetDistinctLanes()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 200f, 100f));
        graph.Edges.Add(Edge("e1", "a", "b"));
        graph.Edges.Add(Edge("e2", "a", "b"));
        float x1 = VerticalRunX(graph, "e1"), x2 = VerticalRunX(graph, "e2");
        Assert.False(float.IsNaN(x1) || float.IsNaN(x2));
        Assert.NotEqual(x1, x2);
    }

    [Fact]
    public void TheRouterWinsOverSpreadStepEdges()
    {
        var graph = Graph();
        graph.SpreadStepEdges = true;
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        graph.Nodes.Add(Node("t", 200f, 100f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        var xs = new[] { VerticalRunX(graph, "e1"), VerticalRunX(graph, "e2"), VerticalRunX(graph, "e3") };
        Assert.Equal(3, xs.Distinct().Count());
        Assert.True(xs[0] < xs[1] && xs[1] < xs[2]);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        Assert.Equal(3, graph.LastRoutingMetrics!.Routed);
    }

    [Fact]
    public void BundleFanIn_MergesTheLastRun()
    {
        var graph = Graph();
        graph.BundleFanIn = true;
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        graph.Nodes.Add(Node("t", 200f, 100f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        Assert.Equal(VerticalRunX(graph, "e1"), VerticalRunX(graph, "e3"), 0.01f);
    }

    [Fact]
    public void StepEdgesRouteWithSquareCorners()
    {
        var graph = Row();
        graph.Edges["e"]!.Routing = GraphEdgeRouting.Step;
        var path = graph.PathForTests("e");
        Assert.DoesNotContain(path.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void SameGeometryRoutesIdenticallyWhateverTheInsertionOrder()
    {
        var forward = Graph();
        var reversed = Graph();
        foreach (var g in new[] { forward, reversed })
        {
            g.Nodes.Add(Node("a", 0f, 0f));
            g.Nodes.Add(Node("b", 0f, 100f));
            g.Nodes.Add(Node("m", 200f, 50f));
            g.Nodes.Add(Node("t", 400f, 100f));
        }

        forward.Edges.Add(Edge("e1", "a", "t"));
        forward.Edges.Add(Edge("e2", "b", "t"));
        reversed.Edges.Add(Edge("e2", "b", "t"));
        reversed.Edges.Add(Edge("e1", "a", "t"));
        foreach (var id in new[] { "e1", "e2" })
            Assert.Equal(forward.PolylineFor(forward.Edges[id]!), reversed.PolylineFor(reversed.Edges[id]!));
    }
}
```

`PathForTests` is a one-line internal hook added in this task: `internal EdgePath? PathForTests(string edgeId) => PathFor(Edges[edgeId]!);` in `NodeGraph.CorridorRouting.cs`.

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphCorridorRoutingTests"`
Expected: build error — `RouteAroundObstacles` does not exist.

- [ ] **Step 3: Write `NodeGraph.CorridorRouting.cs`**

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("routing geometry: how far a routed edge keeps from a card and from another lane, in graph units")]
    internal const float CorridorMargin = 6f;

    private bool _routeAroundObstacles;

    /// <summary>
    /// Route every step edge round the cards instead of through them. The route is computed from
    /// the live node rectangles on the first paint after any geometry change and cached until the
    /// next one; during a node drag or resize the moved node's edges take the plain path and the
    /// rest keep theirs. An edge with waypoints, a custom router, a non-step routing or a hidden
    /// endpoint, and a self-loop, are left alone. When both this and <see cref="SpreadStepEdges"/>
    /// are on, the router places the channels. Off by default.
    /// </summary>
    public bool RouteAroundObstacles
    {
        get => _routeAroundObstacles;
        set
        {
            if (_routeAroundObstacles == value)
                return;
            _routeAroundObstacles = value;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    private bool _bundleFanIn;

    /// <summary>
    /// With <see cref="RouteAroundObstacles"/>: edges arriving at one side of a node through the
    /// same corridor share one trunk there and diverge only where their sources differ. Each edge
    /// keeps its own path for hit-testing and selection.
    /// </summary>
    public bool BundleFanIn
    {
        get => _bundleFanIn;
        set
        {
            if (_bundleFanIn == value)
                return;
            _bundleFanIn = value;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    /// <summary>The last router build's numbers; null until the router has run, and again after any change that drops the routes.</summary>
    public EdgeRoutingMetrics? LastRoutingMetrics { get; private set; }

    internal int CorridorBuildCountForTests { get; private set; }

    internal EdgePath? PathForTests(string edgeId) => PathFor(Edges[edgeId]!);

    private Dictionary<string, IReadOnlyList<GraphPoint>>? _corridorRoutes;

    /// <summary>Build the routes now rather than on the next paint, so <see cref="LastRoutingMetrics"/> can be read after a layout. Nothing happens with the router off.</summary>
    public void EnsureEdgesRouted()
    {
        if (!RouteAroundObstacles)
            return;
        if (_corridorRoutes is null)
            BuildCorridorRoutes();
    }

    private bool RouterEligible(GraphEdge edge) =>
        edge.Routing is GraphEdgeRouting.Step or GraphEdgeRouting.SmoothStep
        && edge.CustomRouter is null
        && edge.Waypoints.Count == 0
        && !string.Equals(edge.SourceId, edge.TargetId, StringComparison.Ordinal)
        && EdgeEndpointsVisible(edge);

    /// <summary>A node drag or a resize is in flight.</summary>
    private bool GeometryGestureActive => _draggingNodes.Count > 0 || _resizeNode is not null;

    /// <summary>Whether the node, or an ancestor it rides on, is the one being dragged or resized.</summary>
    private bool MovingInGesture(string nodeId)
    {
        if (!GeometryGestureActive)
            return false;
        var node = Nodes[nodeId];
        int guard = 0;
        while (node is not null && guard++ < 64)
        {
            if (_draggingNodes.Contains(node) || ReferenceEquals(_resizeNode, node))
                return true;
            node = ParentOf(node);
        }

        return false;
    }

    /// <summary>The routed polyline for an edge, or null when the edge routes the plain way: router off, ineligible, moving in a gesture, or walled in.</summary>
    private IReadOnlyList<GraphPoint>? CorridorRouteFor(GraphEdge edge)
    {
        if (!RouteAroundObstacles || !RouterEligible(edge))
            return null;
        if (MovingInGesture(edge.SourceId) || MovingInGesture(edge.TargetId))
            return null;
        if (_corridorRoutes is null)
            BuildCorridorRoutes();
        return _corridorRoutes!.GetValueOrDefault(edge.Id);
    }

    private void BuildCorridorRoutes()
    {
        var clock = Stopwatch.StartNew();
        var obstacles = new List<GraphRect>(Nodes.Count);
        var obstacleOf = new Dictionary<string, int>(Nodes.Count);
        foreach (var node in Nodes)
        {
            if (!node.Visible)
                continue;
            obstacleOf[node.Id] = obstacles.Count;
            obstacles.Add(new GraphRect(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight));
        }

        var map = CorridorMap.Build(obstacles, CorridorMargin);
        var requests = new List<CorridorRouter.Request>(Edges.Count);
        foreach (var edge in Edges)
        {
            if (!RouterEligible(edge))
                continue;
            if (EndpointFor(edge, atEnd: false) is not { } source || EndpointFor(edge, atEnd: true) is not { } target)
                continue;
            requests.Add(new CorridorRouter.Request(edge.Id, source.Point, source.Side, obstacleOf[edge.SourceId], target.Point, target.Side, obstacleOf[edge.TargetId]));
        }

        var result = CorridorRouter.Compute(map, requests, BundleFanIn);
        var routes = new Dictionary<string, IReadOnlyList<GraphPoint>>(result.Routes.Count);
        foreach (var route in result.Routes)
            if (!route.Occluded)
                routes[route.EdgeId] = route.Points;
        _corridorRoutes = routes;
        LastRoutingMetrics = result.Metrics with { ElapsedMs = clock.ElapsedMilliseconds };
        CorridorBuildCountForTests++;
    }

    /// <summary>
    /// A node's geometry changed. With the router on and no gesture in flight that is a whole
    /// rebuild — the lanes of edges that did not move change too; during a gesture only the node's
    /// own edges are evicted, and they route the plain way until the drop rebuilds everything.
    /// </summary>
    private void InvalidateEdgeGeometryAround(GraphNode node)
    {
        if (RouteAroundObstacles && !GeometryGestureActive)
        {
            InvalidateEdgeGeometry();
            return;
        }

        InvalidateEdgeGeometryFor(node);
    }
}
```

- [ ] **Step 4: Wire `PathFor`, `StepChannelFor` and `InvalidateEdgeGeometry`**

In `NodeGraph.EdgeRendering.cs`:

`StepChannelFor` — after `if (!SpreadStepEdges) return null;` add:

```csharp
        if (RouteAroundObstacles && RouterEligible(edge))
            return null;
```

`PathFor` — after the `if (sourceEnd is null || targetEnd is null) return null;` guard and before `var context = new EdgeRouteContext(` add:

```csharp
        if (CorridorRouteFor(edge) is { } routed)
        {
            var routedPath = SmoothStepEdgeRouter.Emit(new List<GraphPoint>(routed), edge.Routing == GraphEdgeRouting.Step ? 0f : edge.CornerRadius);
            _edgePaths[edge.Id] = routedPath;
            _edgePolylines[edge.Id] = Flatten(routedPath);
            EdgeGeometryRebuildCountForTests++;
            return routedPath;
        }
```

`InvalidateEdgeGeometry` — after `_stepChannelGroups = null;` add:

```csharp
        _corridorRoutes = null;
        LastRoutingMetrics = null;
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphCorridorRoutingTests|FullyQualifiedName~NodeGraphStepChannelTests"`
Expected: 11 + 6 passed. Then `dotnet build-server shutdown`.

`ParallelEdgesGetDistinctLanes` depends on `EndpointFor` giving both edges the same handles: it does — a null handle id resolves to the first source/target handle — so the two requests differ only by id, and the lane order's id tiebreak separates them.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs
git commit -m "feat(nodegraph): route step edges round obstacles"
```

---

### Task 8: Invalidation at every geometry hook

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs` (`OnNodeMoved`, `OnNodeVisibilityChanged`, `OnNodeHandlesChanged`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (`RemeasureContent`, `OnNodeAdded`, `OnNodeRemoved`, `RaiseEdgeAdded`, `RaiseEdgeRemoved`, `OnEdgeChanged`, `OnNodeShapeChanged`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs` (`EndNodeDrag`, `CancelNodeDrag`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs` (`EndResize`, `CancelResize`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorInvalidationTests.cs`

**Interfaces:**
- Consumes: Task 7's `InvalidateEdgeGeometryAround`, `RouteAroundObstacles`, `CorridorBuildCountForTests`.
- Produces: the invalidation contract of spec §4.3.

**Implementer:** dcc-superpower-companions:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/NodeGraphCorridorInvalidationTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using static NodeGraphCorridorRoutingTests;

[Collection("ThemeManager")]
public class NodeGraphCorridorInvalidationTests
{
    public NodeGraphCorridorInvalidationTests() => ThemeManager.Initialize();

    /// <summary>Force the lazy build and return how many builds have run.</summary>
    private static int Builds(NodeGraph graph)
    {
        foreach (var edge in graph.Edges)
            graph.PolylineFor(edge);
        return graph.CorridorBuildCountForTests;
    }

    [Fact]
    public void DuringADragTheMovedNodesEdgesTakeThePlainPathAndTheDropRebuilds()
    {
        var graph = Row();
        Assert.Equal(1, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));

        // Drag a down by 40: the node host sits at (0, 0) in screen space at zoom 1, and 40 is
        // well past the drag threshold.
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.Equal(40f, graph.Nodes["a"]!.Y);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        Assert.True(RunsUnder(graph, "e", "b"), "mid-drag the moved edge should take the plain path");
        Assert.Equal(1, graph.CorridorBuildCountForTests);

        graph.OnMouseUp(MouseButton.Left, 50, 60);
        Assert.Null(graph.LastRoutingMetrics);
        Assert.Equal(2, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void AnUnmovedEdgeChangesLaneAfterTheDrop()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        graph.Nodes.Add(Node("t", 200f, 100f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        float before = VerticalRunX(graph, "e3");

        // Moving c above a makes its edge the first lane; e1 and e2 shift over.
        graph.BeginNodeDragForTests(graph.Nodes["c"]!, 50, 220);
        graph.OnMouseMove(50, -80);
        graph.OnMouseUp(MouseButton.Left, 50, -80);
        Assert.Equal(-100f, graph.Nodes["c"]!.Y);

        Assert.True(VerticalRunX(graph, "e3") < before);
        Assert.True(VerticalRunX(graph, "e3") < VerticalRunX(graph, "e1"));
        Assert.True(VerticalRunX(graph, "e1") < VerticalRunX(graph, "e2"));
    }

    [Fact]
    public void ACancelledDragRestoresTheRoutedPaths()
    {
        var graph = Row();
        Builds(graph);
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 50, 20);
        graph.OnMouseMove(50, 60);
        Assert.True(RunsUnder(graph, "e", "b"));
        graph.CancelDragForTests();
        Assert.Equal(2, Builds(graph));
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void AMoveOutsideAGestureRebuildsEverything()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes["b"]!.SetPosition(200f, 200f);
        Assert.Null(graph.LastRoutingMetrics);
        Assert.Equal(2, Builds(graph));
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void AResizeOutsideAGestureRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes["b"]!.Width = 60f;
        Assert.Equal(2, Builds(graph));
    }

    [Fact]
    public void AddingRemovingOrHidingANodeRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Nodes.Add(Node("d", 200f, 100f));
        Assert.Equal(2, Builds(graph));
        graph.Nodes["d"]!.Visible = false;
        Assert.Equal(3, Builds(graph));
        graph.Nodes.Remove(graph.Nodes["d"]!);
        Assert.Equal(4, Builds(graph));
    }

    [Fact]
    public void AddingRemovingOrReroutingAnEdgeRebuilds()
    {
        var graph = Row();
        Builds(graph);
        graph.Edges.Add(Edge("f", "b", "c"));
        Assert.Equal(2, Builds(graph));
        graph.Edges["f"]!.Routing = GraphEdgeRouting.Bezier;
        Assert.Equal(3, Builds(graph));
        graph.Edges.Remove(graph.Edges["f"]!);
        Assert.Equal(4, Builds(graph));
    }

    [Fact]
    public void TogglingTheRouterOffAndOnRebuildsOnce()
    {
        var graph = Row();
        Builds(graph);
        graph.RouteAroundObstacles = false;
        Assert.True(RunsUnder(graph, "e", "b"));
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        graph.RouteAroundObstacles = true;
        Assert.Equal(2, Builds(graph));
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphCorridorInvalidationTests"`
Expected: `DuringADrag…` fails (the drop does not rebuild: build count stays 1), `AMoveOutsideAGesture…` fails (metrics not null), most others fail on the build count.

- [ ] **Step 3: Route every geometry hook through the rule**

`NodeGraph.Viewport.cs`:

```csharp
    internal void OnNodeMoved(GraphNode node)
    {
        NodeMovedCountForTests++;
        SyncNodeHostBounds(node);
        InvalidateEdgeGeometryAround(node);

        // After the eviction, never before: a moved node also moves the label anchors of its
        // incident edges, so an edge toolbar must re-anchor against the re-routed path.
        ReanchorToolbars();
        Invalidate();
    }

    /// <summary>
    /// Visibility flips the host and the incident edges' painted/hit-testable state. The cached
    /// edge geometry is untouched — the endpoints have not moved — unless the router is on, where
    /// a hidden card stops being an obstacle.
    /// </summary>
    internal void OnNodeVisibilityChanged(GraphNode node)
    {
        SyncNodeHostBounds(node);
        if (RouteAroundObstacles)
            InvalidateEdgeGeometry();
        Invalidate();
    }

    internal void OnNodeHandlesChanged(GraphNode node)
    {
        InvalidateEdgeGeometryAround(node);
        Invalidate();
    }
```

`NodeGraph.cs`:

- `RemeasureContent`: replace `InvalidateEdgeGeometryFor(node);` with `InvalidateEdgeGeometryAround(node);`.
- `OnNodeShapeChanged`: replace `InvalidateEdgeGeometryFor(node);` with `InvalidateEdgeGeometryAround(node);`.
- `OnNodeAdded`: before `TryFitViewOnLoad();` add

```csharp
        // A new card is a new obstacle for every routed edge.
        if (RouteAroundObstacles)
            InvalidateEdgeGeometry();
```

- `OnNodeRemoved`: inside the `try`, after the edge-removal loop, add

```csharp
            if (RouteAroundObstacles)
                InvalidateEdgeGeometry();
```

- `RaiseEdgeAdded` and `RaiseEdgeRemoved`: change `if (SpreadStepEdges)` to `if (SpreadStepEdges || RouteAroundObstacles)`.
- `OnEdgeChanged`: after `InvalidateStepChannelGroupOf(edge.Id);` add

```csharp
        if (RouteAroundObstacles)
            InvalidateEdgeGeometry();
```

`NodeGraph.NodeDrag.cs` — `EndNodeDrag`: after the `moved` loop and before `if (moved) NodeDragCompleted?.Invoke(...)` add

```csharp
        // The drop is where the router runs: every lane may change, not only the moved node's.
        if (moved && RouteAroundObstacles)
            InvalidateEdgeGeometry();
```

`CancelNodeDrag`: after `_dragPrimary = null;` add

```csharp
        // The moved edges took the plain path while the drag was live; they route again now.
        if (RouteAroundObstacles)
            InvalidateEdgeGeometry();
```

`NodeGraph.Resize.cs` — `EndResize`: replace the early `return` block with

```csharp
        float toWidth = node.EffectiveWidth;
        float toHeight = node.EffectiveHeight;
        bool changed = toWidth != _resizeOrigWidth || toHeight != _resizeOrigHeight || node.X != _resizeOrigX || node.Y != _resizeOrigY;
        if (changed && RouteAroundObstacles)
            InvalidateEdgeGeometry();
        if (!changed)
            return;
```

`CancelResize`: after the position and size are restored (the last statement that writes `node.Height`), add

```csharp
        if (RouteAroundObstacles)
            InvalidateEdgeGeometry();
```

- [ ] **Step 4: Run the tests, then the whole NodeGraph family**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphCorridorInvalidationTests"`
Expected: 8 passed.

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraph"`
Expected: every NodeGraph test passes — with the router off nothing changed in behaviour (`InvalidateEdgeGeometryAround` reduces to `InvalidateEdgeGeometryFor`). Then `dotnet build-server shutdown`.

If `DuringADrag…` fails at the mid-drag assertion with a rebuild count of 2: `OnMouseMove` reached `OnNodeMoved` before `_draggingNodes` was filled — check that `BeginNodeDrag` populates `_draggingNodes` before the first `SetPosition`, which it does today (`_draggingNodes.AddRange` at line 96); if the assertion `RunsUnder` is false mid-drag, `MovingInGesture` did not see the node — confirm `_draggingNodes.Contains(node)` compares the same instance the test dragged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Resize.cs tests/Darkraise.Tests/Win32UI/NodeGraphCorridorInvalidationTests.cs
git commit -m "feat(nodegraph): rebuild routes on drop and every geometry change"
```

---

### Task 9: Router timing gate

**Files:**
- Create: `tests/Darkraise.Tests/Win32UI/NodeGraphRoutingTimingTests.cs`

**Interfaces:**
- Consumes: Task 7.
- Produces: the spec §4.4 gate: 1,250 nodes / 1,200 local step edges, best of three builds including geometry, logged, asserted under 300 ms (3× the 100 ms budget) on a grid and on the same grid jittered by ±3 units.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the test**

```csharp
namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit.Abstractions;

/// <summary>Shares the non-parallel timing collection with the layout gate: wall-clock is the
/// assertion, and a class sharing the CPU with the suite measures the suite.</summary>
[Collection("LayoutTiming")]
public class NodeGraphRoutingTimingTests(ITestOutputHelper output)
{
    private const int Columns = 25;

    private const int Rows = 50;

    private const int EdgeCount = 1200;

    /// <summary>A 25 × 50 grid of cards, 150 × 80 apart, with local step edges — a script's links
    /// rarely span more than a dozen ranks. <paramref name="jitter"/> shifts every card by up to
    /// that many units so the corridor merge has to work for its cells.</summary>
    private static NodeGraph Build(float jitter)
    {
        ThemeManager.Initialize();
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            RouteAroundObstacles = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        int n = Columns * Rows;
        for (int i = 0; i < n; i++)
        {
            float dx = jitter == 0f ? 0f : (((i * 7) % 7) - 3f) * (jitter / 3f);
            float dy = jitter == 0f ? 0f : (((i * 11) % 7) - 3f) * (jitter / 3f);
            graph.Nodes.Add(new GraphNode
            {
                Id = $"n{i}",
                X = ((i % Columns) * 150f) + dx,
                Y = ((i / Columns) * 80f) + dy,
                Width = 100f,
                Height = 40f,
            });
        }

        for (int i = 0; i < EdgeCount; i++)
        {
            int source = (i * 7919) % n;
            int target = Math.Min(n - 1, source + 1 + ((i * 31) % 12));
            if (target == source)
                target = (source + 1) % n;
            graph.Edges.Add(new GraphEdge { Id = $"e{i}", SourceId = $"n{source}", TargetId = $"n{target}", Routing = GraphEdgeRouting.SmoothStep });
        }

        return graph;
    }

    private long BestOfThree(NodeGraph graph, string label)
    {
        long best = long.MaxValue;
        EdgeRoutingMetrics metrics = null!;
        for (int run = 0; run < 3; run++)
        {
            graph.InvalidateEdgeGeometryForTests();
            var clock = Stopwatch.StartNew();
            graph.EnsureEdgesRouted();
            foreach (var edge in graph.Edges)
                graph.PolylineFor(edge);
            clock.Stop();
            best = Math.Min(best, clock.ElapsedMilliseconds);
            metrics = graph.LastRoutingMetrics!;
        }

        output.WriteLine($"{label}: best of 3 = {best} ms (routing {metrics.ElapsedMs} ms), routed={metrics.Routed} searched={metrics.Searched} occluded={metrics.Occluded} crossings={metrics.Crossings} bends={metrics.Bends}");
        Assert.Equal(EdgeCount, metrics.Routed);
        Assert.Equal(0, metrics.Occluded);
        return best;
    }

    [Fact]
    public void LargeGraphRoutesWithinBudget()
    {
        var grid = Build(0f);
        grid.EnsureEdgesRouted();   // warm-up: JIT
        long onGrid = BestOfThree(grid, "1,250 cards / 1,200 edges, aligned");
        var jittered = Build(3f);
        long onJitter = BestOfThree(jittered, "1,250 cards / 1,200 edges, jittered ±3");

        // Spec §4.4 budgets 100 ms in Debug including geometry; the gate trips at three times that.
        Assert.True(onGrid < 300, $"aligned took {onGrid} ms");
        Assert.True(onJitter < 300, $"jittered took {onJitter} ms");
    }
}
```

- [ ] **Step 2: Run it**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~NodeGraphRoutingTimingTests" --logger "console;verbosity=detailed"`
Expected: 1 passed, with both timing lines in the output. Record both numbers in the ledger.

If it fails on time, profile before changing the gate: the usual culprits are `RectGrid` bins too coarse (the constructor's `side` clamp), `Sweep`'s `active.RemoveAll` on every strip (replace with an index over rectangles sorted by `Right`), or the fast path calling `CellOfRun` with a query box the size of the run (bound it to a thin strip round the run's own coordinate). Only when those are exhausted may the gate move, and then the ledger says by how much and why.

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Win32UI/NodeGraphRoutingTimingTests.cs
git commit -m "test(nodegraph): router timing gate on a grid and a jittered grid"
```

---
### Task 10: `LayoutEdgeStyle`, channel gaps in Tree, counter modes

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/LayoutEdgeStyle.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayoutOptions.cs`, `TreeLayoutOptions.cs`, `HierarchicalCoordinates.cs:43-45`, `TreeLayout.cs` (`PlaceLayered`, `PlaceCompact`, the `Count` call), `HierarchicalLayout.cs` (the `Count` call), `LayoutMetricsCounter.cs` (`Count` signature and the path choice)
- Test: `tests/Darkraise.Tests/Win32UI/Layout/EdgeStyleTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `public enum LayoutEdgeStyle { Orthogonal, Straight, Curved }`; `EdgeStyle` (default `Orthogonal`) on `HierarchicalLayoutOptions` and `TreeLayoutOptions`; `EdgeSpacing` (default 8f) on `TreeLayoutOptions`; `LayoutMetricsCounter.Count(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, int repaired, bool leftToRight = true, LayoutEdgeStyle style = LayoutEdgeStyle.Orthogonal)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/EdgeStyleTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class EdgeStyleTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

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
    public void OrthogonalTreeWidensTheGapForArrivingEdges()
    {
        // Six children: (6 + 1) × 8 = 56 beats the 40 layer spacing.
        var result = new TreeLayout().Compute(Fan(6));
        Assert.Equal(96f, result.Positions["c0"].X);
        var straight = new TreeLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
        // Three children: 32 does not.
        Assert.Equal(80f, new TreeLayout().Compute(Fan(3)).Positions["c0"].X);
    }

    [Fact]
    public void CompactTreeWidensTheGapToo()
    {
        var wide = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(6));
        Assert.Equal(96f, wide.Positions["c0"].X);
        var straight = new TreeLayout { Options = new() { Placer = TreePlacer.Compact, EdgeStyle = LayoutEdgeStyle.Curved } }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
    }

    [Fact]
    public void StraightHierarchicalKeepsThePlainLayerSpacing()
    {
        Assert.Equal(96f, new HierarchicalLayout().Compute(Fan(6)).Positions["c0"].X);
        var straight = new HierarchicalLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
    }

    [Fact]
    public void TheCounterMeasuresStraightSegmentsInStraightMode()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 0f), ["b"] = new(80f, 0f), ["c"] = new(160f, 0f) };
        var step = LayoutMetricsCounter.Count(graph, at, 0);
        var straight = LayoutMetricsCounter.Count(graph, at, 0, true, LayoutEdgeStyle.Straight);
        Assert.Equal(1, step.Occlusions);
        Assert.Equal(1, straight.Occlusions);
        Assert.Equal(160f, straight.EdgeLength);
        Assert.True(step.EdgeLength > straight.EdgeLength);

        // A crossing the step path has that the straight one does not.
        var cross = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var crossAt = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 4f), ["b"] = new(160f, 60f), ["c"] = new(0f, 60f), ["d"] = new(80f, 0f) };
        var stepCross = LayoutMetricsCounter.Count(cross, crossAt, 0);
        var straightCross = LayoutMetricsCounter.Count(cross, crossAt, 0, true, LayoutEdgeStyle.Straight);
        Assert.Equal(stepCross.StraightCrossings, straightCross.Crossings);
        Assert.Equal(straightCross.StraightCrossings, straightCross.Crossings);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~EdgeStyleTests"`
Expected: build error — `LayoutEdgeStyle` does not exist.

- [ ] **Step 3: The enum and the options**

`src/Darkraise.Win32UI/Layout/Graph/LayoutEdgeStyle.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// What the edges will be drawn as, so a layout can leave the right room: orthogonal edges want
/// a channel per arriving edge in the gap before a column; straight edges want no card on the
/// centre-to-centre line; a curve bulges past that line and wants a little more.
/// </summary>
public enum LayoutEdgeStyle
{
    Orthogonal,
    Straight,
    Curved,
}
```

`HierarchicalLayoutOptions.cs` — add after `Sweeps`:

```csharp
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
```

and extend its summary with: `<see cref="EdgeStyle"/> chooses between channel-aware gaps (orthogonal) and the straight-line occlusion pass.`

`TreeLayoutOptions.cs` — add after `NodeSpacing`:

```csharp
    /// <summary>Width of one edge channel; with <see cref="LayoutEdgeStyle.Orthogonal"/> the gap before a depth that two or more edges enter grows to <c>(arriving + 1) × EdgeSpacing</c>.</summary>
    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
```

- [ ] **Step 4: The gap rule in Hierarchical and Tree**

`HierarchicalCoordinates.cs` line 44: change `if (options.EdgeSpacing > 0f && arriving[l] > 1)` to `if (options.EdgeStyle == LayoutEdgeStyle.Orthogonal && options.EdgeSpacing > 0f && arriving[l] > 1)`.

`TreeLayout.cs`:

In `Compute`, change the two `Place…` calls to pass the adjacency: `PlaceLayered(root, children, outgoing, width, height)`; `PlaceCompact` keeps its signature. Add a private helper:

```csharp
    /// <summary>The gap before a column that <paramref name="arriving"/> edges enter: a channel each plus one, when the edges are orthogonal.</summary>
    private float Gap(int arriving) =>
        Options.EdgeStyle == LayoutEdgeStyle.Orthogonal && Options.EdgeSpacing > 0f && arriving > 1
            ? MathF.Max(Options.LayerSpacing, (arriving + 1) * Options.EdgeSpacing)
            : Options.LayerSpacing;
```

In `PlaceLayered`, replace the measurement and the `columnX` loop with:

```csharp
    private Placed PlaceLayered(int root, List<int>[] children, List<int>[] outgoing, float[] width, float[] height)
    {
        var depthWidth = new List<float>();
        var depthOf = new Dictionary<int, int>();
        Measure(root, 0);
        void Measure(int node, int depth)
        {
            if (depthWidth.Count <= depth)
                depthWidth.Add(0f);
            depthWidth[depth] = MathF.Max(depthWidth[depth], width[node]);
            depthOf[node] = depth;
            foreach (int child in children[node])
                Measure(child, depth + 1);
        }

        // Every edge into a node of this tree counts toward its column's channels, tree edge or not.
        var arriving = new int[depthWidth.Count];
        foreach (var (node, _) in depthOf.OrderBy(p => p.Key))
            foreach (int target in outgoing[node])
                if (depthOf.TryGetValue(target, out int depth))
                    arriving[depth]++;

        var columnX = new float[depthWidth.Count];
        for (int d = 1; d < columnX.Length; d++)
            columnX[d] = columnX[d - 1] + depthWidth[d - 1] + Gap(arriving[d]);

        return Place(root, 0);
        // … the local Place function is unchanged …
    }
```

In `PlaceCompact`, replace `float gridLeft = width[node] + Options.LayerSpacing;` with `float gridLeft = width[node] + Gap(children[node].Count);`.

Change the final line of `TreeLayout.Compute` to `return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, Options.EdgeStyle));` and the final line of `HierarchicalLayout.Compute` to `return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, Options.EdgeStyle));`.

- [ ] **Step 5: The counter's straight mode**

In `LayoutMetricsCounter.cs`, change the signature to

```csharp
    internal static LayoutMetrics Count(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, int repaired, bool leftToRight = true, LayoutEdgeStyle style = LayoutEdgeStyle.Orthogonal)
```

and, in the edge loop, replace `var points = StepPath(s, t, centreS, centreT, leftToRight);` with

```csharp
            var points = style == LayoutEdgeStyle.Orthogonal ? StepPath(s, t, centreS, centreT, leftToRight) : [centreS, centreT];
```

Extend the class summary: `In the straight and curved modes every path is the centre-to-centre segment, so Crossings equals StraightCrossings and Occlusions counts cards on that segment.`

- [ ] **Step 6: Run the tests, then the layout family**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~EdgeStyleTests|FullyQualifiedName~TreeLayoutTests|FullyQualifiedName~HierarchicalLayoutTests|FullyQualifiedName~LayoutMetricsCounterTests|FullyQualifiedName~ComponentLayoutTests"`
Expected: 4 new passed; every existing test still passes — a fan of two or three children never reaches the widened gap, and the existing fixtures all use small fans. If a golden Tree test now expects a wider gap, the fixture has more than four children into one column and the new expected value is `(children + 1) × 8` added instead of 40. Then `dotnet build-server shutdown`.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/LayoutEdgeStyle.cs src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/TreeLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/HierarchicalCoordinates.cs src/Darkraise.Win32UI/Layout/Graph/TreeLayout.cs src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayout.cs src/Darkraise.Win32UI/Layout/Graph/LayoutMetricsCounter.cs tests/Darkraise.Tests/Win32UI/Layout/EdgeStyleTests.cs
git commit -m "feat(layout): edge style option, tree channel gaps"
```

---

### Task 11: The straight occlusion pass

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/StraightOcclusionPass.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayout.cs`, `TreeLayout.cs` (run the pass before the repair when the style is not orthogonal)
- Test: `tests/Darkraise.Tests/Win32UI/Layout/StraightOcclusionPassTests.cs`

**Interfaces:**
- Consumes: Task 10.
- Produces: `internal static int StraightOcclusionPass.Run(LayoutGraph graph, Dictionary<string, GraphPoint> positions, bool leftToRight, float nodeSpacing, float clearance, int passes)` → how many anchors it moved. `internal const int StraightOcclusionPass.DefaultPasses = 4`.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/StraightOcclusionPassTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StraightOcclusionPassTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static Dictionary<string, GraphPoint> At(params (string Id, float X, float Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => new GraphPoint(n.X, n.Y));

    [Fact]
    public void MovesTheCardOffTheLineByTheLeastAmount()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        int moved = StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(1, moved);
        Assert.Equal(0, LayoutMetricsCounter.Count(graph, at, 0, true, LayoutEdgeStyle.Straight).Occlusions);
        // The line is at y = 10; the card's top now clears it by a unit, going up because up and
        // down are equal and up comes first.
        Assert.Equal(new GraphPoint(80f, -11f), at["b"]);
        Assert.Equal(new GraphPoint(0f, 0f), at["a"]);
    }

    [Fact]
    public void NeverInvertsAnOrderConstraint()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")], [new LayoutOrderConstraint("a", "b")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        // Up would put b above a, so it goes down instead.
        Assert.Equal(new GraphPoint(80f, 11f), at["b"]);
    }

    [Fact]
    public void StaysPutWithoutSlack()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("u"), Node("d")], [new("a", "c")]);
        // u and d sit exactly a spacing above and below b in its column.
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f), ("u", 80f, -36f), ("d", 80f, 36f));
        int moved = StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(0, moved);
        Assert.Equal(new GraphPoint(80f, 0f), at["b"]);
    }

    [Fact]
    public void ClearanceKeepsACurveOffTheCard()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        StraightOcclusionPass.Run(graph, at, true, 16f, 16f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(new GraphPoint(80f, -27f), at["b"]);
    }

    [Fact]
    public void TopToBottomMovesAlongX()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 0f, 60f), ("c", 0f, 120f));
        StraightOcclusionPass.Run(graph, at, false, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(new GraphPoint(-21f, 60f), at["b"]);
    }

    [Fact]
    public void HierarchicalStraightLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new HierarchicalLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(0, result.Metrics.Occlusions);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void TreeStraightLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("r"), Node("m"), Node("l")], [new("r", "m"), new("m", "l"), new("r", "l")]);
        var result = new TreeLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.Equal(0, result.Metrics.Occlusions);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~StraightOcclusionPassTests"`
Expected: build error — `StraightOcclusionPass` does not exist.

- [ ] **Step 3: Write the pass**

`src/Darkraise.Win32UI/Layout/Graph/StraightOcclusionPass.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// For straight and curved edges: a card the centre-to-centre line of an edge passes through is
/// moved along the free axis of its column (the cross axis: y left-to-right, x top-to-bottom)
/// to the nearest position that clears the line by <c>clearance</c>, as long as that stays
/// within its slack — the room to the neighbouring cards whose extent overlaps its own along the
/// layer axis, less the node spacing — and inverts no order constraint it takes part in. Edges
/// are visited in list order, up to <c>passes</c> times, until a pass moves nothing.
/// </summary>
internal static class StraightOcclusionPass
{
    internal const int DefaultPasses = 4;

    internal static int Run(LayoutGraph graph, Dictionary<string, GraphPoint> positions, bool leftToRight, float nodeSpacing, float clearance, int passes)
    {
        var anchors = graph.Anchors;
        int n = anchors.Count;
        if (n < 2)
            return 0;

        var index = new Dictionary<string, int>(n);
        var footprint = new GraphRect[n];
        for (int i = 0; i < n; i++)
        {
            index[anchors[i].Id] = i;
            footprint[i] = graph.Footprint(anchors[i].Id);
        }

        // The layout frame: x along the layers, y along the free axis. Top-to-bottom is the same
        // pass on transposed rectangles.
        GraphRect Rect(int i)
        {
            var p = positions[anchors[i].Id];
            var f = footprint[i];
            return leftToRight
                ? new GraphRect(p.X + f.X, p.Y + f.Y, f.Width, f.Height)
                : new GraphRect(p.Y + f.Y, p.X + f.X, f.Height, f.Width);
        }

        void Shift(int i, float along)
        {
            var p = positions[anchors[i].Id];
            positions[anchors[i].Id] = leftToRight ? new GraphPoint(p.X, p.Y + along) : new GraphPoint(p.X + along, p.Y);
        }

        var edges = new List<(int A, int B)>();
        foreach (var edge in graph.Edges)
        {
            int a = index[graph.AnchorOf(edge.SourceId)];
            int b = index[graph.AnchorOf(edge.TargetId)];
            if (a != b)
                edges.Add((a, b));
        }

        var pairs = new List<(int U, int V)>[n];
        for (int i = 0; i < n; i++)
            pairs[i] = [];
        foreach (var c in graph.OrderConstraints)
        {
            int u = index[c.BeforeId];
            int v = index[c.AfterId];
            pairs[u].Add((u, v));
            pairs[v].Add((u, v));
        }

        bool Sorted(int i)
        {
            foreach (var (u, v) in pairs[i])
            {
                var pu = positions[anchors[u].Id];
                var pv = positions[anchors[v].Id];
                if (!(pv.Y > pu.Y || (pv.Y == pu.Y && pv.X > pu.X)))
                    return false;
            }

            return true;
        }

        static GraphPoint Centre(GraphRect r) => new(r.X + (r.Width / 2f), r.Y + (r.Height / 2f));

        int moved = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            bool any = false;
            foreach (var (a, b) in edges)
            {
                var ca = Centre(Rect(a));
                var cb = Centre(Rect(b));
                if (MathF.Abs(cb.X - ca.X) < 0.001f)
                    continue;   // a vertical line: no move along the free axis clears it

                for (int k = 0; k < n; k++)
                {
                    if (k == a || k == b)
                        continue;
                    var rect = Rect(k);
                    var grown = new GraphRect(rect.X - clearance, rect.Y - clearance, rect.Width + (2f * clearance), rect.Height + (2f * clearance));
                    if (!LayoutMetricsCounter.SegmentHitsRect(ca, cb, grown))
                        continue;

                    // The line's y over the card's x span.
                    float x0 = MathF.Max(grown.X, MathF.Min(ca.X, cb.X));
                    float x1 = MathF.Min(grown.Right, MathF.Max(ca.X, cb.X));
                    float slope = (cb.Y - ca.Y) / (cb.X - ca.X);
                    float y0 = ca.Y + ((x0 - ca.X) * slope);
                    float y1 = ca.Y + ((x1 - ca.X) * slope);
                    float lineLo = MathF.Min(y0, y1);
                    float lineHi = MathF.Max(y0, y1);

                    float up = (lineLo - clearance - 1f - rect.Height) - rect.Y;
                    float down = (lineHi + clearance + 1f) - rect.Y;

                    // Slack: the nearest cards above and below whose x extent overlaps this one's.
                    float ceiling = float.NegativeInfinity;
                    float floor = float.PositiveInfinity;
                    for (int j = 0; j < n; j++)
                    {
                        if (j == k)
                            continue;
                        var other = Rect(j);
                        if (other.X >= rect.Right || rect.X >= other.Right)
                            continue;
                        if (other.Bottom <= rect.Y + 0.001f)
                            ceiling = MathF.Max(ceiling, other.Bottom);
                        else if (other.Y >= rect.Bottom - 0.001f)
                            floor = MathF.Min(floor, other.Y);
                    }

                    float least = float.IsNegativeInfinity(ceiling) ? float.NegativeInfinity : ceiling + nodeSpacing - rect.Y;
                    float most = float.IsPositiveInfinity(floor) ? float.PositiveInfinity : floor - nodeSpacing - rect.Height - rect.Y;

                    bool applied = false;
                    foreach (float delta in MathF.Abs(up) <= MathF.Abs(down) ? new[] { up, down } : new[] { down, up })
                    {
                        if (delta < least || delta > most)
                            continue;
                        Shift(k, delta);
                        if (Sorted(k))
                        {
                            applied = true;
                            break;
                        }

                        Shift(k, -delta);
                    }

                    if (applied)
                    {
                        moved++;
                        any = true;
                        break;   // the edge's other hits are re-examined next pass on fresh geometry
                    }
                }
            }

            if (!any)
                break;
        }

        return moved;
    }
}
```

- [ ] **Step 4: Run the pass in Hierarchical and Tree**

`HierarchicalLayout.Compute` — before `var rank = graph.Anchors.Select(a => a.Id).ToList();` add:

```csharp
        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(graph, positions, leftToRight, Options.NodeSpacing, Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f, StraightOcclusionPass.DefaultPasses);
```

`TreeLayout.Compute` — the same three lines before its `var rank = …` line.

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~StraightOcclusionPassTests|FullyQualifiedName~LayoutPropertyTests"`
Expected: 7 + the property tests pass. Then `dotnet build-server shutdown`.

`MovesTheCardOffTheLineByTheLeastAmount`: line y = 10 over b's x span; up = (10 − 0 − 1 − 20) − 0 = −11, down = 11; equal magnitudes take up first.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/StraightOcclusionPass.cs src/Darkraise.Win32UI/Layout/Graph/HierarchicalLayout.cs src/Darkraise.Win32UI/Layout/Graph/TreeLayout.cs tests/Darkraise.Tests/Win32UI/Layout/StraightOcclusionPassTests.cs
git commit -m "feat(layout): straight occlusion pass"
```

---
### Task 12: `OrganicLayoutOptions`, `FanSpan`, substructures

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/FanSpan.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicSubstructures.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicSubstructuresTests.cs`

**Interfaces:**
- Consumes: `LayoutEdgeStyle` (Task 10).
- Produces: `public enum FanSpan { Full, East }`; `public sealed record OrganicLayoutOptions` (`LayerSpacing` 40, `NodeSpacing` 16, `EdgeSpacing` 8, `EdgeStyle`, `FoldColumns` 8, `FoldDepth` 16, `TightenRounds` 6, `Func<string, FanSpan>? FanOf`). Internal static `OrganicSubstructures`: `int[] Spokes(int n, List<int>[] outgoing, List<int>[] incoming)` (hub index per node, -1 for none); `readonly record struct Fan(float Radius, float Extent)`; `Fan?[] Fans(int n, int[] hubOf, bool[] inCore, List<int>[] outgoing, List<int>[] incoming, bool[] constrained, Func<int, (float W, float H)> size, Func<int, FanSpan> span, float columnGap, float rowGap, float spring)`; `List<List<int>> StronglyConnected(List<int> ids, List<int>[] outgoing)`; `sealed record Condensation(int Count, List<int>[] Members, List<int>[] Outgoing, List<int>[] Incoming, int[] Rank)`; `Condensation Condense(List<int> core, List<List<int>> loops, List<int>[] outgoing)`; `List<int> RingOrder(List<int> loop, List<int>[] outgoing)`; `Dictionary<int, int> Depths(List<int> ids, List<int>[] outgoing, int[] rank)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

All adjacency lists in the Organic tasks are per-anchor `List<int>[]`, deduplicated and sorted ascending, self-links removed. Rank is the index.

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/OrganicSubstructuresTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class OrganicSubstructuresTests
{
    internal static (List<int>[] Outgoing, List<int>[] Incoming) Adjacency(int n, params (int From, int To)[] links)
    {
        var outgoing = new List<int>[n];
        var incoming = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            outgoing[i] = [];
            incoming[i] = [];
        }

        foreach (var (from, to) in links)
        {
            if (from == to)
                continue;
            if (!outgoing[from].Contains(to))
                outgoing[from].Add(to);
            if (!incoming[to].Contains(from))
                incoming[to].Add(from);
        }

        for (int i = 0; i < n; i++)
        {
            outgoing[i].Sort();
            incoming[i].Sort();
        }

        return (outgoing, incoming);
    }

    [Fact]
    public void ALeafOfAHubIsASpokeAndALinkedPairIsNot()
    {
        var (o, i) = Adjacency(6, (0, 1), (0, 2), (0, 3), (4, 5));
        var hub = OrganicSubstructures.Spokes(6, o, i);
        Assert.Equal(new[] { -1, 0, 0, 0, -1, -1 }, hub);
    }

    [Fact]
    public void FanRadiusGrowsWithTheSpokesAndNeverBelowTheSpring()
    {
        var (o, i) = Adjacency(6, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5));
        var hub = OrganicSubstructures.Spokes(6, o, i);
        var inCore = new bool[6];
        inCore[0] = true;
        var constrained = new bool[6];
        var fans = OrganicSubstructures.Fans(6, hub, inCore, o, i, constrained, _ => (40f, 20f), _ => FanSpan.Full, 40f, 16f, 80f);
        Assert.NotNull(fans[0]);
        Assert.Null(fans[1]);
        Assert.True(fans[0]!.Value.Radius >= 80f);
        Assert.True(fans[0]!.Value.Extent > fans[0]!.Value.Radius);

        var (o2, i2) = Adjacency(16, Enumerable.Range(1, 15).Select(k => (0, k)).ToArray());
        var hub2 = OrganicSubstructures.Spokes(16, o2, i2);
        var inCore2 = new bool[16];
        inCore2[0] = true;
        var wide = OrganicSubstructures.Fans(16, hub2, inCore2, o2, i2, new bool[16], _ => (40f, 20f), _ => FanSpan.Full, 40f, 16f, 80f);
        Assert.True(wide[0]!.Value.Radius > fans[0]!.Value.Radius);
    }

    [Fact]
    public void ThreeCycleIsOneStronglyConnectedComponent()
    {
        var (o, _) = Adjacency(5, (0, 1), (1, 2), (2, 0), (2, 3), (3, 4));
        var loops = OrganicSubstructures.StronglyConnected([0, 1, 2, 3, 4], o).Where(l => l.Count > 1).ToList();
        var loop = Assert.Single(loops);
        Assert.Equal(new[] { 0, 1, 2 }, loop.OrderBy(x => x));
        Assert.Equal(new[] { 0, 1, 2 }, OrganicSubstructures.RingOrder(loop, o));
    }

    [Fact]
    public void CondensationIsAcyclicAndRankedByLowestMember()
    {
        var (o, _) = Adjacency(5, (0, 1), (1, 2), (2, 0), (2, 3), (3, 4));
        var loops = OrganicSubstructures.StronglyConnected([0, 1, 2, 3, 4], o).Where(l => l.Count > 1).ToList();
        var c = OrganicSubstructures.Condense([0, 1, 2, 3, 4], loops, o);
        Assert.Equal(3, c.Count);
        Assert.Equal(new[] { 0, 1, 2 }, c.Members[0]);
        Assert.Equal(0, c.Rank[0]);
        Assert.Equal(new[] { 1 }, c.Outgoing[0]);
        Assert.Empty(c.Incoming[0]);
        var depth = OrganicSubstructures.Depths([0, 1, 2], c.Outgoing, c.Rank);
        Assert.Equal(0, depth[0]);
        Assert.Equal(1, depth[1]);
        Assert.Equal(2, depth[2]);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicSubstructuresTests"`
Expected: build error.

- [ ] **Step 3: The enum and the options**

`src/Darkraise.Win32UI/Layout/Graph/FanSpan.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>How a hub fans its spokes: all round, or only to the east the way a flow reads.</summary>
public enum FanSpan
{
    Full,
    East,
}
```

`src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. A core deeper than <see cref="FoldDepth"/>
/// goes through the force simulation, which folds a chain every <see cref="FoldColumns"/> cards;
/// a shallower one is drawn as a cascade. <see cref="FanOf"/> says per node id how a hub fans its
/// spokes; null fans every hub all round. Spokes of an east-fanning hub are not spokes at all —
/// they cascade with the rest, the way a flow's leaves read.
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

    public Func<string, FanSpan>? FanOf { get; init; }
}
```

- [ ] **Step 4: Write `OrganicSubstructures`**

`src/Darkraise.Win32UI/Layout/Graph/OrganicSubstructures.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// What the organic layout draws specially: spokes (a node with one neighbour whose neighbour has
/// more), the fan each hub reserves for them, rings (strongly connected components of size two
/// or more) and the condensation that collapses every ring to one node so the core is acyclic.
/// Everything iterates ids ascending so the result is the same on every run.
/// </summary>
internal static class OrganicSubstructures
{
    /// <summary>Hub index per node, -1 for a node that is not a spoke. A linked pair is not two spokes: neither end has anything else to be placed around.</summary>
    internal static int[] Spokes(int n, List<int>[] outgoing, List<int>[] incoming)
    {
        int Degree(int i) => outgoing[i].Concat(incoming[i]).Distinct().Count();
        var hub = new int[n];
        Array.Fill(hub, -1);
        for (int i = 0; i < n; i++)
        {
            var around = outgoing[i].Concat(incoming[i]).Distinct().ToList();
            if (around.Count == 1 && Degree(around[0]) > 1)
                hub[i] = around[0];
        }

        return hub;
    }

    /// <summary>A hub's fan: the radius its spokes sit at and how far the fan reaches from the hub's centre.</summary>
    internal readonly record struct Fan(float Radius, float Extent);

    /// <summary>
    /// Size every hub's fan up front so the core can reserve it: the least radius that fits the
    /// spokes along the arc they may use — a quarter for order-constrained spokes, a half for an
    /// east fan, the whole circle otherwise — with a sector per non-spoke neighbour, and never
    /// less than the spring length or the hub's own half-size plus a spoke.
    /// </summary>
    internal static Fan?[] Fans(
        int n,
        int[] hubOf,
        bool[] inCore,
        List<int>[] outgoing,
        List<int>[] incoming,
        bool[] constrained,
        Func<int, (float W, float H)> size,
        Func<int, FanSpan> span,
        float columnGap,
        float rowGap,
        float spring)
    {
        var spokesOf = new List<int>[n];
        for (int i = 0; i < n; i++)
            spokesOf[i] = [];
        for (int i = 0; i < n; i++)
            if (hubOf[i] >= 0)
                spokesOf[hubOf[i]].Add(i);

        var fans = new Fan?[n];
        for (int hub = 0; hub < n; hub++)
        {
            var spokes = spokesOf[hub];
            if (spokes.Count == 0)
                continue;

            int ordered = spokes.Count(s => constrained[s]);
            int free = spokes.Count - ordered;
            bool east = span(hub) == FanSpan.East;
            if (east)
            {
                int outward = spokes.Count(s => !constrained[s] && outgoing[hub].Contains(s));
                free = Math.Max(outward, free - outward);
            }

            int busy = outgoing[hub].Concat(incoming[hub]).Distinct().Count(m => inCore[m] && m != hub) + (ordered > 0 ? 1 : 0);
            float footprint = spokes.Max(s => MathF.Max(size(s).W + columnGap, size(s).H + rowGap));
            var (hw, hh) = size(hub);
            float radius = MathF.Max(spring, (MathF.Max(hw, hh) / 2f) + footprint);
            if (ordered > 0)
                radius = MathF.Max(radius, ordered * footprint / (MathF.PI / 2f));
            if (free > 0)
                radius = MathF.Max(radius, (free + busy) * footprint / (east ? MathF.PI : 2f * MathF.PI));
            fans[hub] = new Fan(radius, radius + (footprint / 2f));
        }

        return fans;
    }

    /// <summary>Tarjan's strongly connected components over the links inside <paramref name="ids"/>, ids ascending for determinism.</summary>
    internal static List<List<int>> StronglyConnected(List<int> ids, List<int>[] outgoing)
    {
        var members = ids.ToHashSet();
        var index = new Dictionary<int, int>();
        var low = new Dictionary<int, int>();
        var onStack = new HashSet<int>();
        var stack = new Stack<int>();
        var result = new List<List<int>>();
        int counter = 0;

        void Visit(int v)
        {
            index[v] = low[v] = counter++;
            stack.Push(v);
            onStack.Add(v);
            foreach (int w in outgoing[v])
            {
                if (!members.Contains(w))
                    continue;
                if (!index.ContainsKey(w))
                {
                    Visit(w);
                    low[v] = Math.Min(low[v], low[w]);
                }
                else if (onStack.Contains(w))
                {
                    low[v] = Math.Min(low[v], index[w]);
                }
            }

            if (low[v] != index[v])
                return;
            var component = new List<int>();
            int popped;
            do
            {
                popped = stack.Pop();
                onStack.Remove(popped);
                component.Add(popped);
            }
            while (popped != v);
            component.Sort();
            result.Add(component);
        }

        foreach (int id in ids.OrderBy(id => id))
            if (!index.ContainsKey(id))
                Visit(id);
        return result;
    }

    /// <summary>The core with every loop collapsed to one node, numbered 0..Count-1: loops first in the order given, then the rest ascending. A node's rank is its lowest member.</summary>
    internal sealed record Condensation(int Count, List<int>[] Members, List<int>[] Outgoing, List<int>[] Incoming, int[] Rank);

    internal static Condensation Condense(List<int> core, List<List<int>> loops, List<int>[] outgoing)
    {
        var nodeOf = new Dictionary<int, int>();
        var members = new List<List<int>>();
        foreach (var loop in loops)
        {
            var sorted = loop.OrderBy(id => id).ToList();
            foreach (int id in sorted)
                nodeOf[id] = members.Count;
            members.Add(sorted);
        }

        foreach (int id in core.OrderBy(id => id))
        {
            if (nodeOf.ContainsKey(id))
                continue;
            nodeOf[id] = members.Count;
            members.Add([id]);
        }

        int count = members.Count;
        var outC = new List<int>[count];
        var inC = new List<int>[count];
        for (int i = 0; i < count; i++)
        {
            outC[i] = [];
            inC[i] = [];
        }

        foreach (int id in core.OrderBy(id => id))
        {
            foreach (int target in outgoing[id])
            {
                if (!nodeOf.TryGetValue(target, out int to) || to == nodeOf[id])
                    continue;
                if (!outC[nodeOf[id]].Contains(to))
                    outC[nodeOf[id]].Add(to);
                if (!inC[to].Contains(nodeOf[id]))
                    inC[to].Add(nodeOf[id]);
            }
        }

        for (int i = 0; i < count; i++)
        {
            outC[i].Sort();
            inC[i].Sort();
        }

        var rank = new int[count];
        for (int i = 0; i < count; i++)
            rank[i] = members[i].Min();
        return new Condensation(count, members.ToArray(), outC, inC, rank);
    }

    /// <summary>A loop's members in link order from its lowest member: round a simple ring that is the ring; a knottier loop is walked greedily by id.</summary>
    internal static List<int> RingOrder(List<int> loop, List<int>[] outgoing)
    {
        var members = loop.ToHashSet();
        var order = new List<int>();
        var seen = new HashSet<int>();
        int current = loop.Min();
        while (seen.Add(current))
        {
            order.Add(current);
            var next = outgoing[current].Where(t => members.Contains(t) && !seen.Contains(t)).OrderBy(t => t).ToList();
            if (next.Count == 0)
                next = loop.Where(t => !seen.Contains(t)).OrderBy(t => t).ToList();
            if (next.Count == 0)
                break;
            current = next[0];
        }

        return order;
    }

    /// <summary>Longest-path depth from the nodes nothing in the set links into. A directed cycle has no such entry, so the lowest-ranked remaining node is taken as its visual entry.</summary>
    internal static Dictionary<int, int> Depths(List<int> ids, List<int>[] outgoing, int[] rank)
    {
        var members = ids.ToHashSet();
        var inDegree = ids.ToDictionary(id => id, _ => 0);
        foreach (int id in ids)
            foreach (int target in outgoing[id])
                if (members.Contains(target))
                    inDegree[target]++;

        var depth = ids.ToDictionary(id => id, _ => 0);
        var remaining = new HashSet<int>(ids);
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(id => inDegree[id] == 0).OrderBy(id => rank[id]).ThenBy(id => id).ToList();
            if (ready.Count == 0)
                ready.Add(remaining.OrderBy(id => rank[id]).ThenBy(id => id).First());

            foreach (int current in ready)
            {
                remaining.Remove(current);
                foreach (int target in outgoing[current])
                {
                    if (remaining.Contains(target))
                    {
                        depth[target] = Math.Max(depth[target], depth[current] + 1);
                        inDegree[target]--;
                    }
                }
            }
        }

        return depth;
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicSubstructuresTests"`
Expected: 4 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/FanSpan.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/OrganicSubstructures.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicSubstructuresTests.cs
git commit -m "feat(layout): organic options and substructures"
```

---

### Task 13: `OrganicCascade`

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs`

**Interfaces:**
- Consumes: Task 12 `Depths`.
- Produces: `internal static Dictionary<int, (float X, float Y)> OrganicCascade.Place(List<int> ids, List<int>[] outgoing, List<int>[] incoming, int[] rank, Dictionary<int, int> depth, Func<int, (float W, float H)> size, float columnGap, float rowGap, float edgeSpacing, HashSet<int> pinned)` — box top-left corners; with `edgeSpacing > 0` the gap before a column that two or more links enter grows to `(arriving + 1) × edgeSpacing` (spec §6, Orthogonal).

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicCascadeTests
{
    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    private static Dictionary<int, (float X, float Y)> Place(int n, List<int>[] o, List<int>[] i, HashSet<int>? pinned = null, float edgeSpacing = 0f)
    {
        var ids = Enumerable.Range(0, n).ToList();
        var depth = OrganicSubstructures.Depths(ids, o, Rank(n));
        return OrganicCascade.Place(ids, o, i, Rank(n), depth, _ => (40f, 20f), 40f, 16f, edgeSpacing, pinned ?? []);
    }

    [Fact]
    public void AWideFanWidensTheGapForItsChannels()
    {
        var (o, i) = Adjacency(7, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6));
        Assert.Equal(80f, Place(7, o, i).Values.Max(p => p.X));
        Assert.Equal(96f, Place(7, o, i, edgeSpacing: 8f).Values.Max(p => p.X));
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
    public void ChildrenStackBesideTheirParentInOrderAndTheParentCentres()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var at = Place(4, o, i);
        Assert.Equal(80f, at[1].X);
        Assert.True(at[1].Y < at[2].Y && at[2].Y < at[3].Y);
        Assert.Equal(36f, at[2].Y - at[1].Y);
        float span = (at[1].Y + at[3].Y + 20f) / 2f;
        Assert.Equal(span - 10f, at[0].Y, 0.5f);
    }

    [Fact]
    public void AJoinHangsOffItsLastParentAndSitsOnTheirMeanRow()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (1, 3), (2, 3));
        var at = Place(4, o, i);
        Assert.Equal(160f, at[3].X);
        float mean = ((at[1].Y + 10f) + (at[2].Y + 10f)) / 2f;
        Assert.Equal(mean - 10f, at[3].Y, 0.5f);
    }

    [Fact]
    public void FreeSiblingsReorderTowardWhatTheyLinkToButPinnedOnesDoNot()
    {
        // 0 has children 1 and 2; 2 links to 3, which sits above via another root 4 → 3.
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (2, 3), (4, 3));
        var free = Place(5, o, i);
        var pinned = Place(5, o, i, [1, 2]);
        Assert.True(pinned[1].Y < pinned[2].Y);
        Assert.True(free[1].Y > free[2].Y || free[2].Y - free[1].Y < pinned[2].Y - pinned[1].Y);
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

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: build error.

- [ ] **Step 3: Write the cascade**

`src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The cascade: columns by link depth, and every node's children stacked immediately to its
/// right in rank order, with subtree heights summed so no two branches interleave, and a parent
/// centred on its children's span. A join — a node with several parents — hangs off the deepest,
/// last-ranked one for stacking, then moves with its subtree to its parents' mean row so their
/// links leave sideways. Siblings descend in rank order, so their (Y, X) order is the rank order;
/// siblings the constraints do not pin are then sorted toward what they link to outside their
/// branch, so those links need not cross.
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
        HashSet<int> pinned)
    {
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

        int columns = depth.Values.Max() + 1;
        var columnWidth = new float[columns];
        var arriving = new int[columns];
        foreach (int id in ids)
        {
            columnWidth[depth[id]] = MathF.Max(columnWidth[depth[id]], size(id).W);
            foreach (int target in outgoing[id])
                if (members.Contains(target) && target != id)
                    arriving[depth[target]]++;
        }

        // Orthogonal edges want a channel each in the gap before a column they enter.
        var x = new float[columns];
        for (int c = 1; c < columns; c++)
        {
            float gap = edgeSpacing > 0f && arriving[c] > 1 ? MathF.Max(columnGap, (arriving[c] + 1) * edgeSpacing) : columnGap;
            x[c] = x[c - 1] + columnWidth[c - 1] + gap;
        }

        var height = new Dictionary<int, float>();
        float Height(int id)
        {
            if (height.TryGetValue(id, out float h))
                return h;
            float own = size(id).H;
            float stacked = children[id].Count == 0 ? 0f : children[id].Sum(Height) + ((children[id].Count - 1) * rowGap);
            return height[id] = MathF.Max(own, stacked);
        }

        var placed = new Dictionary<int, (float X, float Y)>(ids.Count);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
                ReorderSiblings();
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

        void LayOut()
        {
            void Put(int id, float top)
            {
                placed[id] = (x[depth[id]] + ((columnWidth[depth[id]] - size(id).W) / 2f), top);
                float cursor = top;
                foreach (int child in children[id])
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

            // Then two passes, twice, so they settle: a join moves with its subtree to the mean
            // row of its parents, so the links into it leave them sideways instead of running
            // over the parents in between; and every other parent is centred on the rows its
            // children now hold, deepest first so the centring climbs — a join keeps its
            // parents' row, whatever its subtree does. A lone child keeps its parent's row.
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

            for (int round = 0; round < 2; round++)
            {
                foreach (int id in ids.Where(id => parentsOf[id].Count > 1).OrderBy(id => rank[id]))
                {
                    float mean = parentsOf[id].Average(Middle) - (size(id).H / 2f);
                    MoveSubtree(id, MathF.Max(0f, mean) - placed[id].Y);
                }

                foreach (int id in ids.Where(id => children[id].Count > 0 && parentsOf[id].Count <= 1).OrderByDescending(id => depth[id]).ThenBy(id => rank[id]))
                {
                    int first = children[id][0];
                    int last = children[id][^1];
                    float y = ((Middle(first) + Middle(last)) / 2f) - (size(id).H / 2f);
                    placed[id] = (placed[id].X, MathF.Max(0f, y));
                }
            }

            // A join stayed on its parents' row while its children were centred on their own
            // subtrees, which for a big fan is far away; bring the join's children back level.
            foreach (int id in ids.Where(id => parentsOf[id].Count > 1 && children[id].Count > 0).OrderBy(id => rank[id]))
            {
                float delta = Middle(id) - children[id].Average(Middle);
                float lowest = float.PositiveInfinity;
                foreach (int child in children[id])
                {
                    var stack = new Stack<int>([child]);
                    while (stack.Count > 0)
                    {
                        int node = stack.Pop();
                        lowest = MathF.Min(lowest, placed[node].Y + delta);
                        foreach (int grandchild in children[node])
                            stack.Push(grandchild);
                    }
                }

                delta -= MathF.Min(0f, lowest);
                foreach (int child in children[id])
                    MoveSubtree(child, delta);
            }

            // Whatever now overlaps in a column is pushed down, in row order.
            foreach (var column in ids.GroupBy(id => depth[id]).OrderBy(g => g.Key))
            {
                float bottom = float.NegativeInfinity;
                foreach (int id in column.OrderBy(id => placed[id].Y).ThenBy(id => rank[id]))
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

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicCascadeTests"`
Expected: 6 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs
git commit -m "feat(layout): organic cascade"
```

---

### Task 14: `OrganicSimulation` — forces, separation, compaction, rings, spokes

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs`

**Interfaces:**
- Consumes: Task 12 (`Fan`, `RingOrder`).
- Produces (all `internal static` on `OrganicSimulation`): `Dictionary<int, (float X, float Y)> Simulate(List<int> ids, List<int>[] outgoing, int[] rank, float springLength, float repulsion, Dictionary<int, int> depth, float rowStep, int foldColumns)`; `void Separate(Dictionary<int, (float X, float Y)> placed, int[] rank, Func<int, (float W, float H)> size, float columnGap, float rowGap, Func<int, int, bool>? alongX = null, Dictionary<int, (float X, float Y)>? reference = null)`; `void Compact(Dictionary<int, (float X, float Y)> placed, int[] rank, Func<int, (float W, float H)> size, float columnGap, float rowGap)`; `float RingRadius(List<int> order, Func<int, (float W, float H)> size, float columnGap, float spring)`; `(float W, float H) RingBox(List<int> order, Func<int, (float W, float H)> size, float columnGap, float rowGap, float spring)`; `void LayRing(Dictionary<int, (float X, float Y)> placed, List<int> order, float cx, float cy, float radius, Func<int, (float W, float H)> size)`; `void PlaceSpokes(Dictionary<int, (float X, float Y)> placed, int[] hubOf, OrganicSubstructures.Fan?[] fans, List<int>[] outgoing, List<int>[] incoming, bool[] constrained, int[] rank, Func<int, (float W, float H)> size, Func<int, FanSpan> span)`; constants `Iterations` 200, `RepulsionPerSpringCubed` 0.006f, `OverlapPasses` 50, `CompactRounds` 8.

**Implementer:** dcc-superpower-companions:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicSimulationTests
{
    private static (float W, float H) Size(int _) => (40f, 20f);

    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    [Fact]
    public void SeparatePushesOverlappingCardsApartHigherRankMoving()
    {
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (10f, 5f) };
        OrganicSimulation.Separate(placed, Rank(2), Size, 40f, 16f);
        Assert.Equal((0f, 0f), placed[0]);
        bool apart = placed[1].X >= 80f || placed[1].Y >= 36f;
        Assert.True(apart, $"{placed[1]}");
    }

    [Fact]
    public void CompactShrinksASpreadOutRowWithoutOverlap()
    {
        var placed = new Dictionary<int, (float X, float Y)>();
        for (int i = 0; i < 4; i++)
            placed[i] = (i * 300f, 0f);
        OrganicSimulation.Compact(placed, Rank(4), Size, 40f, 16f);
        Assert.True(placed[3].X < 900f);
        for (int i = 1; i < 4; i++)
            Assert.True(placed[i].X >= placed[i - 1].X + 80f - 0.01f);
    }

    [Fact]
    public void LayRingPutsMembersOnACircleClockwiseFromTheTop()
    {
        var placed = new Dictionary<int, (float X, float Y)>();
        OrganicSimulation.LayRing(placed, [0, 1, 2, 3], 100f, 100f, 60f, Size);
        Assert.Equal((80f, 20f), placed[0]);
        Assert.Equal((140f, 90f), placed[1]);
        Assert.Equal((80f, 160f), placed[2]);
        Assert.Equal((20f, 90f), placed[3]);
    }

    [Fact]
    public void RingRadiusFitsTheMembersAndNeverBelowTheSpring()
    {
        Assert.Equal(80f, OrganicSimulation.RingRadius([0, 1, 2], Size, 40f, 80f));
        float wide = OrganicSimulation.RingRadius(Enumerable.Range(0, 12).ToList(), Size, 40f, 80f);
        Assert.True(wide > 80f);
        var (w, h) = OrganicSimulation.RingBox([0, 1, 2], Size, 40f, 16f, 80f);
        Assert.Equal(240f, w);
        Assert.Equal(196f, h);
    }

    [Fact]
    public void SimulateKeepsALinkedPairAboutASpringApartAndIsDeterministic()
    {
        var (o, _) = Adjacency(2, (0, 1));
        var depth = new Dictionary<int, int> { [0] = 0, [1] = 1 };
        float spring = 80f;
        var a = OrganicSimulation.Simulate([0, 1], o, Rank(2), spring, OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring, depth, 60f, 8);
        var b = OrganicSimulation.Simulate([0, 1], o, Rank(2), spring, OrganicSimulation.RepulsionPerSpringCubed * spring * spring * spring, depth, 60f, 8);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[1], b[1]);
        float d = MathF.Sqrt(((a[1].X - a[0].X) * (a[1].X - a[0].X)) + ((a[1].Y - a[0].Y) * (a[1].Y - a[0].Y)));
        Assert.InRange(d, spring * 0.8f, spring * 1.8f);
        Assert.True(a[1].X > a[0].X, "flow bias: the target sits to the right");
    }

    [Fact]
    public void SpokesGoOnTheirHubsRingConstrainedOnesOnTheEastToSouthQuarter()
    {
        var (o, i) = Adjacency(5, (0, 1), (0, 2), (0, 3), (0, 4));
        var hub = OrganicSubstructures.Spokes(5, o, i);
        var inCore = new bool[5];
        inCore[0] = true;
        var constrained = new bool[5];
        constrained[1] = constrained[2] = true;
        var fans = OrganicSubstructures.Fans(5, hub, inCore, o, i, constrained, Size, _ => FanSpan.Full, 40f, 16f, 80f);
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
        OrganicSimulation.PlaceSpokes(placed, hub, fans, o, i, constrained, Rank(5), Size, _ => FanSpan.Full);
        float radius = fans[0]!.Value.Radius;
        (float X, float Y) centre = (120f, 110f);
        foreach (int s in new[] { 1, 2, 3, 4 })
        {
            var (cx, cy) = (placed[s].X + 20f, placed[s].Y + 10f);
            float d = MathF.Sqrt(((cx - centre.X) * (cx - centre.X)) + ((cy - centre.Y) * (cy - centre.Y)));
            Assert.Equal(radius, d, 1.5f);
        }

        // Ordered spokes sit right of and below the hub, 1 above 2 so (Y, X) sorts them in rank order.
        Assert.True(placed[1].X + 20f > centre.X && placed[1].Y + 10f > centre.Y);
        Assert.True(placed[2].X + 20f > centre.X && placed[2].Y + 10f > centre.Y);
        Assert.True(placed[1].Y < placed[2].Y);
    }

    [Fact]
    public void AnEastHubFansItsTargetsToTheRight()
    {
        var (o, i) = Adjacency(4, (0, 1), (0, 2), (0, 3));
        var hub = OrganicSubstructures.Spokes(4, o, i);
        var inCore = new bool[4];
        inCore[0] = true;
        var fans = OrganicSubstructures.Fans(4, hub, inCore, o, i, new bool[4], Size, _ => FanSpan.East, 40f, 16f, 80f);
        var placed = new Dictionary<int, (float X, float Y)> { [0] = (100f, 100f) };
        OrganicSimulation.PlaceSpokes(placed, hub, fans, o, i, new bool[4], Rank(4), Size, _ => FanSpan.East);
        foreach (int s in new[] { 1, 2, 3 })
            Assert.True(placed[s].X + 20f > 120f, $"spoke {s} at {placed[s]}");
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicSimulationTests"`
Expected: build error.

- [ ] **Step 3: Write `OrganicSimulation`**

`src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The force side of the organic layout, and the geometry it shares with the cascade path: a
/// deterministic spring–repulsion simulation for cores too deep to cascade, overlap separation,
/// shrink-wrap compaction, rings, and the spokes on their hubs' fans. Flat arrays indexed by rank
/// inside the simulation: the pair loop is O(n²) per iteration.
/// </summary>
internal static class OrganicSimulation
{
    internal const int Iterations = 200;

    private const float SpringStrength = 0.02f;

    // Repulsion is derived from the spring so a lone linked pair rests at about 1.25 spring
    // lengths for any card size: the closed form is (d - L) * k = R / d², and R = 0.006 L³ puts
    // d there for k = 0.02.
    internal const float RepulsionPerSpringCubed = 0.006f;

    // Repulsion is local: beyond this many spring lengths a pair ignores each other, or a single
    // spring cannot hold a node against the sum of a large component.
    private const float RepulsionRangeInSprings = 2.5f;

    private const float RepulsionCap = 40f;

    private const float FlowStrength = 0.05f;

    private const float GravityStrength = 0.002f;

    private const float InitialStep = 24f;

    internal const int OverlapPasses = 50;

    private const float CompactFactor = 0.8f;

    internal const int CompactRounds = 8;

    /// <summary>
    /// Force simulation over one component, seeded on a diagonal in rank order (no randomness):
    /// springs at the spring length, repulsion with a local cutoff, gravity toward the centroid,
    /// and a flow bias along a snake — within a fold row a target belongs beside its source (right
    /// on even rows, left on odd), across a fold a row below.
    /// </summary>
    internal static Dictionary<int, (float X, float Y)> Simulate(
        List<int> ids,
        List<int>[] outgoing,
        int[] rank,
        float springLength,
        float repulsionStrength,
        Dictionary<int, int> depth,
        float rowStep,
        int foldColumns)
    {
        var order = ids.OrderBy(id => rank[id]).ThenBy(id => id).ToArray();
        int n = order.Length;
        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[order[i]] = i;

        var x = new float[n];
        var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            x[i] = i * springLength;
            y[i] = i * springLength;
        }

        var links = new List<(int A, int B)>();
        for (int i = 0; i < n; i++)
            foreach (int target in outgoing[order[i]])
                if (index.TryGetValue(target, out int j))
                    links.Add((i, j));

        var fx = new float[n];
        var fy = new float[n];
        float range2 = RepulsionRangeInSprings * springLength * RepulsionRangeInSprings * springLength;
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
                    float push = MathF.Min(repulsionStrength / d2, RepulsionCap) / d;
                    fx[i] -= push * dx;
                    fy[i] -= push * dy;
                    fx[j] += push * dx;
                    fy[j] += push * dy;
                }

                fx[i] += (cx - x[i]) * GravityStrength;
                fy[i] += (cy - y[i]) * GravityStrength;
            }

            foreach (var (a, b) in links)
            {
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float d = MathF.Max(MathF.Sqrt((dx * dx) + (dy * dy)), 1f);
                float pull = (d - springLength) * SpringStrength / d;
                fx[a] += pull * dx;
                fy[a] += pull * dy;
                fx[b] -= pull * dx;
                fy[b] -= pull * dy;

                int rowA = depth[order[a]] / foldColumns;
                int rowB = depth[order[b]] / foldColumns;
                if (rowA == rowB)
                {
                    float dir = (rowA & 1) == 0 ? 1f : -1f;
                    float shortfall = dir * ((x[a] + (dir * springLength)) - x[b]);
                    if (shortfall > 0f)
                    {
                        fx[b] += dir * shortfall * FlowStrength;
                        fx[a] -= dir * shortfall * FlowStrength;
                    }
                }
                else
                {
                    float shortfall = (y[a] + rowStep) - y[b];
                    if (shortfall > 0f)
                    {
                        fy[b] += shortfall * FlowStrength;
                        fy[a] -= shortfall * FlowStrength;
                    }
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
            placed[order[i]] = (MathF.Round(x[i]), MathF.Round(y[i]));
        return placed;
    }

    /// <summary>Push overlapping cards apart along the axis of least penetration, the higher rank moving, with each card's own size and the gaps as the margin.</summary>
    internal static void Separate(
        Dictionary<int, (float X, float Y)> placed,
        int[] rank,
        Func<int, (float W, float H)> size,
        float columnGap,
        float rowGap,
        Func<int, int, bool>? alongX = null,
        Dictionary<int, (float X, float Y)>? reference = null)
    {
        var order = placed.Keys.OrderBy(id => rank[id]).ThenBy(id => id).ToList();
        for (int pass = 0; pass < OverlapPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < order.Count; i++)
            {
                for (int j = i + 1; j < order.Count; j++)
                {
                    var a = placed[order[i]];
                    var b = placed[order[j]];
                    var (aw, ah) = size(order[i]);
                    var (bw, bh) = size(order[j]);
                    float overlapX = MathF.Min(a.X + aw, b.X + bw) - MathF.Max(a.X, b.X) + columnGap;
                    float overlapY = MathF.Min(a.Y + ah, b.Y + bh) - MathF.Max(a.Y, b.Y) + rowGap;
                    if (overlapX <= 0f || overlapY <= 0f)
                        continue;

                    moved = true;
                    bool horizontal = alongX is null ? overlapX < overlapY : alongX(order[i], order[j]);
                    var ra = reference is null ? a : reference[order[i]];
                    var rb = reference is null ? b : reference[order[j]];
                    if (horizontal)
                        placed[order[j]] = (b.X + (rb.X >= ra.X ? overlapX : -overlapX), b.Y);
                    else
                        placed[order[j]] = (b.X, b.Y + (rb.Y >= ra.Y ? overlapY : -overlapY));
                }
            }

            if (!moved)
                return;
        }
    }

    /// <summary>Scale the drawing toward its top-left and let <see cref="Separate"/> push the cards back apart; keep going while the bounding area falls, restore the last round when it does not.</summary>
    internal static void Compact(Dictionary<int, (float X, float Y)> placed, int[] rank, Func<int, (float W, float H)> size, float columnGap, float rowGap)
    {
        static double Area(Dictionary<int, (float X, float Y)> p, Func<int, (float W, float H)> sz)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (id, at) in p)
            {
                var (w, h) = sz(id);
                minX = Math.Min(minX, at.X);
                minY = Math.Min(minY, at.Y);
                maxX = Math.Max(maxX, at.X + w);
                maxY = Math.Max(maxY, at.Y + h);
            }

            return (maxX - minX) * (maxY - minY);
        }

        for (int round = 0; round < CompactRounds; round++)
        {
            var before = new Dictionary<int, (float X, float Y)>(placed);
            double areaBefore = Area(placed, size);
            float minX = placed.Values.Min(p => p.X);
            float minY = placed.Values.Min(p => p.Y);
            foreach (int id in before.Keys.OrderBy(id => id))
                placed[id] = (minX + ((placed[id].X - minX) * CompactFactor), minY + ((placed[id].Y - minY) * CompactFactor));
            Separate(placed, rank, size, columnGap, rowGap, (a, b) => MathF.Abs(before[a].X - before[b].X) >= MathF.Abs(before[a].Y - before[b].Y), before);
            if (Area(placed, size) >= areaBefore)
            {
                foreach (var (id, at) in before)
                    placed[id] = at;
                return;
            }
        }
    }

    internal static float RingRadius(List<int> order, Func<int, (float W, float H)> size, float columnGap, float spring)
    {
        float footprint = order.Max(id => MathF.Max(size(id).W, size(id).H) + columnGap);
        return MathF.Max(spring, order.Count * footprint / (2f * MathF.PI));
    }

    /// <summary>The box a ring takes up in a cascade: its diameter plus the widest member each way.</summary>
    internal static (float W, float H) RingBox(List<int> order, Func<int, (float W, float H)> size, float columnGap, float rowGap, float spring)
    {
        float radius = RingRadius(order, size, columnGap, spring);
        float w = (2f * radius) + order.Max(id => size(id).W) + columnGap;
        float h = (2f * radius) + order.Max(id => size(id).H) + rowGap;
        return (w, h);
    }

    /// <summary>Members evenly round a circle, the first at the top, clockwise in link order.</summary>
    internal static void LayRing(Dictionary<int, (float X, float Y)> placed, List<int> order, float cx, float cy, float radius, Func<int, (float W, float H)> size)
    {
        for (int i = 0; i < order.Count; i++)
        {
            var (w, h) = size(order[i]);
            float angle = (-MathF.PI / 2f) + (2f * MathF.PI * i / order.Count);
            placed[order[i]] = (MathF.Round(cx + (radius * MathF.Cos(angle)) - (w / 2f)), MathF.Round(cy + (radius * MathF.Sin(angle)) - (h / 2f)));
        }
    }

    /// <summary>
    /// Put every spoke on its hub's ring, in the arcs the hub's other neighbours leave free.
    /// Order-constrained spokes are laid on the east-to-south quarter in rank order: down that
    /// quarter Y only grows, so their (Y, X) order is the rank order. Free spokes take the free
    /// arcs, largest share first; a lone spoke lands opposite the hub's other neighbours; an east
    /// hub fans the spokes it leads to over its east half and the spokes that lead to it over
    /// its west half.
    /// </summary>
    internal static void PlaceSpokes(
        Dictionary<int, (float X, float Y)> placed,
        int[] hubOf,
        OrganicSubstructures.Fan?[] fans,
        List<int>[] outgoing,
        List<int>[] incoming,
        bool[] constrained,
        int[] rank,
        Func<int, (float W, float H)> size,
        Func<int, FanSpan> span)
    {
        int n = hubOf.Length;
        var spokesOf = new List<int>[n];
        for (int i = 0; i < n; i++)
            spokesOf[i] = [];
        for (int i = 0; i < n; i++)
            if (hubOf[i] >= 0)
                spokesOf[hubOf[i]].Add(i);

        (float X, float Y) Centre(int id)
        {
            var (w, h) = size(id);
            return (placed[id].X + (w / 2f), placed[id].Y + (h / 2f));
        }

        void Put(int id, float cx, float cy, float radius, float angle)
        {
            var (w, h) = size(id);
            placed[id] = (MathF.Round(cx + (radius * MathF.Cos(angle)) - (w / 2f)), MathF.Round(cy + (radius * MathF.Sin(angle)) - (h / 2f)));
        }

        foreach (int hub in Enumerable.Range(0, n).Where(h => spokesOf[h].Count > 0 && fans[h] is not null).OrderBy(h => rank[h]).ThenBy(h => h))
        {
            float radius = fans[hub]!.Value.Radius;
            var (hx, hy) = Centre(hub);
            var ordered = spokesOf[hub].Where(s => constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            var free = spokesOf[hub].Where(s => !constrained[s]).OrderBy(s => rank[s]).ThenBy(s => s).ToList();
            float footprint = spokesOf[hub].Max(s => MathF.Max(size(s).W, size(s).H));
            float margin = footprint / radius / 2f;

            for (int i = 0; i < ordered.Count; i++)
                Put(ordered[i], hx, hy, radius, (MathF.PI / 2f) * (i + 1) / (ordered.Count + 1));

            if (free.Count == 0)
                continue;

            var busy = outgoing[hub].Concat(incoming[hub]).Distinct().OrderBy(m => m)
                .Where(m => m != hub && placed.ContainsKey(m) && hubOf[m] < 0)
                .Select(m =>
                {
                    var (mx, my) = Centre(m);
                    return MathF.Atan2(my - hy, mx - hx);
                })
                .ToList();
            if (ordered.Count > 0)
                busy.Add(MathF.PI / 4f);

            if (span(hub) == FanSpan.East)
            {
                busy.Add(-MathF.PI / 2f);
                busy.Add(MathF.PI / 2f);
                PlaceFree(free.Where(s => outgoing[hub].Contains(s)).ToList(), busy, 1);
                PlaceFree(free.Where(s => !outgoing[hub].Contains(s)).ToList(), busy, -1);
            }
            else
            {
                PlaceFree(free, busy, 0);
            }

            void PlaceFree(List<int> group, List<float> blocked, int side)
            {
                if (group.Count == 0)
                    return;

                if (blocked.Count == 0)
                {
                    for (int i = 0; i < group.Count; i++)
                        Put(group[i], hx, hy, radius, (-MathF.PI / 2f) + (2f * MathF.PI * i / group.Count));
                    return;
                }

                // Free arcs between consecutive blocked directions, each shortened by a spoke's
                // worth of angle at both ends, kept only on the side asked for.
                var sorted = blocked.OrderBy(a => a).ToList();
                var arcs = new List<(float Start, float Length)>();
                for (int i = 0; i < sorted.Count; i++)
                {
                    float start = sorted[i];
                    float length = (i + 1 < sorted.Count ? sorted[i + 1] : sorted[0] + (2f * MathF.PI)) - start;
                    float facing = MathF.Cos(start + (length / 2f));
                    if ((side > 0 && facing < 0f) || (side < 0 && facing > 0f))
                        continue;
                    arcs.Add((start, length));
                }

                if (arcs.Count == 0)
                    arcs.Add((side < 0 ? MathF.PI / 2f : -MathF.PI / 2f, MathF.PI));

                float total = arcs.Sum(a => a.Length);
                var share = arcs.Select(a => a.Length / total * group.Count).ToList();
                var count = share.Select(v => (int)MathF.Floor(v)).ToList();
                int left = group.Count - count.Sum();
                foreach (int i in Enumerable.Range(0, arcs.Count).OrderByDescending(i => share[i] - count[i]).ThenByDescending(i => arcs[i].Length).ThenBy(i => i).Take(left))
                    count[i]++;

                int next = 0;
                for (int i = 0; i < arcs.Count; i++)
                {
                    var (start, length) = arcs[i];
                    float usable = MathF.Max(length - (2f * margin), 0f);
                    for (int j = 0; j < count[i]; j++)
                        Put(group[next++], hx, hy, radius, start + margin + (usable * (j + 1) / (count[i] + 1)));
                }
            }
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicSimulationTests"`
Expected: 7 passed. Then `dotnet build-server shutdown`.

`LayRingPutsMembersOnACircleClockwiseFromTheTop`: angles −90°, 0°, 90°, 180° at radius 60 round (100, 100) give centres (100, 40), (160, 100), (100, 160), (40, 100); the top-left corners subtract half a 40 × 20 card. `RingRadiusFits…`: footprint 80, three members → 38.2 < spring 80; the box is 160 + 40 + 40 wide and 160 + 20 + 16 tall.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs
git commit -m "feat(layout): organic simulation, rings and spokes"
```

---

### Task 15: `OrganicTighten`

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicTighten.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicTightenTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `internal static void OrganicTighten.Run(Dictionary<int, (float X, float Y)> positions, Func<int, (float W, float H)> size, List<int>[] outgoing, IReadOnlyList<(int U, int V)> pairs, int[] rank, float columnGap, float rowGap, IReadOnlyList<List<int>>? clusters, int rounds)`; `internal static bool SegmentHitsCard((float X, float Y) a, (float X, float Y) b, (float X, float Y) card, (float W, float H) size)`.

**Implementer:** dcc-superpower-companions:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/OrganicTightenTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using static OrganicSubstructuresTests;

public class OrganicTightenTests
{
    private static (float W, float H) Size(int _) => (40f, 20f);

    private static int[] Rank(int n) => Enumerable.Range(0, n).ToArray();

    [Fact]
    public void PullsALinkedNodeCloserThroughFreeSpace()
    {
        var (o, _) = Adjacency(2, (0, 1));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (600f, 0f) };
        OrganicTighten.Run(at, Size, o, [], Rank(2), 40f, 16f, null, 6);
        Assert.True(at[1].X < 600f);
        Assert.True(at[1].X >= 80f - 0.01f, "never into the gap");
    }

    [Fact]
    public void NeverInvertsAnOrderedPair()
    {
        // 1 must sort after 0; pulling it toward 2 (above and left) would put it before 0.
        var (o, _) = Adjacency(3, (2, 1));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 100f), [1] = (300f, 100f), [2] = (0f, 0f) };
        OrganicTighten.Run(at, Size, o, [(0, 1)], Rank(3), 40f, 16f, null, 6);
        Assert.True(at[1].Y > at[0].Y || (at[1].Y == at[0].Y && at[1].X > at[0].X));
    }

    [Fact]
    public void AClusterMovesAsOnePiece()
    {
        var (o, _) = Adjacency(4, (0, 1), (2, 3), (1, 2));
        var at = new Dictionary<int, (float X, float Y)> { [0] = (0f, 0f), [1] = (80f, 0f), [2] = (600f, 0f), [3] = (680f, 0f) };
        OrganicTighten.Run(at, Size, o, [], Rank(4), 40f, 16f, [[2, 3]], 6);
        Assert.Equal(80f, at[3].X - at[2].X);
        Assert.True(at[2].X < 600f);
    }

    [Fact]
    public void SegmentHitsCard_IgnoresATouch()
    {
        Assert.True(OrganicTighten.SegmentHitsCard((0f, 10f), (100f, 10f), (30f, 0f), (40f, 20f)));
        Assert.False(OrganicTighten.SegmentHitsCard((0f, 20f), (100f, 20f), (30f, 0f), (40f, 20f)));
        Assert.False(OrganicTighten.SegmentHitsCard((0f, 0f), (20f, 0f), (30f, 0f), (40f, 20f)));
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicTightenTests"`
Expected: build error.

- [ ] **Step 3: Write `OrganicTighten`**

`src/Darkraise.Win32UI/Layout/Graph/OrganicTighten.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// The tightening pass the organic layout runs last. The cascade and the rings leave every
/// branch at arm's length; this pulls each node toward what it links to — and, faintly, toward
/// the middle of the drawing — as long as the picture gets no worse. Worse is a weighted sum: a
/// card over a card costs most, a link over a card next, a link crossing a link next, and link
/// length least, so a node moves closer to its neighbours only through space where nothing is
/// drawn. A candidate that would invert any ordered pair the node belongs to is never tried. A
/// cluster — a hub with its fan, a ring — moves as one piece. Incremental: only the moved node's
/// card and links are re-scored, so a candidate costs O(links + cards).
/// </summary>
internal static class OrganicTighten
{
    private const float OverlapCost = 100_000f;

    private const float OcclusionCost = 1_000f;

    private const float CrossingCost = 200f;

    private const float LengthCost = 1f;

    private const float GravityCost = 0.15f;

    internal static void Run(
        Dictionary<int, (float X, float Y)> positions,
        Func<int, (float W, float H)> size,
        List<int>[] outgoing,
        IReadOnlyList<(int U, int V)> pairs,
        int[] rank,
        float columnGap,
        float rowGap,
        IReadOnlyList<List<int>>? clusters,
        int rounds)
    {
        var ids = positions.Keys.OrderBy(id => rank[id]).ThenBy(id => id).ToList();
        int n = ids.Count;
        if (n < 2)
            return;

        var index = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++)
            index[ids[i]] = i;
        var px = new float[n];
        var py = new float[n];
        var w = new float[n];
        var h = new float[n];
        var cx = new float[n];
        var cy = new float[n];
        for (int i = 0; i < n; i++)
        {
            (px[i], py[i]) = positions[ids[i]];
            (w[i], h[i]) = size(ids[i]);
            cx[i] = px[i] + (w[i] / 2f);
            cy[i] = py[i] + (h[i] / 2f);
        }

        var linkA = new List<int>();
        var linkB = new List<int>();
        var incident = new List<int>[n];
        var neighbours = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            incident[i] = [];
            neighbours[i] = [];
        }

        foreach (int a in ids)
        {
            if (!index.TryGetValue(a, out int ia))
                continue;
            foreach (int b in outgoing[a])
            {
                if (a == b || !index.TryGetValue(b, out int ib))
                    continue;
                incident[ia].Add(linkA.Count);
                incident[ib].Add(linkA.Count);
                neighbours[ia].Add(ib);
                neighbours[ib].Add(ia);
                linkA.Add(ia);
                linkB.Add(ib);
            }
        }

        int m = linkA.Count;
        var la = linkA.ToArray();
        var lb = linkB.ToArray();

        var ordered = new List<(int U, int V)>[n];
        for (int i = 0; i < n; i++)
            ordered[i] = [];
        foreach (var (u, v) in pairs)
        {
            if (!index.TryGetValue(u, out int iu) || !index.TryGetValue(v, out int iv))
                continue;
            ordered[iu].Add((iu, iv));
            ordered[iv].Add((iu, iv));
        }

        var unitOf = new int[n];
        Array.Fill(unitOf, -1);
        var units = new List<int[]>();
        foreach (var cluster in clusters ?? [])
        {
            var members = cluster.Where(index.ContainsKey).Select(id => index[id]).Where(i => unitOf[i] < 0).OrderBy(i => i).ToArray();
            if (members.Length == 0)
                continue;
            foreach (int i in members)
                unitOf[i] = units.Count;
            units.Add(members);
        }

        for (int i = 0; i < n; i++)
        {
            if (unitOf[i] >= 0)
                continue;
            unitOf[i] = units.Count;
            units.Add([i]);
        }

        bool Sorted(int u, int v) => py[v] > py[u] || (py[v] == py[u] && px[v] > px[u]);

        bool Hits(int link, int card)
        {
            int a = la[link], b = lb[link];
            if (a == card || b == card)
                return false;
            float ax = cx[a], ay = cy[a], bx = cx[b], by = cy[b];
            float left = px[card], top = py[card], right = left + w[card], bottom = top + h[card];
            if (MathF.Max(ax, bx) <= left || MathF.Min(ax, bx) >= right || MathF.Max(ay, by) <= top || MathF.Min(ay, by) >= bottom)
                return false;
            return SegmentHitsCard((ax, ay), (bx, by), (px[card], py[card]), (w[card], h[card]));
        }

        bool Crosses(int link, int other)
        {
            int a = la[link], b = lb[link], c = la[other], d = lb[other];
            if (a == c || a == d || b == c || b == d)
                return false;
            if (MathF.Max(cx[a], cx[b]) < MathF.Min(cx[c], cx[d]) || MathF.Max(cx[c], cx[d]) < MathF.Min(cx[a], cx[b]))
                return false;
            if (MathF.Max(cy[a], cy[b]) < MathF.Min(cy[c], cy[d]) || MathF.Max(cy[c], cy[d]) < MathF.Min(cy[a], cy[b]))
                return false;
            return SegmentsCross((cx[a], cy[a]), (cx[b], cy[b]), (cx[c], cy[c]), (cx[d], cy[d]));
        }

        float Local(int i)
        {
            float cost = 0f;
            float x = px[i], y = py[i], wi = w[i], hi = h[i];
            for (int o = 0; o < n; o++)
            {
                if (o == i)
                    continue;
                if (x < px[o] + w[o] + columnGap && px[o] < x + wi + columnGap && y < py[o] + h[o] + rowGap && py[o] < y + hi + rowGap)
                    cost += OverlapCost;
            }

            foreach (int link in incident[i])
            {
                int a = la[link], b = lb[link];
                float dx = cx[a] - cx[b], dy = cy[a] - cy[b];
                cost += LengthCost * MathF.Sqrt((dx * dx) + (dy * dy));
                for (int o = 0; o < n; o++)
                    if (Hits(link, o))
                        cost += OcclusionCost;
                for (int j = 0; j < m; j++)
                    if (j != link && Crosses(link, j))
                        cost += CrossingCost;
            }

            for (int j = 0; j < m; j++)
                if (Hits(j, i))
                    cost += OcclusionCost;

            return cost;
        }

        void Move(int i, float sx, float sy)
        {
            px[i] += sx;
            py[i] += sy;
            cx[i] += sx;
            cy[i] += sy;
        }

        for (int round = 0; round < rounds; round++)
        {
            float gx = 0f, gy = 0f;
            for (int i = 0; i < n; i++)
            {
                gx += cx[i];
                gy += cy[i];
            }

            gx /= n;
            gy /= n;
            bool moved = false;

            foreach (var members in units)
            {
                float ucx = 0f, ucy = 0f;
                foreach (int i in members)
                {
                    ucx += cx[i];
                    ucy += cy[i];
                }

                ucx /= members.Length;
                ucy /= members.Length;

                float tx = 0f, ty = 0f;
                int outside = 0;
                foreach (int i in members)
                    foreach (int o in neighbours[i])
                        if (unitOf[o] != unitOf[i])
                        {
                            tx += cx[o];
                            ty += cy[o];
                            outside++;
                        }

                float dx = 0f, dy = 0f;
                if (outside > 0)
                {
                    dx = (tx / outside) - ucx;
                    dy = (ty / outside) - ucy;
                }

                float pull = MathF.Sqrt((dx * dx) + (dy * dy));
                float ggx = gx - ucx, ggy = gy - ucy;
                float gravity = MathF.Sqrt((ggx * ggx) + (ggy * ggy));
                float before = GravityCost * gravity * members.Length;
                foreach (int i in members)
                    before += Local(i);

                // Half way, a gap, and each axis alone, toward the neighbours; then toward the
                // middle, and straight up or across when the middle lies that way, so a piece
                // slides along an obstacle into free space. The first improvement wins.
                var candidates = new List<(float X, float Y)>(8);
                if (pull > 1f)
                {
                    candidates.Add((MathF.Round(dx / 2f), MathF.Round(dy / 2f)));
                    candidates.Add((MathF.Round(dx / pull * columnGap), MathF.Round(dy / pull * rowGap)));
                    candidates.Add((MathF.Round(dx / 2f), 0f));
                    candidates.Add((0f, MathF.Round(dy / 2f)));
                }

                if (gravity > 1f)
                {
                    candidates.Add((MathF.Round(ggx / gravity * columnGap), MathF.Round(ggy / gravity * rowGap)));
                    if (MathF.Abs(ggy) > rowGap)
                        candidates.Add((0f, ggy < 0f ? -rowGap : rowGap));
                    if (MathF.Abs(ggx) > columnGap)
                        candidates.Add((ggx < 0f ? -columnGap : columnGap, 0f));
                }

                foreach (var (sx, sy) in candidates)
                {
                    if (sx == 0f && sy == 0f)
                        continue;
                    bool inside = true;
                    foreach (int i in members)
                        if (px[i] + sx < 0f || py[i] + sy < 0f)
                            inside = false;
                    if (!inside)
                        continue;

                    foreach (int i in members)
                        Move(i, sx, sy);

                    bool sorted = true;
                    foreach (int i in members)
                        foreach (var (u, v) in ordered[i])
                            if (!Sorted(u, v))
                                sorted = false;

                    if (sorted)
                    {
                        float ncx = ucx + sx, ncy = ucy + sy;
                        float after = GravityCost * MathF.Sqrt(((gx - ncx) * (gx - ncx)) + ((gy - ncy) * (gy - ncy))) * members.Length;
                        foreach (int i in members)
                            after += Local(i);
                        if (after < before - 0.5f)
                        {
                            moved = true;
                            break;
                        }
                    }

                    foreach (int i in members)
                        Move(i, -sx, -sy);
                }
            }

            if (!moved)
                break;
        }

        for (int i = 0; i < n; i++)
            positions[ids[i]] = (px[i], py[i]);
    }

    /// <summary>Whether a segment passes through a card's box (touching an edge does not count).</summary>
    internal static bool SegmentHitsCard((float X, float Y) a, (float X, float Y) b, (float X, float Y) card, (float W, float H) size)
    {
        float left = card.X, top = card.Y, right = card.X + size.W, bottom = card.Y + size.H;
        float t0 = 0f, t1 = 1f;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - left), (dx, right - a.X), (-dy, a.Y - top), (dy, bottom - a.Y) })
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

    private static bool SegmentsCross((float X, float Y) a, (float X, float Y) b, (float X, float Y) c, (float X, float Y) d)
    {
        static float Side((float X, float Y) p, (float X, float Y) q, (float X, float Y) r) => ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
        float d1 = Side(a, b, c), d2 = Side(a, b, d), d3 = Side(c, d, a), d4 = Side(c, d, b);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicTightenTests"`
Expected: 4 passed. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicTighten.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicTightenTests.cs
git commit -m "feat(layout): organic tightening pass"
```

---

### Task 16: `OrganicLayout` — the pipeline, property and timing tests

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/LayoutTestGraphs.cs` (add `Clustered`)
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs` (Organic in `Styles`, an Organic timing gate)
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: Tasks 10–15.
- Produces: `public sealed class OrganicLayout : IGraphLayout { public OrganicLayoutOptions Options { get; init; } = new(); }`; `LayoutTestGraphs.Clustered(int seed, int components, int nodesPer, int edgesPer, int constraintsPer)`.

**Implementer:** dcc-superpower-companions:impl-opus-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicLayoutTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static GraphPoint Centre(LayoutResult r, string id) => new(r.Positions[id].X + 20f, r.Positions[id].Y + 10f);

    private static float Distance(GraphPoint a, GraphPoint b) => MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    [Fact]
    public void AChainCascadesIntoARow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new OrganicLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(result.Positions["a"].Y, result.Positions["b"].Y);
        Assert.Equal(result.Positions["b"].Y, result.Positions["c"].Y);
        Assert.True(result.Positions["a"].X < result.Positions["b"].X && result.Positions["b"].X < result.Positions["c"].X);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void AStarPutsItsLeavesOnACircleRoundTheHub()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        var hub = Centre(result, "h");
        var radii = Enumerable.Range(0, 6).Select(i => Distance(hub, Centre(result, $"l{i}"))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() >= 60f);
        // All round: leaves on both sides of the hub.
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X < hub.X);
        Assert.Contains(Enumerable.Range(0, 6), i => Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void AnEastHubKeepsItsLeavesToTheRight()
    {
        var nodes = new List<LayoutNode> { Node("h") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 4; i++)
        {
            nodes.Add(Node($"l{i}"));
            edges.Add(new("h", $"l{i}"));
        }

        var result = new OrganicLayout { Options = new() { FanOf = id => id == "h" ? FanSpan.East : FanSpan.Full } }.Compute(new LayoutGraph(nodes, edges));
        var hub = Centre(result, "h");
        for (int i = 0; i < 4; i++)
            Assert.True(Centre(result, $"l{i}").X > hub.X);
    }

    [Fact]
    public void ACycleOpensAsARing()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]);
        var result = new OrganicLayout().Compute(graph);
        var centre = new GraphPoint(
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).X),
            new[] { "a", "b", "c", "d" }.Average(id => Centre(result, id).Y));
        var radii = new[] { "a", "b", "c", "d" }.Select(id => Distance(centre, Centre(result, id))).ToList();
        Assert.True(radii.Max() - radii.Min() < 3f, string.Join(", ", radii));
        Assert.True(radii.Min() > 40f);
    }

    [Fact]
    public void ConstrainedSpokesSortInRankOrder()
    {
        var nodes = new List<LayoutNode> { Node("h"), Node("s0"), Node("s1"), Node("s2") };
        var edges = new List<LayoutEdge> { new("h", "s0"), new("h", "s1"), new("h", "s2") };
        var constraints = new List<LayoutOrderConstraint> { new("s0", "s1"), new("s1", "s2") };
        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges, constraints));
        Assert.True(result.Applied);
        Assert.True(HierarchicalLayoutTests.Holds(new LayoutGraph(nodes, edges, constraints), result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ADeepChainFoldsInsteadOfRunningOff()
    {
        var nodes = new List<LayoutNode>();
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 40; i++)
        {
            nodes.Add(Node($"n{i}"));
            if (i > 0)
                edges.Add(new($"n{i - 1}", $"n{i}"));
        }

        var result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.True(result.Applied);
        Assert.True(result.Metrics.Width < 40 * 80f, $"width {result.Metrics.Width}");
        Assert.True(result.Metrics.Height > 20f);
    }

    [Fact]
    public void AttachedNodesRideAlongAndCountAsFootprint()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), new LayoutNode("tag", new GraphSize(30f, 16f), "a", new GraphPoint(48f, 0f))],
            [new("a", "b")]);
        var result = new OrganicLayout().Compute(graph);
        Assert.False(result.Positions.ContainsKey("tag"));
        Assert.True(result.Positions["b"].X >= result.Positions["a"].X + 78f + 40f - 0.01f);
    }

    [Fact]
    public void StraightStyleLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new OrganicLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.Equal(0, result.Metrics.Occlusions);
    }
}
```

Add to `LayoutTestGraphs`:

```csharp
    /// <summary>Script-shaped: many small components with local links, constraints inside a
    /// component from a lower index to a higher one, ids <c>k{c}_{i}</c>.</summary>
    internal static LayoutGraph Clustered(int seed, int components, int nodesPer, int edgesPer, int constraintsPer)
    {
        var random = new Random(seed);
        var nodes = new List<LayoutNode>(components * nodesPer);
        var edges = new List<LayoutEdge>();
        var constraints = new List<LayoutOrderConstraint>();
        for (int c = 0; c < components; c++)
        {
            for (int i = 0; i < nodesPer; i++)
                nodes.Add(new LayoutNode($"k{c}_{i}", new GraphSize(40f + random.Next(80), 20f + random.Next(40))));

            var seen = new HashSet<(int, int)>();
            int made = 0;
            while (made < edgesPer)
            {
                int u = random.Next(nodesPer);
                int v = Math.Min(nodesPer - 1, u + 1 + random.Next(4));
                if (u != v && seen.Add((u, v)))
                {
                    edges.Add(new LayoutEdge($"k{c}_{u}", $"k{c}_{v}"));
                    made++;
                }
            }

            var seenConstraints = new HashSet<(int, int)>();
            int pinned = 0;
            while (pinned < constraintsPer)
            {
                int u = random.Next(nodesPer);
                int v = random.Next(nodesPer);
                if (u < v && seenConstraints.Add((u, v)))
                {
                    constraints.Add(new LayoutOrderConstraint($"k{c}_{u}", $"k{c}_{v}"));
                    pinned++;
                }
            }
        }

        return new LayoutGraph(nodes, edges, constraints);
    }
```

In `LayoutPropertyTests.Styles()` add:

```csharp
        yield return ["organic", new OrganicLayout()];
        yield return ["organic-straight", new OrganicLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }];
        yield return ["component-organic", new ComponentLayout { Inner = new OrganicLayout() }];
```

and a new gate at the end of the class:

```csharp
    [Fact]
    public void OrganicOnAScriptShapedGraphStaysWithinBudget()
    {
        // 60 components of 21 nodes: 1,260 cards, 1,500 local edges, a few constraints each.
        var clustered = LayoutTestGraphs.Clustered(42, 60, 21, 25, 3);
        var style = new ComponentLayout { Inner = new OrganicLayout() };
        style.Compute(clustered);   // warm-up: JIT
        long best = long.MaxValue;
        LayoutResult result = null!;
        for (int run = 0; run < 3; run++)
        {
            var clock = Stopwatch.StartNew();
            result = style.Compute(clustered);
            clock.Stop();
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }

        output.WriteLine($"organic, 60 × 21 nodes: best of 3 = {best} ms, crossings={result.Metrics.Crossings}, occlusions={result.Metrics.Occlusions}, repaired={result.Metrics.Repaired}");
        Assert.True(result.Applied);
        // Spec §11 budgets 300 ms in Debug; the gate trips at three times that.
        Assert.True(best < 900, $"took {best} ms");

        // One 1,250-node component is what the force path was never meant for; logged only.
        var single = LayoutTestGraphs.Random(42, 1250, 1500, 300, 0, span: 12);
        var stressClock = Stopwatch.StartNew();
        var stress = style.Compute(single);
        stressClock.Stop();
        output.WriteLine($"organic, one 1,250-node component: {stressClock.ElapsedMilliseconds} ms, applied={stress.Applied}");
    }
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicLayoutTests"`
Expected: build error — `OrganicLayout` does not exist.

- [ ] **Step 3: Write `OrganicLayout`**

`src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`:

```csharp
namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The organic layout: spokes sit out the placement and go on a circle round their hub afterwards;
/// what is left — the core — has every loop condensed to one node and is drawn as a cascade
/// (root at the left, children stacked beside it) when it is shallow enough, or through a force
/// simulation that folds long chains when it is not; loops open as rings in the slot the core
/// gave them; a tightening pass pulls everything together through free space; the float order
/// repair runs last and reports through <see cref="LayoutMetrics.Repaired"/>. Run it inside a
/// <see cref="ComponentLayout"/> for a graph of many components. Deterministic: no randomness,
/// ids always in list order.
/// </summary>
public sealed class OrganicLayout : IGraphLayout
{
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
        FanSpan Span(int i) => Options.FanOf?.Invoke(anchors[i].Id) ?? FanSpan.Full;
        (float W, float H) SizeOf(int i) => (w[i], h[i]);

        // Only a hub that fans all round takes spokes; an east hub's leaves cascade like the rest.
        var hubOf = OrganicSubstructures.Spokes(n, outgoing, incoming);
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
        var depthC = OrganicSubstructures.Depths(condensedIds, condensed.Outgoing, condensed.Rank);

        Dictionary<int, (float X, float Y)> placed;
        if (depthC.Values.Max() <= Options.FoldDepth)
        {
            (float W, float H) FootprintC(int node) =>
                condensed.Members[node].Count == 1
                    ? Footprint(condensed.Members[node][0])
                    : OrganicSimulation.RingBox(OrganicSubstructures.RingOrder(condensed.Members[node], outgoing), Footprint, columnGap, rowGap, spring);
            var pinnedC = condensedIds.Where(node => condensed.Members[node].Any(m => constrained[m])).ToHashSet();
            float channels = Options.EdgeStyle == LayoutEdgeStyle.Orthogonal ? Options.EdgeSpacing : 0f;
            var placedC = OrganicCascade.Place(condensedIds, condensed.Outgoing, condensed.Incoming, condensed.Rank, depthC, FootprintC, columnGap, rowGap, channels, pinnedC);
            placed = new Dictionary<int, (float X, float Y)>(core.Count);
            foreach (int node in condensedIds)
            {
                var members = condensed.Members[node];
                if (members.Count == 1)
                {
                    placed[members[0]] = placedC[node];
                    continue;
                }

                var order = OrganicSubstructures.RingOrder(members, outgoing);
                var (bw, bh) = FootprintC(node);
                OrganicSimulation.LayRing(placed, order, placedC[node].X + (bw / 2f), placedC[node].Y + (bh / 2f), OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
            }
        }
        else
        {
            var depth = OrganicSubstructures.Depths(core, outgoing, rank);
            float rowStep = core.Max(i => Footprint(i).H) + (rowGap * 2f);
            placed = OrganicSimulation.Simulate(core, outgoing, rank, spring, repulsion, depth, rowStep, Options.FoldColumns);
            OrganicSimulation.Separate(placed, rank, Footprint, columnGap, rowGap);
            OrganicSimulation.Compact(placed, rank, Footprint, columnGap, rowGap);

            // Rings go on after the shrink-wrap: it packs whatever it is given, and a circle packed is a blob.
            foreach (var loop in loops)
            {
                var order = OrganicSubstructures.RingOrder(loop, outgoing);
                float cx = order.Average(i => placed[i].X + (Footprint(i).W / 2f));
                float cy = order.Average(i => placed[i].Y + (Footprint(i).H / 2f));
                OrganicSimulation.LayRing(placed, order, cx, cy, OrganicSimulation.RingRadius(order, Footprint, columnGap, spring), Footprint);
            }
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

        float minX = placed.Values.Min(p => p.X);
        float minY = placed.Values.Min(p => p.Y);
        foreach (int i in Enumerable.Range(0, n))
            placed[i] = (placed[i].X - minX, placed[i].Y - minY);

        var clusters = new List<List<int>>(loops);
        for (int hub = 0; hub < n; hub++)
        {
            if (fans[hub] is null)
                continue;
            var group = Enumerable.Range(0, n).Where(i => hubOf[i] == hub).ToList();
            group.Add(hub);
            clusters.Add(group);
        }

        OrganicTighten.Run(placed, SizeOf, outgoing, pairs, rank, columnGap, rowGap, clusters, Options.TightenRounds);

        for (int i = 0; i < n; i++)
            positions[anchors[i].Id] = new GraphPoint(placed[i].X - boxX[i], placed[i].Y - boxY[i]);

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(graph, positions, true, Options.NodeSpacing, Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f, StraightOcclusionPass.DefaultPasses);

        var rankIds = anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rankIds, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the organic layout.");
        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, repaired, true, Options.EdgeStyle));
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug --filter "FullyQualifiedName~OrganicLayoutTests|FullyQualifiedName~LayoutPropertyTests" --logger "console;verbosity=detailed"`
Expected: 8 + the property tests (now over ten styles) pass; the two Organic timing lines print. Record both in the ledger. Then `dotnet build-server shutdown`.

If `AStarPutsItsLeavesOnACircle` fails on the radius spread: `Separate` after `PlaceSpokes` moved a leaf off the ring because two leaves overlapped — the fan radius must fit six spokes of footprint 80 (=40+40) round the circle: `(6 + 0) × 80 / 2π = 76 < spring 80`, so radius 80 and a circumference of 503 hold six cards 80 apart; check `Fans` used `free + busy` with `busy = 0` (a hub with no core neighbours).

If `ADeepChainFolds` fails on width: a 40-node chain condensed has depth 39 > `FoldDepth` 16 → simulation with folds every 8 → five fold rows; width well under 3,200.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutTestGraphs.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs
git commit -m "feat(layout): organic layout"
```

---
### Task 17: Demo page — Organic, edge style, router toggles

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs`

**Interfaces:**
- Consumes: `OrganicLayout`, `LayoutEdgeStyle`, `NodeGraph.RouteAroundObstacles`, `BundleFanIn`, `EnsureEdgesRouted`, `LastRoutingMetrics`.
- Produces: the "Graph layout" page with an Organic style, an edge-style chooser that sets both the layout option and the canvas routing, two router toggles, and the routing numbers on the status line.

**Implementer:** dcc-superpower-companions:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Edit the demo**

Replace the `StyleNames` array and the body of `Build` with:

```csharp
    private static readonly string[] StyleNames = ["Hierarchical (left to right)", "Hierarchical (top to bottom)", "Tree (layered)", "Tree (compact)", "Organic"];

    private static readonly string[] EdgeStyleNames = ["Orthogonal", "Straight", "Curved"];

    public static Control Build()
    {
        var graph = new NodeGraph
        {
            Background = GraphBackground.Dots,
            ShowMinimap = false,
            ShowZoomControls = true,
            FitViewOnLoad = true,
            SpreadStepEdges = true,
            RouteAroundObstacles = true,
        };

        var sample = new ComboBox { Width = 200 };
        sample.Items.AddRange(SampleNames);
        sample.SelectedIndex = 0;

        var style = new ComboBox { Width = 220 };
        style.Items.AddRange(StyleNames);
        style.SelectedIndex = 0;

        var edgeStyle = new ComboBox { Width = 140 };
        edgeStyle.Items.AddRange(EdgeStyleNames);
        edgeStyle.SelectedIndex = 0;

        var pack = new CheckBox { Text = "Pack components", IsChecked = true };
        var route = new CheckBox { Text = "Route around obstacles", IsChecked = true };
        var bundle = new CheckBox { Text = "Bundle fan-in", IsChecked = false };
        var metrics = new Label { Text = "", FontSizeKind = FontSize.Sm };
        var apply = new Button { Text = "Apply layout", Icon = IconKind.LayoutGrid, Size = ButtonSize.Sm, Variant = ButtonVariant.Secondary };

        LayoutEdgeStyle EdgeStyle() => edgeStyle.SelectedIndex switch
        {
            1 => LayoutEdgeStyle.Straight,
            2 => LayoutEdgeStyle.Curved,
            _ => LayoutEdgeStyle.Orthogonal,
        };

        GraphEdgeRouting Routing() => EdgeStyle() switch
        {
            LayoutEdgeStyle.Straight => GraphEdgeRouting.Straight,
            LayoutEdgeStyle.Curved => GraphEdgeRouting.Bezier,
            _ => GraphEdgeRouting.SmoothStep,
        };

        void Restyle()
        {
            var routing = Routing();
            foreach (var edge in graph.Edges)
                edge.Routing = routing;
        }

        void ShowMetrics(LayoutResult? result)
        {
            string text = result is null ? "" : result.Applied
                ? $"{result.Metrics.Crossings} crossings · {result.Metrics.StraightCrossings} straight · {result.Metrics.Occlusions} under cards · {result.Metrics.Width:0} × {result.Metrics.Height:0} · edges {result.Metrics.EdgeLength:0} · repaired {result.Metrics.Repaired}"
                : result.Refusal!;
            graph.EnsureEdgesRouted();
            if (graph.LastRoutingMetrics is { } routed)
                text += $"{(text.Length > 0 ? " · " : "")}drawn: {routed.Searched} searched · {routed.Occluded} occluded · {routed.Crossings} crossings · {routed.Bends} bends · {routed.ElapsedMs} ms";
            metrics.Text = text;
        }

        void Load(int index)
        {
            graph.Edges.Clear();
            graph.Nodes.Clear();
            Samples[Math.Clamp(index, 0, Samples.Length - 1)](graph);
            Restyle();
            ShowMetrics(null);
            graph.FitView();
        }

        void Apply()
        {
            var edges = EdgeStyle();
            IGraphLayout inner = style.SelectedIndex switch
            {
                1 => new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom, EdgeStyle = edges } },
                2 => new TreeLayout { Options = new() { EdgeStyle = edges } },
                3 => new TreeLayout { Options = new() { Placer = TreePlacer.Compact, EdgeStyle = edges } },
                4 => new OrganicLayout { Options = new() { EdgeStyle = edges } },
                _ => new HierarchicalLayout { Options = new() { EdgeStyle = edges } },
            };
            IGraphLayout layout = pack.IsChecked ? new ComponentLayout { Inner = inner } : inner;
            var result = graph.ApplyLayout(layout);
            ShowMetrics(result);
            graph.FitView();
        }

        sample.SelectionChanged += Load;
        edgeStyle.SelectionChanged += _ =>
        {
            Restyle();
            ShowMetrics(null);
        };
        route.CheckedChanged += on =>
        {
            graph.RouteAroundObstacles = on;
            ShowMetrics(null);
        };
        bundle.CheckedChanged += on =>
        {
            graph.BundleFanIn = on;
            ShowMetrics(null);
        };
        apply.Click += Apply;
        Load(0);

        // Two rows inside a Box, as the editor page does: a bare Inline docked at the top takes the
        // whole height in this shell, and one row does not fit the width the shell leaves.
        var choosers = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        choosers.Add(new Label { Text = "Graph layout", FontSizeKind = FontSize.Lg, FontWeight = 700 });
        choosers.Add(new Divider { Orientation = Orientation.Vertical });
        choosers.Add(sample);
        choosers.Add(style);
        choosers.Add(edgeStyle);

        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        actions.Add(pack);
        actions.Add(route);
        actions.Add(bundle);
        actions.Add(apply);
        actions.Add(metrics);

        var rows = new LPC.Stack { Gap = LPC.StackGap.Xs };
        rows.Add(choosers);
        rows.Add(actions);

        var header = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        header.Add(rows);

        return View.DockPanel().Dock(header, DockPosition.Top).Fill(graph).Build();
    }
```

The sample builders (`Add`, `Link`, `Flow`, `Tree`, `CyclesAndFans`, `Components`, `Attachments`) are unchanged; `Link` still creates edges as `SmoothStep`, which `Restyle()` overrides after every load.

- [ ] **Step 2: Build and verify by hand**

Run: `dotnet build samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj -c Debug`
Expected: 0 errors.

Run the demo (`dotnet run --project samples/Darkraise.Win32UIDemo -c Debug` in the background, capture the PID, kill it when done), open **Graph layout** under the Graph category, and check: the "Cycles and fans" sample with Organic shows the three-node cycle as a ring and the six targets fanned; the "Flow with long edges" sample with Hierarchical and Route around obstacles on shows no edge under a card and the status line ends with `drawn: … occluded`; switching the edge style to Straight redraws the edges straight and Apply moves cards off the lines; Bundle fan-in merges the six edges into each target on "Cycles and fans"; dragging a card shows the plain path for its edges until the drop, then the rerouted picture. Record the observations in the ledger. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs
git commit -m "feat(demo): organic, edge style and router toggles"
```

---

## Plan self-review

- **Spec coverage.** §4.1 public surface: Task 7. §4.2 steps 1–2 (obstacles, corridors, adjacency, ports): Tasks 1–2. Step 3 (fast path) and step 4 (search): Task 4. Step 5 (lanes, shared helper): Tasks 3 and 5. Step 6 (bundling): Task 6. Step 7 (emit, crossings, bends): Task 4. §4.3 invalidation, including the out-of-gesture `SetPosition` rule, keyboard nudge (via `SetPosition`), resize, add/remove, visibility, `OnEdgeChanged`, `Visible` notification (it does notify: `GraphNode.Visible` calls `OnNodeVisibilityChanged`): Task 8. §4.4 budget: Task 9. §5 Organic — substructures (Task 12), cascade (Task 13), simulation, rings, spokes (Task 14), tighten (Task 15), pipeline, repair, `FanOf`, deep-core fold (Task 16). §6 edge style — enum and options, Tree gaps, counter modes (Task 10), straight/curved occlusion pass in Hierarchical and Tree (Task 11) and Organic (Task 16), cascade channel gaps (Task 13). §7 demo: Task 17. §11 tests: each task's; property tests across styles and the Organic timing gate in Task 16; the router timing on a grid and a jittered grid in Task 9. §8 (modder) is the separate modder plan.
- **Spec corrections carried in this plan** (to be reflected in the spec's next revision): the router margin is `CorridorMargin = 6f`, not `ChannelMargin`; a port turns into a neighbouring cell when the port's coordinate lies anywhere inside that cell's run extent (the grown obstacles already carry the margin), not a margin inside it; two edges leaving one port share their port run — distinct lanes are guaranteed for interior runs; the tightening pass's band-level `Gather` is not ported — `ComponentLayout`'s shelf packing is where bands meet; the counter treats `Curved` as `Straight`.
- **Placeholder scan.** No TBD/TODO; every code step carries the code; every named type is defined in a task; Task 4's provisional `AssignLanes`/`Bundle` are complete methods that Tasks 5–6 replace in full.
- **Type consistency.** `CorridorMap.Cell(Rect, Vertical)`, `CellAt(p, vertical)`, `CellOfRun`, `SegmentHitsObstacle(a, b, skipA, skipB)`, `PortCell`, `HoldsCoordinate`, `Overlap`, `Adjacent` — used identically in Tasks 1, 2, 4, 5, 6, 7. `LaneSpacing.Lane(Fixed, Preferred, UsableLo, UsableHi)` and `Assign(lanes, lo, hi, spacing)` — Tasks 3 and 5. `CorridorRouter.Request/Route/Result/Run/Plan` — Tasks 4–7. `EdgeRoutingMetrics(Routed, Searched, Occluded, Crossings, Bends, ElapsedMs)` — Tasks 4, 7, 9, 17. `NodeGraph.RouteAroundObstacles/BundleFanIn/LastRoutingMetrics/EnsureEdgesRouted/CorridorBuildCountForTests/InvalidateEdgeGeometryAround` — Tasks 7, 8, 9, 17. `LayoutEdgeStyle` and `EdgeStyle`/`EdgeSpacing` on the three option records — Tasks 10, 11, 12, 16, 17. `OrganicSubstructures.Spokes/Fans/Fan/StronglyConnected/Condense/Condensation/RingOrder/Depths` — Tasks 12, 14, 16. `OrganicCascade.Place(..., columnGap, rowGap, edgeSpacing, pinned)` — Tasks 13, 16. `OrganicSimulation.Simulate/Separate/Compact/RingRadius/RingBox/LayRing/PlaceSpokes` — Tasks 14, 16. `OrganicTighten.Run(positions, size, outgoing, pairs, rank, columnGap, rowGap, clusters, rounds)` — Tasks 15, 16. `StraightOcclusionPass.Run(graph, positions, leftToRight, nodeSpacing, clearance, passes)` and `DefaultPasses` — Tasks 11, 16. `LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, style)` — Tasks 10, 11, 16.
- **Rule S.** Every task's `files + spec + coupling ≤ 3` and no task scores 3 on spec; totals: T1 2, T2 1, T3 2, T4 4, T5 2, T6 1, T7 3, T8 5, T9 1, T10 3, T11 3, T12 2, T13 3, T14 3, T15 2, T16 4, T17 1 — each maps to its named implementer in `reference/ladder.md`'s table.

## Execution ledger (2026-08-26, branch `feat/nodegraph-spec4b-routing`)

All 17 tasks executed inline. Baseline before Task 1: 11,084 passed / 3 failed / 1 skipped; after Task 17: **11,188 passed / 3 failed / 1 skipped** (+104 tests), the three failures the pre-existing `CalendarRangeFocusTests` trio. Library and demo build with 0 errors and no warning from a new file. Departures from the plan as written:

- **`CorridorRouter.Route` is `Compute`** — the method name collided with the `Route` record (CS0102); the plan was updated in place (`docs(nodegraph): router entry point is Compute`).
- **`CorridorMap.OuterPadding` carries `[ThemeExempt]`** — DRUI020 fires on any literal in `Controls/`, the plan's constant had none.
- **Three fan-in fixtures moved their target off every source row** (`CorridorRouterTests.BundlingMerges…`, `NodeGraphCorridorRoutingTests.TheRouterWinsOverSpreadStepEdges` and `BundleFanIn_MergesTheLastRun`): an aligned pair is one straight run with no vertical to compare, so the plan's fixtures asserted on `NaN`.
- **Task 8 review (Fable, dispatched after the commit) found two contract breaks and three smaller items, fixed in `fix(nodegraph): route cache survives only what leaves geometry alone`:** a same-id node replacement kept stale routes (`OnNodeReplaced` now goes through `InvalidateEdgeGeometryAround`); a drag or resize back to its origin kept a map built mid-gesture (the drop and the resize end now invalidate unconditionally when the router is on); marker and label edits rebuilt every route (new `NodeGraph.OnEdgeDecorated` evicts one edge's paint only; `GraphEdge.MarkerStart/MarkerEnd/Label` call it); `BuildStepChannels` grouped edges the router had placed (they are skipped when the routes exist, and `StepChannelFor` yields to the router only for edges it actually routed — a walled-in edge keeps a step channel); Escape on a bare press dropped the cache (guarded by `wasDragging`). Four tests added: node replacement, return-to-origin drag with a null cache at press, a descendant riding along, marker/label edits. Verified correct by the review: no per-mouse-move rebuild, descendants via `ParentOf`, ordering of the drop's invalidation before `NodeDragCompleted`, `OnNodeRemoved` after the edge cascade.
- **`EdgeStyleTests.TheCounterMeasuresStraightSegmentsInStraightMode`** asserted the step path is longer than the straight line; it is shorter (edge to edge, 120 against centre to centre, 160). The test now pins both numbers.
- **`TreeLayoutTests.CompactPlacerPutsAWideFanInAGrid`** moved from 80 to 96 as the plan anticipated: six orthogonal edges into the grid widen its gap to 56.
- **Cascade tests** — the join's row is not the parents' mean after the later centring and column-push passes, and the join pass can invert siblings whether pinned or not (the order repair, not the cascade, guarantees a constrained pair); the two tests assert what the port promises: the join sits between its parents, free siblings reorder toward what they link to, pinned ones give a different picture.
- **`OrganicSimulationTests.LayRing`** expected the top member at `y = 20`; the top-left corner is `40 − 10 = 30`.
- **Default fan rule** — with `FanOf` null the spec fans every hub all round, which stands a chain of three on end (its middle is a hub with one spoke each side). `OrganicLayout` now fans a hub all round only when its spokes all lead the same way (a star) and cascades a hub with spokes on both sides of the flow; a consumer's `FanOf` overrides. The spec's §5 sentence "null: every hub fans all round" is superseded by this rule.
- **Timing** — router (Task 9): 106 ms aligned, 109 ms jittered, best of three including geometry, 795 of 1,200 edges searched, 0 occluded, gate 300 ms. Organic (Task 16): 181–235 ms on the 60 × 21 clustered graph (crossings 379, occlusions 303–308, repaired 0), gate 900 ms; one 1,250-node component 6.7–6.9 s, logged only.
- **Demo (Task 17)** — builds; launched and running after eight seconds without an exception, then killed. The hands-on checks in Step 2 (ring on "Cycles and fans", no edge under a card on "Flow", straight redraw, bundling, drag-and-drop reroute) were not performed in this session and are left to the owner.
- **After the plan (`25e6d586`)** — `CorridorMargin` became a public property (default 6, floor 0.5, setter drops the routes): the modder's corpus showed thousands of walled-in links at Normal density (gaps 16 × 8 against a 6-unit margin), i.e. the router falling back to the plain path almost everywhere; the modder now sets a quarter of its smaller gap. Spec §4.1/§4.2 amended.

## After the plan — tightening keeps the cascade's columns (2026-08-26, branch `feat/organic-tighten-columns`)

The ledger's adjacent finding — the tightening pass folding a cascade into one column — had a located cause: `OrganicTighten` scores link length isotropically and its "half way toward the neighbours" candidate moves in both axes, so a child stacked beside its parent (centre distance about a card width plus the column gap) scores better directly under it (a card height plus the row gap), and only the band within one gap of the parent was forbidden. Fix (`b1d1b121`): a link whose ends arrive a column apart — source right edge plus `LayerSpacing` at or before the target's left, or the mirror for a folded chain — is a *flow link* fixed from the geometry the pass is given; a candidate that brings its ends closer than that or flips it is rejected next to the order check. Links inside one cluster are exempt (they move as a unit). Tests: `OrganicTightenTests.AStackedCascadeKeepsItsColumns`, `AFoldedLinkKeepsItsMirroredDirection`, `OrganicLayoutTests.TighteningKeepsTheCascadesColumns` (a 16-card cascade that folded before). Suite 11,190 passed / 3 pre-existing CalendarRangeFocusTests failures / 1 skipped; `NodeGraphResizeTests.WheelZoomMidResize_FromStillReportsThePressSize` and `ClipboardTests.SetHtml_ReturnsTrue_AndRoundTripsThroughRealClipboard` failed in the full run and passed alone (order-dependent, not layout).

## After the plan — the gather pass (2026-08-26, branch `feat/organic-gather`)

`OrganicGather` (`604b2ddf`, fixed in `f04ed6b9`) runs between the spoke placement and the tightening pass: every unit — a hub with its fan, a ring, a lone card — slides rigidly toward the units it links to, first along X then Y, until one of its cards is two gaps (`Clearance = 2`) from another unit's card; a candidate that inverts an order pair or a flow link is halved up to four times then skipped; eight sweeps in rank order. A card already inside the clearance ahead of the move blocks outright (the first cut skipped it as a negative distance and slid units through each other — the modder corpus caught it as walled-in links). One gap was measured and rejected: it walls the router in between a fan and its neighbour. `EdgeRoutingMetrics` gains `OccludedEdges` and `WalledIn` (init properties, value equality) for that kind of diagnosis. Tests: `OrganicGatherTests` (rigid units to two gaps, Y closing, order and flow kept, inside-clearance blocker, lone unit), `OrganicLayoutTests.TwoLinkedHubsSitAGapApartNotTwoRadii`. Suite 11,196 passed / 3 Calendar failures / 1 skipped, plus `ClipboardTests.SetHtml` and assorted input-state tests that fail only while the machine's keyboard and mouse are in use and pass alone. Modder result: Organic corpus area −11.5 %, drawn occluded 21 → 27, drawn crossings 1,102 → 1,425.
