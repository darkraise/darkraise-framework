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
/// merge when asked, and every route comes back as an axis-aligned polyline in semantic order with
/// ordinal id as the stable tie-breaker.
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
    )
    {
        internal int Order { get; init; } = int.MaxValue;
    }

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

        var ordered = requests.OrderBy(r => r.Order).ThenBy(r => r.EdgeId, StringComparer.Ordinal).ToList();
        var uses = new int[map.Cells.Count];
        var plans = new List<Plan>(ordered.Count);
        int searched = 0,
            occluded = 0;
        var occludedIds = new List<string>();
        var walledIn = new List<string>();
        foreach (var request in ordered)
        {
            var plain = SmoothStepEdgeRouter.Polyline(
                new EdgeRouteContext(request.Source, request.SourceSide, request.Target, request.TargetSide)
            );
            var plan = new Plan { Request = request, Plain = plain };
            int c0 = map.PortCell(request.Source, request.SourceSide, request.SourceObstacle);
            int ck = map.PortCell(request.Target, request.TargetSide, request.TargetObstacle);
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
                occludedIds.Add(request.EdgeId);
                if (c0 < 0 || ck < 0)
                    walledIn.Add(request.EdgeId);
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
        return new Result(
            routes,
            new EdgeRoutingMetrics(ordered.Count, searched, occluded, crossings, bends, 0)
            {
                OccludedEdges = occludedIds,
                WalledIn = walledIn,
            }
        );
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
                runs.Add(
                    new Run
                    {
                        Cell = first ? c0 : ck,
                        Vertical = vertical,
                        Fixed = fixedAt,
                    }
                );
                continue;
            }

            int cell = map.CellOfRun(a, b);
            if (cell < 0)
                return false;
            runs.Add(
                new Run
                {
                    Cell = cell,
                    Vertical = vertical,
                    Preferred = vertical ? a.X : a.Y,
                }
            );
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
            float lo,
                hi;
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
        int lo = 0,
            hi = list.Count - 1;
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
            plan.Runs =
            [
                new Run
                {
                    Cell = c0,
                    Vertical = !sourceHorizontal,
                    Fixed = sourceCoord,
                },
            ];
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
                    new Run
                    {
                        Cell = c0,
                        Vertical = !sourceHorizontal,
                        Fixed = sourceCoord,
                    },
                    new Run
                    {
                        Cell = ck,
                        Vertical = !targetHorizontal,
                        Fixed = targetCoord,
                    },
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

        var runs = new List<Run>(path.Count + 2)
        {
            new Run
            {
                Cell = c0,
                Vertical = !sourceHorizontal,
                Fixed = sourceCoord,
            },
        };
        foreach (int c in path)
            runs.Add(new Run { Cell = c, Vertical = cells[c].Vertical });
        runs.Add(
            new Run
            {
                Cell = ck,
                Vertical = !targetHorizontal,
                Fixed = targetCoord,
            }
        );
        if (!SetUsable(map, runs))
            return false;
        plan.Runs = runs;
        plan.Searched = true;
        return true;
    }

    /// <summary>
    /// Per cell: every run through it, fixed port runs pinned, free runs in across order — the
    /// route's source coordinate across the run, then its target's, semantic order, and ordinal id —
    /// spread over the cell's cross range less a margin each side and kept a margin apart.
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
                .ThenBy(m => m.Plan.Request.Order)
                .ThenBy(m => m.Plan.Request.EdgeId, StringComparer.Ordinal)
                .ToList();
            var lanes = ordered
                .Select(m =>
                    m.Run.Fixed is { } at
                        ? new LaneSpacing.Lane(at, null, at, at)
                        : new LaneSpacing.Lane(null, m.Run.Preferred, m.Run.UsableLo, m.Run.UsableHi)
                )
                .ToList();
            var positions = LaneSpacing.Assign(lanes, lo, hi, map.Margin);
            for (int i = 0; i < ordered.Count; i++)
                if (ordered[i].Run.Fixed is null)
                    ordered[i].Run.Position = positions[i];
        }
    }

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
