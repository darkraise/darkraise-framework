namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>A stable-id BVH over finite or infinite double bounds; it never forms widths.</summary>
internal sealed class DeterministicAabbIndex<T>
{
    private readonly Node? _root;

    internal DeterministicAabbIndex(IEnumerable<Entry> entries)
    {
        Entry[] ordered = entries.OrderBy(entry => entry.StableId).ToArray();
        _root = Build(ordered, 0, ordered.Length);
    }

    internal IEnumerable<Entry> Query(Bounds bounds)
    {
        var result = new List<Entry>();
        Query(_root, bounds, result);
        return result.OrderBy(entry => entry.StableId);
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
        return new Node(
            bounds,
            null,
            Build(entries, start, leftLength),
            Build(entries, start + leftLength, length - leftLength));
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

        internal static Bounds FromRect(GraphRect rect, float grow = 0f)
        {
            float minX = rect.X - grow;
            float minY = rect.Y - grow;
            float width = rect.Width + (2f * grow);
            float height = rect.Height + (2f * grow);
            return new(minX, minY, minX + width, minY + height);
        }

        internal static Bounds FromSegment(GraphPoint a, GraphPoint b) => new(
            Math.Min((double)a.X, b.X), Math.Min((double)a.Y, b.Y),
            Math.Max((double)a.X, b.X), Math.Max((double)a.Y, b.Y));
    }

    private sealed record Node(Bounds Box, Entry[]? Items, Node? Left, Node? Right);
}
