namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>A stable-id BVH over finite or infinite double bounds; it never forms widths.</summary>
internal sealed class DeterministicAabbIndex<T>
{
    private readonly Node? _root;
    private readonly Dictionary<int, Location> _locations = [];

    internal DeterministicAabbIndex(IEnumerable<Entry> entries)
    {
        Entry[] ordered = entries.OrderBy(entry => entry.StableId).ToArray();
        if (ordered.Select(entry => entry.StableId).Distinct().Count() != ordered.Length)
            throw new ArgumentException("AABB entries require unique stable IDs.", nameof(entries));
        _root = Build(ordered, 0, ordered.Length);
        Index(_root);
    }

    internal IEnumerable<Entry> Query(Bounds bounds)
    {
        var result = new List<Entry>();
        Query(_root, bounds, result);
        return result.OrderBy(entry => entry.StableId);
    }

    /// <summary>Replaces existing entries and repairs only their leaf-to-root BVH paths.</summary>
    internal void Update(IEnumerable<Entry> entries)
    {
        foreach (Entry entry in entries.OrderBy(value => value.StableId))
        {
            if (!_locations.TryGetValue(entry.StableId, out Location location))
                throw new ArgumentException($"AABB entry {entry.StableId} does not exist.", nameof(entries));
            location.Leaf.Items![location.Index] = entry;
            for (Node? node = location.Leaf; node is not null; node = node.Parent)
                node.RecomputeBounds();
        }
    }

    private static Node? Build(Entry[] entries, int start, int length)
    {
        if (length == 0)
            return null;
        Bounds bounds = entries[start].Box;
        for (int index = start + 1; index < start + length; index++)
            bounds = Bounds.Enclose(bounds, entries[index].Box);
        if (length <= 4)
            return new Node(bounds, entries[start..(start + length)], null, null);
        bool splitX = bounds.SpanX >= bounds.SpanY;
        Array.Sort(entries, start, length, Comparer<Entry>.Create((a, b) =>
        {
            int compare = (splitX ? a.Box.CentreX : a.Box.CentreY)
                .CompareTo(splitX ? b.Box.CentreX : b.Box.CentreY);
            return compare != 0 ? compare : a.StableId.CompareTo(b.StableId);
        }));
        int leftLength = length / 2;
        Node left = Build(entries, start, leftLength)!;
        Node right = Build(entries, start + leftLength, length - leftLength)!;
        var node = new Node(
            bounds,
            null,
            left,
            right);
        left.Parent = node;
        right.Parent = node;
        return node;
    }

    private void Index(Node? node)
    {
        if (node is null)
            return;
        if (node.Items is not null)
        {
            for (int index = 0; index < node.Items.Length; index++)
                _locations.Add(node.Items[index].StableId, new(node, index));
            return;
        }
        Index(node.Left);
        Index(node.Right);
    }

    private static void Query(Node? node, Bounds bounds, List<Entry> result)
    {
        if (node is null || !node.Box.Intersects(bounds))
            return;
        if (node.Items is not null)
        {
            foreach (Entry entry in node.Items)
                if (entry.Box.Intersects(bounds))
                    result.Add(entry);
            return;
        }
        Query(node.Left, bounds, result);
        Query(node.Right, bounds, result);
    }

    internal readonly record struct Entry(int StableId, T Value, Bounds Box);

    internal readonly record struct Bounds(double MinX, double MinY, double MaxX, double MaxY)
    {
        internal double SpanX => MaxX - MinX;
        internal double SpanY => MaxY - MinY;
        internal double CentreX => (MinX / 2d) + (MaxX / 2d);
        internal double CentreY => (MinY / 2d) + (MaxY / 2d);

        internal bool Intersects(Bounds other) =>
            MinX <= other.MaxX && other.MinX <= MaxX && MinY <= other.MaxY && other.MinY <= MaxY;

        internal static Bounds Enclose(Bounds a, Bounds b) => new(
            Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY),
            Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY));

        internal static Bounds FromExactEndpoints(double minX, double minY, double maxX, double maxY) => new(
            Math.BitDecrement(minX), Math.BitDecrement(minY),
            Math.BitIncrement(maxX), Math.BitIncrement(maxY));

        internal static Bounds FromSegment(GraphPoint a, GraphPoint b) => new(
            Math.Min((double)a.X, b.X), Math.Min((double)a.Y, b.Y),
            Math.Max((double)a.X, b.X), Math.Max((double)a.Y, b.Y));
    }

    private sealed class Node(Bounds box, Entry[]? items, Node? left, Node? right)
    {
        internal Bounds Box { get; private set; } = box;
        internal Entry[]? Items { get; } = items;
        internal Node? Left { get; } = left;
        internal Node? Right { get; } = right;
        internal Node? Parent { get; set; }

        internal void RecomputeBounds()
        {
            if (Items is not null)
            {
                Box = Items[0].Box;
                for (int index = 1; index < Items.Length; index++)
                    Box = Bounds.Enclose(Box, Items[index].Box);
                return;
            }
            Box = Bounds.Enclose(Left!.Box, Right!.Box);
        }
    }

    private readonly record struct Location(Node Leaf, int Index);
}
