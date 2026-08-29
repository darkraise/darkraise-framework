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

    /// <summary>A hub's fan: the radius its spokes sit at, how far the fan reaches from the hub's
    /// centre, and the least angle between neighbouring spokes the radius was sized to afford - the
    /// angle whose chord at that radius is a spoke's diagonal.</summary>
    internal readonly record struct Fan(float Radius, float Extent, float Step);

    /// <summary>
    /// Size every hub's fan up front so the core can reserve it: the least radius that fits the
    /// spokes along the arc they may use — a quarter for order-constrained spokes, a half for an
    /// east fan, the whole circle otherwise — with a sector per non-spoke neighbour, and never
    /// less than the spring length or the hub's own half-size plus a spoke. The angular step that
    /// radius affords is recorded with it, because the placer divides the circle by the arcs the
    /// hub's neighbours leave rather than by these slots and would otherwise crowd the spokes
    /// closer than the radius was chosen to keep them.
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
            float diagonal = spokes.Max(s =>
            {
                var (w, h) = size(s);
                return MathF.Sqrt(((w + columnGap) * (w + columnGap)) + ((h + rowGap) * (h + rowGap)));
            });
            var (hw, hh) = size(hub);
            float radius = MathF.Max(spring, (MathF.Max(hw, hh) / 2f) + footprint);
            if (ordered > 0)
                radius = MathF.Max(radius, ChordRadius(diagonal, MathF.PI / 2f / (ordered + 1)));
            if (free > 0)
                radius = MathF.Max(radius, ChordRadius(diagonal, (east ? MathF.PI : 2f * MathF.PI) / (free + busy)));
            fans[hub] = new Fan(
                radius,
                radius + (footprint / 2f),
                2f * MathF.Asin(MathF.Min(1f, diagonal / (2f * radius))));
        }

        return fans;

        static float ChordRadius(float chord, float angle) => chord / (2f * MathF.Sin(angle / 2f));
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
